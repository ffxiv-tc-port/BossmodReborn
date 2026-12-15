namespace BossMod;

// utility that recalculates ai hints based on different data sources (eg active bossmodule, etc)
// when there is no active bossmodule (eg in outdoor or on trash), we try to guess things based on world state (eg actor casts)
public sealed class AIHintsBuilder : IDisposable
{
    private const float RaidwideSize = 30f;
    private const float HalfWidth = 0.5f;
    public readonly Pathfinding.ObstacleMapManager Obstacles;
    private readonly WorldState _ws;
    private readonly BossModuleManager _bmm;
    private readonly ZoneModuleManager _zmm;
    private readonly EventSubscriptions _subscriptions;
    private readonly RotationSolverRebornModule? _rsr;
    private readonly DamageSeverityObserver _severityObserver;
    private readonly AI.ActorVelocityTracker _velocities = new();
    private static readonly AI.AIConfig _aiConfig = Service.Config.Get<AI.AIConfig>();
    private readonly Dictionary<ulong, (Actor Caster, Actor? Target, AOEShape Shape, bool IsCharge)> _activeAOEs = [];
    private readonly Dictionary<ulong, (Actor Caster, Actor? Target, AOEShape Shape)> _activeGazes = [];
    private readonly Dictionary<ulong, CastGuessTimeout> _guessTimeouts = []; // 鍵同上兩表；只在逾時清除開著時更新
    private readonly List<ulong> _expiredGuesses = [];
    private readonly CastGuessTimeoutReport _timeoutReport = new("沒有模組時的讀條猜測");
    private ArenaBoundsCircle? _activeFateBounds;
    private ArenaBoundsRect? _obstacleViewBounds;
    private bool isRSRpaused;

    private struct BombTrack
    {
        public uint Id;
        public DateTime Activation, LastExpireAt, ExpiredSeen;
    }
    private const double BombStaleGrace = 3d;
    private readonly BombTrack[] _bombTracks = new BombTrack[60]; // 對應 Actor.Statuses 的 slot
    private ulong _bombOwner;

    /// <summary>只給診斷查「危險來源」用的入口；Dispose 後為 null。</summary>
    public static AIHintsBuilder? Current { get; private set; }

    // 契約：只收「打了零傷害」「打了會被反擊」或近乎無敵（PvP 防禦 3054 減傷 90%）的狀態，帶上就設 PriorityInvincible。
    // 刻意不收吸收盾（石膚 151、1936）與單純減傷／增益（3052、1303）：打了有效，盾還該打破，收了 AI 會白白停手。
    // 只對特定職能／團隊有效的條件式免疫（941/942、2409～2411 等）交給模組處理，不放進全域表。
    // 刻意不收反擊類（197、198）：打了有效，只該停自動攻擊，見 MarkSpikes。385、2654 從說明判斷不了該不該停手，維持原樣。
    private static readonly HashSet<uint> invincibleStatuses =
    [
        325u, 328u, 385u, 394u, 469u,
        529u, 592u, 656u, 671u, 775u, 776u,
        895u, 969u, 981u, 1240u, 1302u, 1567u,
        1570u, 1697u, 1829u, 2413u, 2654u, 3012u,
        3039u, 3054u, 4410u, 4175u
    ];
    private static readonly HashSet<uint> ignore = [27503u, 33626u]; // action IDs that the AI should ignore
    private static readonly PartyRolesConfig _config = Service.Config.Get<PartyRolesConfig>();
    private static readonly ActionTweaksConfig _tweaks = Service.Config.Get<ActionTweaksConfig>();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<uint, (byte, byte, byte, uint, string, string, string, int, bool, uint)> _spellCache = new(); // 模組元件在背景解析重播的執行緒上也會讀寫

    public AIHintsBuilder(WorldState ws, BossModuleManager bmm, ZoneModuleManager zmm, RotationSolverRebornModule? rsr)
    {
        _ws = ws;
        _bmm = bmm;
        _zmm = zmm;
        _rsr = rsr;
        Current = this;
        Obstacles = new(ws);
        _severityObserver = new(ws);
        _subscriptions = new
        (
            ws.Actors.CastStarted.Subscribe(OnCastStarted),
            ws.Actors.CastFinished.Subscribe(OnCastFinished),
            ws.Client.ActiveFateChanged.Subscribe(_ => _activeFateBounds = null)
        );
    }

    public void Dispose()
    {
        if (ReferenceEquals(Current, this))
            Current = null;
        // 卸載時 RSR 還停在我們按的暫停上 ⇒ 還原一次，否則要使用者自己去 RSR 解除
        if (isRSRpaused && _rsr != null)
        {
            isRSRpaused = false;
            try
            {
                if (_rsr.IsInstalled)
                    _rsr.UnPauseRSR();
            }
            catch (Exception ex)
            {
                Service.Logger.Information($"[AIHints] 卸載時解除 RSR 暫停失敗（已略過）：{ex.GetType().Name}: {ex.Message}");
            }
        }
        _subscriptions.Dispose();
        _severityObserver.Dispose();
        Obstacles.Dispose();
    }

    /// <summary>
    /// 診斷用：描述 <paramref name="pos"/> 腳下的危險是誰造成的（指名來源、猜測的讀條 AOE、啟用中的模組）。只讀，只在主執行緒呼叫。
    /// 禁區委派本身不帶來源資訊，所以模組提示只能列出模組名，不能指到哪一條。
    /// </summary>
    public void DescribeDangerAt(WPos pos, ulong[] sourceIds, System.Text.StringBuilder sb)
    {
        foreach (var id in sourceIds)
        {
            var a = _ws.Actors.Find(id);
            sb.Append(a == null ? $"指名來源 {id:X} 已消失；" : $"指名來源 OID {a.OID:X}（{(a.CastInfo != null ? a.CastInfo.Action.ToString() : "沒在讀條")}）；");
        }
        var covering = 0;
        foreach (var aoe in _activeAOEs.Values)
        {
            var cast = aoe.Caster.CastInfo;
            if (cast == null)
                continue;
            var inside = aoe.IsCharge
                ? ShapeDistance.Rect(aoe.Caster.Position.Quantized(), cast.LocXZ, ((AOEShapeRect)aoe.Shape).HalfWidth)(pos) <= 0f
                : aoe.Shape.Check(pos, cast.LocXZ, cast.Rotation);
            if (!inside)
                continue;
            if (++covering <= 3)
                sb.Append($"猜測讀條 AOE：施放者 OID {aoe.Caster.OID:X}、{cast.Action}、{aoe.Shape.GetType().Name}、還剩 {cast.NPCRemainingTime:f1} 秒；");
        }
        sb.Append($"猜測讀條 AOE 共 {_activeAOEs.Count} 個、覆蓋腳下 {covering} 個；");
        var boss = _bmm.ActiveModule?.StateMachine.ActivePhase != null ? _bmm.ActiveModule : null;
        var zone = _zmm.ActiveModule;
        sb.Append($"啟用中的首領模組={(boss != null ? boss.GetType().Name : "無")}、區域模組={(zone != null ? zone.GetType().Name : "無")}");
        if (zone?.DescribeDangerAt(pos) is { } zoneInfo)
            sb.Append('；').Append(zoneInfo);
    }

    // 唯讀存取口（雷達顯示用）：CalculateAutoHints 這一幀用的同一份讀條猜測。只在主執行緒讀，不要跨幀保存列舉結果。
    public Dictionary<ulong, (Actor Caster, Actor? Target, AOEShape Shape, bool IsCharge)>.ValueCollection GuessedAOEs => _activeAOEs.Values;
    public Dictionary<ulong, (Actor Caster, Actor? Target, AOEShape Shape)>.ValueCollection GuessedGazes => _activeGazes.Values;

    public void Update(AIHints hints, int playerSlot, bool moveImminent)
    {
        var player = _ws.Party[playerSlot];

        hints.Clear();
        hints.SeverityObserver = _severityObserver;
        if (_aiConfig.AllySpreadLead)
        {
            _velocities.Update(_ws);
            hints.Velocities = _velocities;
        }
        else
            hints.Velocities = null;
        if (moveImminent || player?.PendingKnockbacks.Count > 0)
            hints.LimitMaxCastTime(0, AIHints.CastLimitSource.Hazard);
        if (player != null)
        {
            var playerAssignment = _config[_ws.Party.Members[playerSlot].ContentId];
            var activeModule = _bmm.ActiveModule?.StateMachine.ActivePhase != null ? _bmm.ActiveModule : null;
            var outOfCombatPriority = activeModule?.ShouldPrioritizeAllEnemies == true ? 0 : AIHints.Enemy.PriorityUndesirable;
            FillEnemies(hints, playerAssignment == PartyRolesConfig.Assignment.MT || playerAssignment == PartyRolesConfig.Assignment.OT && !OtherTankInParty(player), outOfCombatPriority);
            if (activeModule != null)
            {
                activeModule.CalculateAIHints(playerSlot, ref player, ref playerAssignment, ref hints);
                if (player != null)
                    _zmm.ActiveModule?.CalculateAIHintsDuringBossModule(playerSlot, player, hints);
                // SimpleBossModule 換回 DefaultBounds（跟著玩家走的方形），那不是場地
                hints.PathfindMapBoundsIsArena = !ReferenceEquals(hints.PathfindMapBounds, AIHints.DefaultBounds);
            }
            else
            {
                CalculateAutoHints(hints, player);
                _zmm.ActiveModule?.CalculateAIHints(playerSlot, player, hints);
            }
        }
        // 刻意用隊伍 slot 重查，不用上面的 player：模組可經 ref 換掉它，炸彈掛在自己角色身上。
        AddSelfStatusSpecialModes(hints, _ws.Party[playerSlot]);
        // 放在所有提示來源之後：保留要能壓過任何來源（含區域模組）寫的旗標。
        hints.ApplyControlReservations();
        // 停手起點取兩個凍結的較早者：ActionManagerEx 依 PyreticThreshold 擋移動、NormalMovement 自己在到期前 1 秒停。
        hints.ClampZonesToPyreticFreeze(_ws.CurrentTime, Math.Max(_tweaks.PyreticThreshold, 1f));
        hints.Normalize();
        if (_rsr != null)
        {
            var soon = _ws.CurrentTime.AddSeconds(0.5);
            var hasForbiddenDirection = hints.ForbiddenDirections.Count > 0;

            if (!isRSRpaused && (hasForbiddenDirection && hints.ForbiddenDirections[0].activation < soon || hints.ImminentSpecialMode.mode == AIHints.SpecialMode.Pyretic && hints.ImminentSpecialMode.activation < soon) && _rsr.IsInstalled)
            {
                _rsr.PauseRSR();
                isRSRpaused = true;
                if (hints.ImminentSpecialMode.mode == AIHints.SpecialMode.Pyretic)
                {
                    hints.ForceCancelCast = true;
                }
            }
            else if (isRSRpaused && (!hasForbiddenDirection || hints.ForbiddenDirections[0].activation > soon) && (hints.ImminentSpecialMode.mode != AIHints.SpecialMode.Pyretic || hints.ImminentSpecialMode.activation > soon) && _rsr.IsInstalled)
            {
                _rsr.UnPauseRSR();
                isRSRpaused = false;
            }
        }
    }

    // 台服 Status 這六個名稱與說明完全相同：「效果時間結束時如未停止行動則會爆炸」。
    private static bool IsAccelerationBomb(uint sid) => sid is 1072u or 1384u or 2657u or 3793u or 3802u or 4144u;

    /// <summary>
    /// 不依模組：自己身上有加速度炸彈就從上身起把熱病模式設在到期時刻（同 <see cref="Components.StayMove"/> 的 Stay），
    /// 何時停手由各消費端自己的門檻決定（AI 1 秒、PyreticThreshold、IPC 的 SpecialModeIn）。走 AddSpecialMode＝與模組取較早者。
    /// 到期後狀態沒拔照樣停手（伺服器判定完才拔）；超過 <see cref="BombStaleGrace"/> 仍在就放手，免得手動移動被一起鎖死。
    /// 沒有炸彈時不寫 hints 任何欄位。
    /// </summary>
    private void AddSelfStatusSpecialModes(AIHints hints, Actor? self)
    {
        if (self == null)
            return;
        if (self.InstanceID != _bombOwner)
        {
            Array.Clear(_bombTracks);
            _bombOwner = self.InstanceID;
        }
        var now = _ws.CurrentTime;
        var statuses = self.Statuses;
        var n = Math.Min(statuses.Length, _bombTracks.Length);
        for (var i = 0; i < n; ++i)
        {
            ref var tr = ref _bombTracks[i];
            var s = statuses[i];
            if (!IsAccelerationBomb(s.ID))
            {
                if (tr.Id != 0)
                    tr = default;
                continue;
            }
            // 到期時刻取上身當下的值（同模組在 OnStatusGain 抄的那份），只在重新上身（換 id 或一次跳超過 1 秒）時更新：
            // 到期後即時 ExpireAt 會跟著現在走，不能拿來當到期時刻。
            if (tr.Id != s.ID || (s.ExpireAt - tr.LastExpireAt).TotalSeconds > 1d)
                tr = new() { Id = s.ID, Activation = s.ExpireAt };
            else if (s.ExpireAt < tr.Activation)
                tr.Activation = s.ExpireAt;
            tr.LastExpireAt = s.ExpireAt;
            if (now >= tr.Activation)
            {
                if (tr.ExpiredSeen == default)
                    tr.ExpiredSeen = now;
                else if ((now - tr.ExpiredSeen).TotalSeconds > BombStaleGrace)
                    continue;
            }
            hints.AddSpecialMode(AIHints.SpecialMode.Pyretic, tr.Activation);
        }
    }

    // 隊伍與聯盟（不含 NPC、不含死者）裡有沒有玩家以外的坦克。獨立成方法：寫成 lambda 的話，閉包物件會在 Update 一進來就配置（每幀一個）。
    private bool OtherTankInParty(Actor player)
    {
        foreach (var p in _ws.Party.WithoutSlot(false, false, true))
            if (p != player && p.Role == Role.Tank)
                return true;
        return false;
    }

    // Fill list of potential targets from world state
    private void FillEnemies(AIHints hints, bool playerIsDefaultTank, int priorityPassive = AIHints.Enemy.PriorityUndesirable)
    {
        var allowedFateID = Utils.IsPlayerSyncedToFate(_ws) ? _ws.Client.ActiveFate.ID : default;

        foreach (var actor in _ws.Actors.Actors.Values)
        {
            if (!actor.IsTargetable || actor.IsAlly || actor.IsDead)
                continue;
            var index = actor.CharacterSpawnIndex;
            if (index < 0 || index >= hints.Enemies.Length)
                continue;

            int priority;
            if (actor.FateID != 0)
            {
                if (actor.FateID != allowedFateID)
                    priority = AIHints.Enemy.PriorityInvincible;  // fate mob in fate we are NOT a part of can't be damaged at all
                else
                    priority = 0; // Relevant fate mob
            }
            else if (actor.PendingDead)
                priority = AIHints.Enemy.PriorityPointless; // Mob is about to die
            else if (actor.AggroPlayer)
                priority = 0; // Aggroed player
            else if (actor.InCombat && _ws.Party.FindSlot(actor.TargetID) >= 0)
                priority = 0; // Assisting party members
            else
                priority = priorityPassive; // Default undesirable

            var enemy = hints.Enemies[index] = hints.ReuseEnemy(index, actor, priority, playerIsDefaultTank);
            hints.PotentialTargets.Add(enemy);
        }
    }

    private void CalculateAutoHints(AIHints hints, Actor player)
    {
        var inFate = Utils.IsPlayerSyncedToFate(_ws);
        var center = inFate ? _ws.Client.ActiveFate.Center : player.PosRot.XYZ();
        var (e, bitmap) = Obstacles.Find(center);
        var resolution = bitmap?.PixelSize ?? 0.5f;
        if (inFate)
        {
            hints.PathfindMapCenter = new(_ws.Client.ActiveFate.Center.XZ());
            hints.PathfindMapBounds = (_activeFateBounds ??= new ArenaBoundsCircle(_ws.Client.ActiveFate.Radius, resolution, true));
            hints.PathfindMapBoundsIsArena = true;
            if (e != null && bitmap != null)
            {
                var originCell = (hints.PathfindMapCenter - e.Origin) / resolution;
                var originX = (int)originCell.X;
                var originZ = (int)originCell.Z;
                var halfSize = (int)(_ws.Client.ActiveFate.Radius / resolution);
                hints.PathfindMapObstacles = new(bitmap, new(originX - halfSize, originZ - halfSize, originX + halfSize, originZ + halfSize));
            }
        }
        else if (e != null && bitmap != null)
        {
            var originCell = (player.Position - e.Origin) / resolution;
            var originX = (int)originCell.X;
            var originZ = (int)originCell.Z;
            // if player is too close to the border, adjust origin
            originX = Math.Min(originX, bitmap.Width - e.ViewWidth);
            originZ = Math.Min(originZ, bitmap.Height - e.ViewHeight);
            originX = Math.Max(originX, e.ViewWidth);
            originZ = Math.Max(originZ, e.ViewHeight);
            // TODO: consider quantizing even more, to reduce jittering when player moves?..
            hints.PathfindMapCenter = e.Origin + resolution * new WDir(originX, originZ);
            hints.PathfindMapBounds = GetObstacleViewBounds(e.ViewWidth * resolution, e.ViewHeight * resolution, resolution);
            hints.PathfindMapObstacles = new(bitmap, new(originX - e.ViewWidth, originZ - e.ViewHeight, originX + e.ViewWidth, originZ + e.ViewHeight));
        }
        else
        {
            hints.PathfindMapCenter = player.Position.Rounded(5);
            // try to keep player near grid center
            var playerOffset = player.Position - hints.PathfindMapCenter;
            var playerOffetX = playerOffset.X;
            var playerOffsetZ = playerOffset.Z;
            var pathfindMapCenterX = hints.PathfindMapCenter.X;
            var pathfindMapCenterZ = hints.PathfindMapCenter.Z;
            if (playerOffetX < -1.25f)
                pathfindMapCenterX -= 2.5f;
            else if (playerOffetX > 1.25f)
                pathfindMapCenterX += 2.5f;
            if (playerOffsetZ < -1.25f)
                pathfindMapCenterZ -= 2.5f;
            else if (playerOffsetZ > 1.25f)
                pathfindMapCenterZ += 2.5f;
            hints.PathfindMapCenter = new(pathfindMapCenterX, pathfindMapCenterZ);
            // keep default bounds
        }

        ExpireStaleGuesses();
        foreach (var aoe in _activeAOEs.Values)
        {
            var caster = aoe.Caster.CastInfo!;
            var target = caster.LocXZ;
            var rot = caster.Rotation;
            var finishAt = _ws.FutureTime(caster.NPCRemainingTime);
            if (aoe.IsCharge)
                hints.AddForbiddenZone(ShapeDistance.Rect(aoe.Caster.Position.Quantized(), target, ((AOEShapeRect)aoe.Shape).HalfWidth), finishAt, aoe.Caster.InstanceID);
            else
                hints.AddForbiddenZone(aoe.Shape, target, rot, finishAt);
        }

        foreach (var gaze in _activeGazes.Values)
        {
            var target = gaze.Target?.Position ?? gaze.Caster.CastInfo!.LocXZ;
            var rot = gaze.Caster.CastInfo!.Rotation;
            var finishAt = _ws.FutureTime(gaze.Caster.CastInfo.NPCRemainingTime);
            if (gaze.Shape.Check(player.Position, target, rot))
                hints.ForbiddenDirections.Add((Angle.FromDirection(target - player.Position), 45.Degrees(), finishAt));
        }

        MarkInvincible(hints);
        MarkSpikes(hints);
    }

    // 每幀照狀態欄重算，理由同 MarkSpikes；增減清單在狀態刷新後會殘留，actor 消失後還會經由 spawn index 套到之後占同一格的敵人。
    internal static void MarkInvincible(AIHints hints)
    {
        var targets = hints.PotentialTargets;
        var count = targets.Count;
        for (var i = 0; i < count; ++i)
        {
            var enemy = targets[i];
            var statuses = enemy.Actor.Statuses;
            for (var j = 0; j < statuses.Length; ++j)
            {
                var id = statuses[j].ID;
                if (id != 0 && invincibleStatuses.Contains(id))
                {
                    enemy.Priority = AIHints.Enemy.PriorityInvincible;
                    break;
                }
            }
        }
    }

    // 契約：帶反擊狀態（197 火棘屏障、198 冰棘屏障）的敵人只設 Spikes（擋自動攻擊）、不動優先度，比照深宮 AutoClear。只設 true、不清。
    // 每幀照狀態欄重算而不用增減清單：StatusGain 在狀態刷新時也會觸發、和 StatusLose 不成對，清單會殘留。
    internal static void MarkSpikes(AIHints hints)
    {
        var targets = hints.PotentialTargets;
        var count = targets.Count;
        for (var i = 0; i < count; ++i)
        {
            var enemy = targets[i];
            var statuses = enemy.Actor.Statuses;
            for (var j = 0; j < statuses.Length; ++j)
            {
                if (statuses[j].ID is 197u or 198u)
                {
                    enemy.Spikes = true;
                    break;
                }
            }
        }
    }

    // 尋路底圖快取在邊界實例上，每幀 new 會讓它永不命中、每幀重建整張圖；輸入不變就沿用同一個實例。
    // 只從 Update 呼叫（單一執行緒）。跨執行緒共用實例與 AIHints.DefaultBounds 相同：底圖惰性建立，併發時頂多多建一次、內容相同。
    private ArenaBoundsRect GetObstacleViewBounds(float halfWidth, float halfHeight, float resolution)
    {
        var bounds = _obstacleViewBounds;
        if (bounds == null || bounds.HalfWidth != halfWidth || bounds.HalfHeight != halfHeight || bounds.MapResolution != resolution)
            _obstacleViewBounds = bounds = new ArenaBoundsRect(halfWidth, halfHeight, MapResolution: resolution);
        return bounds;
    }

    private void OnCastStarted(Actor actor)
    {
        if (_bmm.ActiveModule?.StateMachine.ActivePhase != null) // no need to do all of this if it won't be used anyway
            return;
        if (actor.Type is not ActorType.Enemy and not ActorType.Helper || actor.IsAlly)
            return;
        var castInfo = actor.CastInfo!;
        if (GuessCastShape(actor, castInfo, out var isCharge, out var isGaze) is not AOEShape shape)
            return;
        var target = _ws.Actors.Find(castInfo.TargetID);
        if (isGaze)
            _activeGazes[actor.InstanceID] = (actor, target, shape);
        else
            _activeAOEs[actor.InstanceID] = (actor, target, shape, isCharge);
    }

    // 沒有模組時怎麼從讀條猜形狀；模組裡的 Components.UnclaimedCastAOEs 共用這一支。回 null＝這個讀條不猜。
    // 呼叫端自己先篩施放者（敵方 Enemy／Helper）。isCharge＝矩形從施放者拉到落點；isGaze＝背對類，形狀只用來判在不在範圍內。
    public static AOEShape? GuessCastShape(Actor actor, ActorCastInfo castInfo, out bool isCharge, out bool isGaze)
    {
        isCharge = isGaze = false;
        var actionID = castInfo.Action.ID;
        if (ignore.Contains(actionID))
            return null;

        var data = GetSpellData(actionID);

        // gaze
        if (data.VFX == 25)
        {
            isGaze = true;
            return GuessShape(ref data, ref actor);
        }

        if (!castInfo.IsSpell() || data.CastType == 1)
            return null;
        if (data.CastType is 2 or 5 && data.EffectRange >= RaidwideSize)
            return null;
        if (OmenDonutOverride(actionID, data.EffectRange, actor.HitboxRadius) is AOEShapeDonut donut)
            return donut;
        if (GuessShape(ref data, ref actor) is not AOEShape shape)
        {
            Service.Log($"[AutoHints] Unknown cast type {data.CastType} for {castInfo.Action}");
            return null;
        }
        isCharge = data.CastType == 8;
        return shape;
    }

    // CastType 只說圓形、Omen 卻是甜甜圈的招式：外徑照 CastType 5（EffectRange＋施放者 hitbox），內徑照 Omen 的內外比。
    // 刻意逐招列、不對所有 gl_sircle_XXYY 一般化：其他招式沒有實戰佐證，猜錯會讓 AI 站進範圍裡。
    // 3364 金碟 GATE「テュポーン：ステージ外周」：Omen gl_sircle_1512af（外 15／內 12）。
    internal static AOEShapeDonut? OmenDonutOverride(uint actionID, byte effectRange, float hitboxRadius) => actionID switch
    {
        3364u => new AOEShapeDonut((effectRange + hitboxRadius) * (12f / 15f), effectRange + hitboxRadius),
        _ => null
    };

    private void OnCastFinished(Actor actor)
    {
        _activeAOEs.Remove(actor.InstanceID);
        _activeGazes.Remove(actor.InstanceID);
        _guessTimeouts.Remove(actor.InstanceID);
    }

    // 讀條結束事件沒來、讀條卻早該結束的猜測（見 CastGuessTimeout）從兩張表移除，雷達與診斷讀的是同兩張表，跟著一起消失。
    private void ExpireStaleGuesses()
    {
        _timeoutReport.Flush(_ws.CurrentTime);
        if (_activeAOEs.Count == 0 && _activeGazes.Count == 0 || !CastGuessTimeout.Enabled)
            return;
        _expiredGuesses.Clear();
        foreach (var (id, aoe) in _activeAOEs)
            CheckGuessTimeout(id, aoe.Caster);
        foreach (var (id, gaze) in _activeGazes)
            CheckGuessTimeout(id, gaze.Caster);
        var count = _expiredGuesses.Count;
        for (var i = 0; i < count; ++i)
        {
            var id = _expiredGuesses[i];
            _activeAOEs.Remove(id);
            _activeGazes.Remove(id);
            _guessTimeouts.Remove(id);
        }
    }

    private void CheckGuessTimeout(ulong id, Actor caster)
    {
        ref var timeout = ref CollectionsMarshal.GetValueRefOrAddDefault(_guessTimeouts, id, out _);
        var verdict = timeout.Update(_ws, caster);
        if (verdict == CastGuessTimeout.Verdict.None)
            return;
        _expiredGuesses.Add(id);
        _timeoutReport.Record(_ws, caster, verdict);
    }

    private static Angle DetermineConeAngle(ref (byte, byte, byte, uint RowId, string Name, string PathAlly, string Path, int Pos, bool Omen, uint) data)
    {
        if (!data.Omen)
        {
            Service.Log($"[AutoHints] No omen data for {data.RowId} '{data.Name}'...");
            return 180f.Degrees();
        }
        var path = data.Path;
        var pos = data.Pos;
        if (pos < 0 || pos + 6 > path.Length || !int.TryParse(path.AsSpan(pos + 3, 3), out var angle))
        {
            if (TryParseTwoDigitFan(path, pos, out angle))
                return angle.Degrees();
            Service.Log($"[AutoHints] Can't determine angle from omen ({path}/{data.PathAlly}) for {data.RowId} '{data.Name}'...");
            return 180.Degrees();
        }
        return angle.Degrees();
    }

    // Omen 路徑的 fanNN（兩位數、後面是底線或字串結尾、值 >= 10）與三位數 fanNNN 同義：扇形全角（度）。
    // 刻意不採用其他形狀（fan01x、fan02de 是編號不是角度；fan28m60、fan90r 語意未證實）：猜窄了 AI 會站進範圍裡。
    private static bool TryParseTwoDigitFan(string path, int pos, out int angle)
    {
        angle = 0;
        if (pos < 0 || pos + 5 > path.Length || !char.IsAsciiDigit(path[pos + 3]) || !char.IsAsciiDigit(path[pos + 4]))
            return false;
        if (pos + 5 < path.Length && path[pos + 5] != '_')
            return false;
        angle = (path[pos + 3] - '0') * 10 + (path[pos + 4] - '0');
        return angle >= 10;
    }

    // 甜甜圈預兆路徑在這些字後面緊接 4 位數 XXYY（可隔一個底線），貼圖照 EffectRange 縮放 ⇒ 內徑＝EffectRange×YY/XX。
    // 讀不出來（或 YY 不在 1..XX-1）回 null，呼叫端退回內徑 3＝畫大不畫小。
    private static readonly string[] donutOmenKeys = ["sircle_", "sicle_", "circle", "don"];
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<uint, byte> _donutInnerUnknown = new();

    internal static float? OmenDonutInner(string path, byte effectRange)
    {
        // 路徑沒寫內外徑的預兆：內外比取模組寫法，且全錄影語料的命中／未命中距離與之相符才列。
        var known = path switch
        {
            "x6fa_donut01_o0a1" => 10f / 30f,
            "z6r1_b4_donut_01k1" => 5f / 15f,
            "z6r2_b1_dnt_0k1" => 14f / 30f,
            "m0777don_a_o0c" => 8f / 30f,
            "firedonuts_30m6m0p" or "firedonuts_30m6m1t" => 6f / 30f,
            _ => 0f
        };
        if (known > 0f)
            return effectRange * known;
        for (var k = 0; k < donutOmenKeys.Length; ++k)
        {
            var key = donutOmenKeys[k];
            for (var pos = path.IndexOf(key, StringComparison.Ordinal); pos >= 0; pos = path.IndexOf(key, pos + 1, StringComparison.Ordinal))
            {
                var p = pos + key.Length;
                if (p < path.Length && path[p] == '_')
                    ++p;
                if (p + 4 > path.Length || !char.IsAsciiDigit(path[p]) || !char.IsAsciiDigit(path[p + 1]) || !char.IsAsciiDigit(path[p + 2]) || !char.IsAsciiDigit(path[p + 3]))
                    continue;
                if (p + 4 < path.Length && char.IsAsciiDigit(path[p + 4]))
                    continue;
                var outer = (path[p] - '0') * 10 + (path[p + 1] - '0');
                var inner = (path[p + 2] - '0') * 10 + (path[p + 3] - '0');
                if (inner > 0 && inner < outer)
                    return effectRange * inner / (float)outer;
            }
        }
        return null;
    }

    private static AOEShapeDonut GuessDonut(ref (byte CastType, byte EffectRange, byte XAxisModifier, uint RowId, string Name, string PathAlly, string Path, int Pos, bool Omen, uint VFX) data)
    {
        if (OmenDonutInner(data.Path, data.EffectRange) is float inner)
            return new AOEShapeDonut(inner, data.EffectRange);
        if (_donutInnerUnknown.TryAdd(data.RowId, 0))
            Service.Log($"[AutoHints] Can't determine donut inner radius from omen ({data.Path}) for {data.RowId} '{data.Name}', using 3");
        return new AOEShapeDonut(3f, data.EffectRange);
    }

    private static AOEShape? GuessShape(ref (byte CastType, byte EffectRange, byte XAxisModifier, uint, string, string, string, int, bool, uint) data, ref Actor actor) => data.CastType switch
    {
        2 => new AOEShapeCircle(data.EffectRange), // used for some point-blank aoes and enemy location-targeted - does not add caster hitbox
        3 => new AOEShapeCone(data.EffectRange + actor.HitboxRadius, DetermineConeAngle(ref data) * HalfWidth),
        4 => new AOEShapeRect(data.EffectRange + actor.HitboxRadius, data.XAxisModifier * HalfWidth),
        5 => new AOEShapeCircle(data.EffectRange + actor.HitboxRadius),
        //6 => custom shapes
        //7 => new AOEShapeCircle(data.EffectRange), - used for player ground-targeted circles a-la asylum
        8 => new AOEShapeRect(default, data.XAxisModifier * HalfWidth), // charges
        10 => GuessDonut(ref data),
        11 => new AOEShapeCross(data.EffectRange, data.XAxisModifier * HalfWidth),
        12 => new AOEShapeRect(data.EffectRange, data.XAxisModifier * HalfWidth),
        13 => new AOEShapeCone(data.EffectRange, DetermineConeAngle(ref data) * HalfWidth),
        _ => null
    };

    private static (byte CastType, byte EffectRange, byte XAxisModifier, uint RowId, string Name, string PathAlly, string path, int pos, bool Omen, uint VFX) GetSpellData(uint actionID)
    {
        if (_spellCache.TryGetValue(actionID, out var actionRow))
            return actionRow;
        var row = Service.LuminaRow<Lumina.Excel.Sheets.Action>(actionID);
        (byte, byte, byte, uint, string, string, string, int, bool, uint)? data;
        var omenPath = row!.Value.Omen.Value.Path.ToString();
        data = (row.Value.CastType, row.Value.EffectRange, row.Value.XAxisModifier, row.Value.RowId, row.Value.Name.ToString(), row.Value.Omen.Value.PathAlly.ToString(), omenPath, omenPath.IndexOf("fan", StringComparison.Ordinal), row.Value.Omen.ValueNullable != null, row.Value.VFX.RowId);
        return _spellCache[actionID] = data!.Value;
    }

    // 沒有模組時會被降成「打了沒用」的無敵類狀態；Components.UnclaimedCastAOEs 共用同一張表
    public static bool IsInvincibleStatus(uint statusID) => invincibleStatuses.Contains(statusID);
}
