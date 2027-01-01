using BossMod.Autorotation;
using BossMod.Pathfinding;
using Dalamud.Game.ClientState.Conditions;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace BossMod.AI;

public record struct Targeting(AIHints.Enemy Target, float PreferredRange = 2.6f, Positional PreferredPosition = Positional.Any, bool PreferTanking = false);

// constantly follow master
sealed class AIBehaviour(AIController ctrl, RotationModuleManager autorot, Preset? aiPreset) : IDisposable
{
    public WorldState WorldState => autorot.Bossmods.WorldState;
    public float ForceMovementIn = float.MaxValue; // TODO: reconsider
    /// <summary>最近一次前半段的移動是冰結的亂數方向；只給 <see cref="MovementJitterLog"/> 分型用（主執行緒寫、主執行緒讀）。</summary>
    public bool FreezingWander;
    public Preset? AIPreset = aiPreset;
    private static readonly AIConfig _config = Service.Config.Get<AIConfig>();
    private static readonly AutorotationConfig _pathConfig = Service.Config.Get<AutorotationConfig>();
    // 疊加層用的路線：後半段（可能在執行緒集區上）整份換成新的不可變紀錄，主執行緒只讀這個參考
    private Autorotation.MiscAI.NormalMovement.MovementVisualization? _pathVis;
    private readonly NavigationDecision.Context _naviCtx = new() { LogTag = "AI", LogExitSwitch = true };
    private NavigationDecision _naviDecision;
    // 背景尋路的全部輸入：主執行緒在丟到背景（_naviJob）之前取好，背景只讀這幾個欄位、不碰 hints／WorldState／Actor（主執行緒下一幀會 Clear hints、改 Actor）。
    // 同一時間只有一個 Execute 在跑（_semaphore），背景那次讀完之前不會被換掉；兩個區域陣列長度＝筆數，長度沒變就就地覆寫
    private (Func<WPos, float> shapeDistance, DateTime activation)[] _naviFutureZones = [];
    private (Func<WPos, float>, DateTime, ulong)[] _naviForbidden = [];
    private Func<WPos, float>[] _naviGoals = [];
    private AIHints.PathfindMapInputs _naviMap;
    private DateTime _naviNow;
    private WPos _naviPosition;
    private bool _naviCasting, _naviAvoidFutureAOEs;
    private float _naviCushion, _naviSpeed, _naviActivationCushion, _naviCastCushion = float.NaN;
    private NavigationJob? _naviJob;
    // 提早預告（純顯示）：預告區快照只增不減、前 _naviPreviewCount 筆有效；只有後半段的 PublishPath 讀，寫入規則同上
    private (Func<WPos, float> shapeDistance, DateTime activation)[] _naviPreview = [];
    private int _naviPreviewCount;
    private readonly AIPathPreview _earlyPreview = new();
    private AIPathLineDigest.Kind? _lineKind; // 目前這一段線是哪一種出現的；null＝沒有線
    private DateTime _lineStart;
    private bool _lineSawReal;
    // 反轉去抖動：只有背景尋路（號誌保證同一時間一個）讀寫；開關與秒數由 LaunchNavigation 在主執行緒抄好
    private readonly NavigationDecision.Hysteresis _naviSticky = new();
    private bool _naviStickyOn;
    private float _naviStickyDelay;
    private readonly GoalMemo _fallbackGoal = new(); // 只在主執行緒（Execute 前半段）用
    // Execute 後半段要用的前半段區域變數與遊戲狀態：丟到背景之前寫好、後半段讀，規則同上
    private Actor _exPlayer = null!, _exMaster = null!;
    private Targeting _exTarget;
    private bool _exGazeImminent, _exPyreticImminent, _exMisdirectionMode, _exForbidTargeting, _exHadNavi, _exLaunched;
    private TailState _ex;
    // 閃避承諾（DodgeCommit）：只在後半段讀寫；_commitUntil 為 default＝沒有進行中的承諾
    private const double CommitTimeoutSeconds = 3d;
    private DateTime _commitUntil;
    private WDir _commitDir;
    private bool _commitEngaged; // 這一次承諾已經交出過多走的目標（第一次交出時記 log）

    /// <summary>後半段讀的遊戲狀態，前半段在主執行緒一次抄好（後半段通常在執行緒池上跑）。</summary>
    private struct TailState
    {
        public DateTime Now;
        public WPos PlayerPosition, MasterPosition, FollowPosition;
        public float MasterY;
        public float? PlayerCastRemaining;
        public bool PlayerInCombat;
        public Angle ForcedMovementDirection, MisdirectionThreshold;
        public DeepDungeonState.DungeonType DungeonId;
        public ArenaBounds Bounds;
        public WPos Center;
        // 下游移動閘門與外部指定的移動方向，只給 LogStillInDanger 診斷用
        public bool AutoMovePaused, UserMoveRequested, Moving, MovementBlocked, VnavPath, MoveMightInterruptCast, ExternalForcedMovement, EscapeHatchHeld, PvPNoAutoMove;
        public float AnimationLock;
        public Autorotation.MiscAI.NormalMovement.IdleReason PresetIdle;
        public bool ControllerArrivalHold; // 上一幀 AIController.Update 因到點停留沒交出方向
        public double SincePomander; // 最近一次魔陶器送出（BMR 或手動）距今秒數；沒有＝MaxValue
        public bool GoalsUrgent; // AIHints.GoalsUrgent
        public bool CastYieldHeld; // 這一幀手動佇列有硬詠唱正被詠唱讓位扣著（MoveWhileCastHeld 用）
    }

    /// <summary>尋路用的 Context（背景執行緒寫；外部只准讀它的 <c>TryGetLookaheadDeadline</c>／<c>TryGetPathDeadline</c>）。</summary>
    public NavigationDecision.Context NavigationContext => _naviCtx;

    /// <summary>最近一次後半段決定要畫的 AI 路線（null＝不畫）；任何執行緒都可讀，只供顯示。</summary>
    public Autorotation.MiscAI.NormalMovement.MovementVisualization? PathVisualization => Volatile.Read(ref _pathVis);
    private bool _afkMode;
    private bool _followMaster; // if true, our navigation target is master rather than primary target - this happens e.g. in outdoor or in dungeons during gathering trash
    private WPos _masterPrevPos;
    private WPos _masterMovementStart;
    private DateTime _masterLastMoved;
    private DateTime _navStartTime; // if current time is < this, navigation won't start
    private WPos? _preDodgeAnchor; // position to try returning to once a forced dodge is over, if ReturnToPreDodgePosition is enabled
    private bool _wasForcedDodging;
    private DateTime _preDodgeAnchorExpiry;
    private static readonly SemaphoreSlim _semaphore = new(1, 1);
    private static readonly Random random = new();
    private bool cancel; // used to cancel autorotation AI preset during async

    #region 深牢專用 preset 的執行期覆蓋

    private static readonly Global.DeepDungeon.AutoDDConfig _ddConfig = Service.Config.Get<Global.DeepDungeon.AutoDDConfig>();

    private Preset? _ddPreset;
    private string? _ddPresetResolvedFor;
    private static bool _ddPresetMissingLogged; // static：換角會重建 AIBehaviour，實例旗標擋不住同一句重播

    /// <summary>
    /// 深牢裡要改用的 preset；null＝沒設定，或設定的名字在 preset 庫裡找不到（照常用原本的）。
    /// </summary>
    /// <remarks>
    /// 🔴 這是<b>執行期覆蓋</b>，刻意不去寫 <c>AIConfig.AIAutorotPresetName</c>：
    /// 寫設定會製造設定檔 churn，而且遊戲或外掛在深牢裡崩潰時會把使用者永久卡在切換後的狀態。
    /// 覆蓋只活在記憶體裡，離開深牢或重載外掛就自然消失。
    /// <para>
    /// ⚠️ <b>必須快取</b>：<c>PresetDatabase.AllPresets</c> 是屬性，每次存取都會
    /// <c>[.. DefaultPresets, .. UserPresets]</c> 配一個新的 List，而這裡是每幀都會走到的路徑。
    /// </para>
    /// <para>
    /// ⚠️ 快取只在<b>名字改變</b>時失效。preset 物件是不可變的（資料庫註解明講
    /// "presets in the database are immutable"，編輯會產生新物件），所以「改了 preset 內容但沒改名」
    /// 時這裡仍會拿著舊物件，直到名字變動或重新載入。為了不在每幀配置記憶體，這個取捨是刻意的。
    /// </para>
    /// </remarks>
    private Preset? ResolveDeepDungeonPreset()
    {
        var name = _ddConfig.DeepDungeonPreset;
        if (string.IsNullOrEmpty(name))
            return null;

        if (_ddPresetResolvedFor == name)
            return _ddPreset;

        _ddPresetResolvedFor = name;
        _ddPreset = null;

        var presets = autorot.Database.Presets.AllPresets;
        var count = presets.Count;
        for (var i = 0; i < count; ++i)
        {
            if (string.Equals(presets[i].Name, name, PresetDatabase.NameComparison))
            {
                _ddPreset = presets[i];
                _ddPresetMissingLogged = false;
                Service.Logger.Information($"[DD] 深牢期間改用循環預設「{name}」。");
                return _ddPreset;
            }
        }

        // 找不到＝設定裡的名字被改名或刪掉了。不是錯誤，維持原本的 preset。
        if (!_ddPresetMissingLogged)
        {
            _ddPresetMissingLogged = true;
            Service.Logger.Information($"[DD] 設定指定的深牢循環預設「{name}」不存在，維持原本的預設、不切換。");
        }
        return null;
    }

    #endregion

    public void Dispose()
    {
        cancel = true;
    }

    /// <summary>每幀由 <c>AIManager.Update</c> 在主執行緒呼叫；回傳的 Task 已完成（不必等），失敗時呼叫端讀它的例外。</summary>
    /// <remarks>
    /// 尋路丟到背景時，後半段在背景做完尋路的那條執行緒上接著跑、跑完才放號誌（背景先做完就在主執行緒當場接著跑），
    /// 與 <c>await Task.Run(...)</c> 的接法相同，只是不配置 Task 與狀態機。主執行緒那段擲的例外放進回傳的已失敗 Task，
    /// 背景後半段的放進 <see cref="TakeBackgroundError"/>；兩者都由 <c>AIManager.Update</c> 節流記 log。
    /// </remarks>
    public Task Execute(Actor player, Actor master)
    {
        try
        {
            // 自動移動本幀記下的尋路請求在這裡發到背景、下一幀沿用；放在等號誌之前：上一次 AI 還沒跑完也照樣發
            Autorotation.MiscAI.NormalMovement.Instance?.LaunchBackgroundNavigation();
            if (!_semaphore.Wait(0))
                return Task.CompletedTask;
        }
        catch (Exception ex)
        {
            return Task.FromException(ex);
        }
        try
        {
            var step = ExecuteHead(player, master, out var naviDecision);
            if (step == HeadStep.Background)
                return Task.CompletedTask; // 後半段與放號誌交給背景那一步
            if (step != HeadStep.Done)
                ExecuteTail(step == HeadStep.Navigated, naviDecision);
        }
        catch (Exception ex)
        {
            _semaphore.Release();
            return Task.FromException(ex);
        }
        _semaphore.Release();
        return Task.CompletedTask;
    }

    /// <summary>其他插件接手區域時取代 <see cref="Execute"/>：不選目標、不尋路，只照玩家現在的目標決定掛不掛預設，讓出招照常。</summary>
    public void UpdateYielded(Actor player)
    {
        // 上一次的背景後半段還沒跑完：下一幀再寫，免得兩條執行緒同時改 Preset
        if (!_semaphore.Wait(0))
            return;
        try
        {
            ForceMovementIn = float.MaxValue;
            if (!player.IsDead && !_config.ForbidActions)
                MountPreset(WorldState.DeepDungeon.DungeonId, WorldState.Actors.Find(player.TargetID) is { IsAlly: false, IsDead: false });
        }
        finally
        {
            _semaphore.Release();
        }
    }

    private enum HeadStep { Done, NoNavigation, Navigated, Background }

    // 主執行緒那一段（尋路之前）
    private HeadStep ExecuteHead(Actor player, Actor master, out NavigationDecision naviDecision)
    {
        naviDecision = default;
        ForceMovementIn = float.MaxValue;
        FreezingWander = false;
        if (player.IsDead)
        {
            _stillInDangerSince = default; // 死亡時不走 UpdateMovement：不歸零的話復活後第一幀就跳過 0.5 秒門檻
            Volatile.Write(ref _pathVis, null); // 持有號誌、後半段不在跑：死亡期間不留舊路線
            return HeadStep.Done;
        }

        // keep master in focus
        if (_config.FocusTargetMaster)
            FocusMaster(master);

        _afkMode = _config.AutoAFK && !master.InCombat && (WorldState.CurrentTime - _masterLastMoved).TotalSeconds > _config.AFKModeTimer;
        var gazeImminent = autorot.Hints.ForbiddenDirections.Count != 0 && autorot.Hints.ForbiddenDirections[0].activation <= WorldState.FutureTime(0.5d);
        var pyreticImminent = autorot.Hints.ImminentSpecialMode.mode == AIHints.SpecialMode.Pyretic && autorot.Hints.ImminentSpecialMode.activation <= WorldState.FutureTime(1d);
        var misdirectionMode = autorot.Hints.ImminentSpecialMode.mode == AIHints.SpecialMode.Misdirection && autorot.Hints.ImminentSpecialMode.activation <= WorldState.CurrentTime;
        var forbidTargeting = _config.ForbidActions || _afkMode || gazeImminent || pyreticImminent;
        var hadNavi = _naviDecision.Destination != null;

        // 寫 hints 只能在這段主執行緒上（後半段可能在背景才跑完）：用上一次尋路的目的地，最多晚一幀。
        if (_naviDecision.Destination is { } spinDest && autorot.Hints.SpinDirection == null && AIHints.IsSpinning(WorldState, player))
            autorot.Hints.SpinDirection = player.DirectionTo(spinDest).ToAngle();

        Targeting target = default;
        if (!forbidTargeting && AIPreset != null && (!_config.ForbidAIMovementMounted || _config.ForbidAIMovementMounted && player.MountId == 0))
        {
            target = SelectPrimaryTarget(player, master);
            if (_config.ManualTarget)
            {
                var t = autorot.WorldState.Actors.Find(player.TargetID);
                if (t != null)
                    target.Target = new AIHints.Enemy(t, 100, false);
                else
                    target = default;
            }
            if (target.Target != null || TargetIsForbidden(player.TargetID))
                autorot.Hints.ForcedTarget ??= target.Target?.Actor;
            AdjustTargetPositional(player, ref target);
        }

        var followTarget = _config.FollowTarget;
        _followMaster = master != player;

        _exPlayer = player;
        _exMaster = master;
        _exTarget = target;
        _exGazeImminent = gazeImminent;
        _exPyreticImminent = pyreticImminent;
        _exMisdirectionMode = misdirectionMode;
        _exForbidTargeting = forbidTargeting;
        _exHadNavi = hadNavi;
        _exLaunched = false;
        var followActor = target.Target?.Actor ?? master;
        var gates = ctrl.MoveGates();
        _ex = new()
        {
            Now = WorldState.CurrentTime,
            PlayerPosition = player.Position,
            MasterPosition = master.Position,
            FollowPosition = followActor.Position,
            MasterY = master.PosRot.Y,
            PlayerCastRemaining = player.CastInfo?.RemainingTime,
            PlayerInCombat = player.InCombat,
            ForcedMovementDirection = WorldState.Client.ForcedMovementDirection,
            MisdirectionThreshold = autorot.Hints.MisdirectionThreshold,
            DungeonId = autorot.WorldState.DeepDungeon.DungeonId,
            Bounds = autorot.Hints.PathfindMapBounds,
            Center = autorot.Hints.PathfindMapCenter,
            AutoMovePaused = gates.Paused,
            UserMoveRequested = gates.UserMove,
            Moving = gates.Moving,
            MovementBlocked = gates.Blocked,
            VnavPath = gates.VnavPath,
            MoveMightInterruptCast = gates.CastGuard,
            ExternalForcedMovement = autorot.Hints.ForcedMovement != null,
            EscapeHatchHeld = gates.EscapeHatch,
            PvPNoAutoMove = gates.PvP,
            AnimationLock = WorldState.Client.AnimationLock,
            PresetIdle = Autorotation.MiscAI.NormalMovement.LastIdleReason,
            ControllerArrivalHold = ctrl.LastArrivalHold,
            SincePomander = SecondsSinceTick(Math.Max(ActionManagerEx.LastPomanderSendTick, ActionManagerEx.LastManualPomanderUseTick)),
            CastYieldHeld = ActionManagerEx.CastYieldHeld,
            GoalsUrgent = autorot.Hints.GoalsUrgent,
        };

        // note: if there are pending knockbacks, don't update navigation decision to avoid fucking up positioning
        if (player.PendingKnockbacks.Count != 0)
            return HeadStep.NoNavigation;
        var actorTarget = autorot.WorldState.Actors.Find(player.TargetID);
        var decided = followTarget && actorTarget != null
            ? BuildNavigationDecision(player, actorTarget, target, out naviDecision)
            : BuildNavigationDecision(player, master, target, out naviDecision);
        if (decided)
            return HeadStep.Navigated;
        return _naviJob!.HandOff(out naviDecision) ? HeadStep.Background : HeadStep.Navigated;
    }

    // 尋路之後那一段：在主執行緒（沒丟背景、或背景先做完）或背景做完尋路的那條執行緒上跑
    private void ExecuteTail(bool navigated, NavigationDecision naviDecision)
    {
        var player = _exPlayer;
        var master = _exMaster;
        var target = _exTarget;
        var gazeImminent = _exGazeImminent;
        var pyreticImminent = _exPyreticImminent;
        var forbidTargeting = _exForbidTargeting;
        if (navigated)
        {
            _naviDecision = naviDecision;

            // there is a difference between having a small positive leeway and having a negative one for pathfinding, prefer to keep positive
            _naviDecision.LeewaySeconds = Math.Max(0, _naviDecision.LeewaySeconds - 0.1f);
            _naviDecision.CastLeewaySeconds = Math.Max(0, _naviDecision.CastLeewaySeconds - 0.1f);
        }

        var masterIsMoving = TrackMasterMovement();
        var moveWithMaster = masterIsMoving && _followMaster && master != player;
        ForceMovementIn = moveWithMaster || gazeImminent || pyreticImminent ? 0f : _naviDecision.LeewaySeconds;

        TrackPreDodgeAnchor(moveWithMaster || gazeImminent || pyreticImminent);

        if (_config.MoveDelay != 0d && !_exHadNavi && _naviDecision.Destination != null)
            _navStartTime = _ex.Now.AddSeconds(_config.MoveDelay);

        // 📌 這整段是否執行本身就是一個診斷缺口：它不執行時 autorot.Preset 完全不被碰，
        //    使用者手動掛上的預設會原封不動留著，於是「有沒有目標」那個判斷根本不在路徑上。
        //    LogPresetGate 沒印時分不出是被誰擋的，所以這裡把擋住它的條件記下來。
        var presetGateRuns = !forbidTargeting && !cancel;
        LogPresetGateReachable(presetGateRuns, forbidTargeting, cancel);
        if (presetGateRuns)
            MountPreset(_ex.DungeonId, target.Target != null);
        UpdateMovement(player, master, target, gazeImminent || pyreticImminent, _exMisdirectionMode ? _ex.MisdirectionThreshold : default, !forbidTargeting ? autorot.Hints.ActionsToExecute : null);
    }

    // 只掛預設，不影響走位/閃避/選目標。呼叫端持有號誌。
    // 深牢判定用 DeepDungeon.DungeonId：它直接來自遊戲的深牢 instance content director（不在深牢時是 None）。
    private void MountPreset(DeepDungeonState.DungeonType dungeon, bool hasTarget)
    {
        var inDeepDungeon = dungeon != DeepDungeonState.DungeonType.None;
        var autorotAllowed = !_config.AutorotOnlyInDeepDungeon || inDeepDungeon;
        // 深牢裡改用指定的 preset；沒設定或找不到就退回原本的（不是錯誤）。
        var preset = inDeepDungeon ? ResolveDeepDungeonPreset() ?? AIPreset : AIPreset;
        LogPresetGate(hasTarget && autorotAllowed, hasTarget, autorotAllowed);
        autorot.Preset = hasTarget && autorotAllowed ? preset : null;
    }

    // 背景做完尋路後由 NavigationJob 在同一條執行緒上呼叫；error＝尋路擲的例外（後半段就不跑）
    private void ResumeOnPool(NavigationDecision naviDecision, Exception? error)
    {
        try
        {
            if (error == null)
                ExecuteTail(true, naviDecision);
        }
        catch (Exception ex)
        {
            error = ex;
        }
        _semaphore.Release();
        if (error != null)
            Volatile.Write(ref _poolError, error);
    }

    // 背景後半段擲的例外：存起來由主執行緒下一幀經 TakeBackgroundError 取走記 log（不做成沒人觀察的 Task）
    private Exception? _poolError;
    public Exception? TakeBackgroundError() => Interlocked.Exchange(ref _poolError, null);

    /// <summary>背景尋路＋其後的 Execute 後半段。每個 AIBehaviour 一個、重用；號誌保證同一時間最多一個在跑。</summary>
    /// <remarks>
    /// <see cref="Start"/> 之後主執行緒馬上 <see cref="HandOff"/>：搶到就由背景做完尋路接著跑後半段；
    /// 搶不到＝背景已經做完，主執行緒當場拿結果接著跑。兩種接法都與 <c>await</c> 一個 <c>Task.Run</c> 相同。
    /// </remarks>
    private sealed class NavigationJob(AIBehaviour owner) : IThreadPoolWorkItem
    {
        private const int Running = 0, HandedOff = 1, Completed = 2;
        private int _state;
        private NavigationDecision _result;
        private Exception? _error;

        public void Start()
        {
            _result = default;
            _error = null;
            Volatile.Write(ref _state, Running);
            ThreadPool.UnsafeQueueUserWorkItem(this, preferLocal: false);
        }

        /// <summary>主執行緒：true＝後半段交給背景；false＝背景已做完，結果在 <paramref name="result"/>（尋路擲的例外原樣重擲）。</summary>
        public bool HandOff(out NavigationDecision result)
        {
            result = default;
            if (Interlocked.CompareExchange(ref _state, HandedOff, Running) == Running)
                return true;
            if (_error != null)
                ExceptionDispatchInfo.Throw(_error);
            result = _result;
            return false;
        }

        public void Execute()
        {
            try
            {
                _result = owner.BuildNavigationOnPool();
            }
            catch (Exception ex)
            {
                _error = ex;
            }
            if (Interlocked.CompareExchange(ref _state, Completed, Running) == Running)
                return;
            owner.ResumeOnPool(_result, _error);
        }
    }

    // returns null if we're to be idle, otherwise target to attack
    private Targeting SelectPrimaryTarget(Actor player, Actor master)
    {
        // we prefer not to switch targets unnecessarily, so start with current target - it could've been selected manually or by AI on previous frames
        // if current target is not among valid targets, clear it - this opens way for future target selection heuristics
        var targetId = autorot.Hints.ForcedTarget?.InstanceID ?? player.TargetID;
        // 候選與 AIHints.PriorityTargets 是同一批（PotentialTargets 開頭連續、優先度等於最高值的那一段）；每幀都走，直接掃、不另建清單與委派
        var candidates = autorot.Hints.PotentialTargets;
        var numCandidates = 0;
        while (numCandidates < candidates.Count && candidates[numCandidates].Priority == autorot.Hints.HighestPotentialTargetPriority)
            ++numCandidates;

        AIHints.Enemy? target = null;
        for (var i = 0; i < numCandidates; ++i)
        {
            if (candidates[i].Actor.InstanceID == targetId)
            {
                target = candidates[i];
                break;
            }
        }

        // if we don't have a valid target yet, use some heuristics to select some 'ok' target to attack
        // try assisting master, otherwise (if player is own master, or if master has no valid target) just select closest valid target
        if (target == null && master != player)
        {
            var masterTargetId = master.TargetID;
            for (var i = 0; i < numCandidates; ++i)
            {
                if (masterTargetId == candidates[i].Actor.InstanceID)
                {
                    target = candidates[i];
                    break;
                }
            }
        }
        if (target == null && numCandidates > 0)
        {
            // 最近的一個；距離相同時取排在前面的（比較方式與 MinBy 相同）
            target = candidates[0];
            var bestDistSq = (target.Actor.Position - player.Position).LengthSq();
            for (var i = 1; i < numCandidates; ++i)
            {
                var distSq = (candidates[i].Actor.Position - player.Position).LengthSq();
                if (distSq.CompareTo(bestDistSq) < 0)
                {
                    bestDistSq = distSq;
                    target = candidates[i];
                }
            }
        }

        // if the previous line returned no target, there aren't any priority targets at all - give up
        if (target == null)
            return default;

        // TODO: rethink all this... ai module should set forced target if it wants to switch... figure out positioning and stuff
        // now give class module a chance to improve targeting
        // typically it would switch targets for multidotting, or to hit more targets with AOE
        // in case of ties, it should prefer to return original target - this would prevent useless switches
        var targeting = new Targeting(target!, player.Role is Role.Melee or Role.Tank ? 2.6f : 24.5f);

        var pos = autorot.Hints.RecommendedPositional;
        if (pos.Target != null && targeting.Target.Actor == pos.Target)
            targeting.PreferredPosition = pos.Pos;

        return /*autorot.SelectTargetForAI(targeting) ??*/ targeting;
    }

    private void AdjustTargetPositional(Actor player, ref Targeting targeting)
    {
        if (targeting.Target == null || targeting.PreferredPosition == Positional.Any)
            return; // nothing to adjust

        if (targeting.PreferredPosition == Positional.Front)
        {
            // 'front' is tank-specific positional; no point doing anything if we're not tanking target
            if (targeting.Target.Actor.TargetID != player.InstanceID)
                targeting.PreferredPosition = Positional.Any;
            return;
        }

        // if target-of-target is player, don't try flanking, it's probably impossible... - unless target is currently casting (TODO: reconsider?)
        // skip if targeting a dummy, they don't rotate
        if (targeting.Target.Actor.TargetID == player.InstanceID && targeting.Target.Actor.CastInfo == null && targeting.Target.Actor.NameID != 541)
            targeting.PreferredPosition = Positional.Any;
    }

    // remembers the position player was standing at right before a forced dodge, so we can try to walk back to it once the dodge is over
    private void TrackPreDodgeAnchor(bool forcedByExternalFactor)
    {
        if (!_config.ReturnToPreDodgePosition)
        {
            _preDodgeAnchor = null;
            _wasForcedDodging = false;
            return;
        }

        var playerPos = _ex.PlayerPosition;
        var forcedDodging = !forcedByExternalFactor && ForceMovementIn <= 0f && _naviDecision.Destination != null;
        if (forcedDodging && !_wasForcedDodging)
            _preDodgeAnchor = playerPos; // just started dodging - remember where we came from
        _wasForcedDodging = forcedDodging;

        if (_preDodgeAnchor == null)
            return;

        if (!forcedDodging && (playerPos - _preDodgeAnchor.Value).LengthSq() < 1f)
            _preDodgeAnchor = null; // arrived back, done
        else if (!forcedDodging && !IsAnchorSafe(_preDodgeAnchor.Value))
            _preDodgeAnchor = null; // spot became dangerous or is out of bounds - give up
        else if (_ex.Now > _preDodgeAnchorExpiry)
            _preDodgeAnchor = null; // took too long, give up and let normal positioning take over
        if (forcedDodging)
            _preDodgeAnchorExpiry = _ex.Now.AddSeconds(_config.ReturnToPreDodgePositionTimeout);
    }

    // true for Gold Saucer minigames, where standing further into a safe zone than strictly necessary costs nothing meaningful (as opposed to dungeons/trials/raids, where positioning still needs to stay precise)
    private bool IsCasualContent() => autorot.Bossmods.ActiveModule?.Info?.GroupType == BossModuleInfo.GroupType.GoldSaucer;

    // true if pos is inside the arena bounds and not inside any (even future) forbidden zone
    // 後半段可能在執行緒池上：這一次有丟背景尋路時讀交給它的那份危險區快照（同一幀、內容相同），沒丟時後半段一定在主執行緒、讀 hints 本身
    private bool IsAnchorSafe(WPos pos)
    {
        if (!_ex.Bounds.Contains(pos - _ex.Center))
            return false;
        if (_exLaunched)
        {
            foreach (var z in _naviForbidden)
                if (z.Item1(pos) <= 0f)
                    return false;
            return true;
        }
        foreach (var z in autorot.Hints.ForbiddenZones)
            if (z.shapeDistance(pos) <= 0f)
                return false;
        return true;
    }

    // true＝當場決定、不必尋路（decision 就是結果）；false＝尋路已丟到背景（_naviJob），由呼叫端接著 HandOff
    private bool BuildNavigationDecision(Actor player, Actor master, Targeting targeting, out NavigationDecision decision)
    {
        decision = default;
        if (_config.ForbidMovement || _config.ForbidAIMovementMounted && player.MountId != 0
            || autorot.Hints.ImminentSpecialMode.mode == AIHints.SpecialMode.NoMovement && autorot.Hints.ImminentSpecialMode.activation <= WorldState.FutureTime(1d))
        {
            decision = new() { LeewaySeconds = float.MaxValue };
            return true;
        }

        // 下面那行的「玩家座標 × 亂數」看起來像筆誤，與上游同形，主體刻意不改：
        // 這個欄位的語意是**方向**不是座標（AIHints.ForcedMovement 的註解：「character will move in specified direction」），
        // MovementOverride.DirectionToDestination 只取 Angle.FromDirection(X, Z)、長度整個丟掉 ⇒ 實際效果是「每幀換一個亂數方向」，
        // 冰結需要的「持續移動」有被滿足。唯一真正會壞的退化情形（玩家站在世界原點 ⇒ 零向量）在下方單獨擋下。
        if (autorot.Hints.ImminentSpecialMode.mode == AIHints.SpecialMode.Freezing && autorot.Hints.ImminentSpecialMode.activation <= WorldState.FutureTime(2.1d))
        {
            var randomO1 = random.NextSingle() * 2f - 1f;
            var randomO2 = random.NextSingle() * 2f - 1f;
            var dir = new WPos(player.Position.X * randomO1, player.Position.Z * randomO2).ToVec3();
            // 退化防護：玩家剛好站在世界原點（X==0 且 Z==0）時上面那個乘法會得到零向量，
            // 而 MovementOverride.DirectionToDestination 對 `DesiredDirection.Value == default` 是 `return null`＝AI 完全不動；
            // AIController.Update 又只在 `ForcedMovement == null` 時才接手，所以寫進去的零向量會把平常的自動移動也一起壓掉。
            // 退回純亂數方向與原意（每幀換一個亂數方向）一致。刻意只擋「剛好等於 default」這一個情形，其餘與上游逐位元相同。
            if (dir == default)
                dir = new WDir(randomO1, randomO2) is var d && d != default ? d.ToVec3() : new WDir(1f, default).ToVec3();
            autorot.Hints.ForcedMovement = dir;
            FreezingWander = true;
            decision = new() { LeewaySeconds = float.MaxValue };
            return true;
        }

        Actor? forceDestination = null;
        var interactTarget = autorot.Hints.InteractWithTarget;
        if (interactTarget != null)
            forceDestination = interactTarget;
        else if (_followMaster)
        {
            forceDestination = master;
        }

        // 🔴 `master != player` 這個條件不能漏（初次判定 `_followMaster = master != player` 也有它）：少了它，solo 時（master 就是自己）
        //    只要在戰鬥中移動超過 10y 就會把 _followMaster 重新設成 true，下面的分支拿「master」當跟隨目標，
        //    等於在自己腳下種一個權重 1.0 的目標點（GoalSingleTarget(master, ...)），
        //    壓過所有小權重的走位提示（例如風箏的 0.05），表現成「AI 一直想站回原地」而不報錯。
        _followMaster = master != player && interactTarget == null && (_config.FollowDuringCombat || !master.InCombat || (_masterPrevPos - _masterMovementStart).LengthSq() > 100f) && (_config.FollowDuringActiveBossModule || autorot.Bossmods.ActiveModule?.StateMachine.ActiveState == null) && (_config.FollowOutOfCombat || master.InCombat);

        var forbiddenZoneCushion = _config.PreferredDistance + (IsCasualContent() ? _config.CasualSafetyMargin : 0f);

        // while actually dodging something, prefer moving behind the target over its front/flanks, and avoid simply backing away from it;
        // this is only a tie-breaker among otherwise equally-safe cells, so it never overrides actual AOE safety
        // 🔑 有模組正在風箏時不要加「別後退」的懲罰：那一項每遠離 1y 約 −0.5，而風箏的目標區只有 0.05，
        //    兩者放在同一個權重場裡風箏必然被靜默碾平（使用者只看到「開了風箏但角色不退」）。
        //    只拿掉這個偏好項，「躲到目標背後」與所有實際閃避判定都不受影響。
        if (autorot.Hints.ForbiddenZones.Count != 0 && targeting.Target != null)
            autorot.Hints.GoalZones.Add(autorot.Hints.GoalDodgeDirection(targeting.Target.Actor, player.Position, penalizeRetreat: !autorot.Hints.WantKiting));

        if (_followMaster)
        {
            if (forceDestination != null && forceDestination.OID != master.OID && autorot.Hints.PathfindMapBounds.Contains(forceDestination.Position - autorot.Hints.PathfindMapCenter))
            {
                autorot.Hints.GoalZones.Add(autorot.Hints.GoalProximity(forceDestination, 3.5f, 100f));
            }
            var target = autorot.WorldState.Actors.Find(player.TargetID);
            var masterInBounds = !_config.StayWithinArenaBounds || autorot.Hints.PathfindMapBounds.Contains(master.Position - autorot.Hints.PathfindMapCenter);
            if (!_config.FollowTarget || _config.FollowTarget && target == null)
            {
                if (masterInBounds)
                    autorot.Hints.GoalZones.Add(autorot.Hints.GoalSingleTarget(master, Positional.Any, _config.FollowTarget && player.InCombat ? _config.MaxDistanceToTarget : _config.MaxDistanceToSlot));
            }
            else if (_config.FollowTarget && target != null && AIPreset == null)
            {
                var positional = _config.DesiredPositional;
                var mindist = _config.MinDistance;
                var maxdist = _config.MaxDistanceToTarget;
                if (positional is Positional.Rear or Positional.Flank && (target.CastInfo == null && target.NameID != 541u && target.TargetID == player.InstanceID || target.Omnidirectional)) // if player is target, rear/flank is usually impossible unless target is casting
                    positional = Positional.Any;
                if (masterInBounds)
                    autorot.Hints.GoalZones.Add(autorot.Hints.GoalSingleTarget(master, positional, positional != Positional.Any ? 2.6f : maxdist));

                if (mindist != default && target.InstanceID != player.InstanceID && interactTarget == null)
                {
                    var hitboxradius = target.HitboxRadius;
                    var maxAdj = hitboxradius + maxdist;
                    var min = hitboxradius + mindist;
                    var max = maxAdj > min ? maxAdj : min + 1f;
                    autorot.Hints.GoalZones.Add(autorot.Hints.GoalDonut(target.Position, min, max, 2f));
                }
            }
            if (_preDodgeAnchor != null && !_wasForcedDodging)
                autorot.Hints.GoalZones.Add(autorot.Hints.GoalProximity(_preDodgeAnchor.Value, 3f, 1.5f));
            LaunchNavigation(player, forbiddenZoneCushion);
            return false;
        }

        // TODO: remove this once all rotation modules are fixed
        if (autorot.Hints.GoalZones.Count == 0 && targeting.Target != null)
            autorot.Hints.GoalZones.Add(_fallbackGoal.SingleTarget(autorot.Hints, targeting.Target.Actor, targeting.PreferredPosition, targeting.PreferredRange));
        if (_preDodgeAnchor != null && !_wasForcedDodging)
            autorot.Hints.GoalZones.Add(autorot.Hints.GoalProximity(_preDodgeAnchor.Value, 3f, 1.5f));
        LaunchNavigation(player, forbiddenZoneCushion);
        return false;
    }

    // 主執行緒：把 NavigationDecision.Build 會讀的輸入全部抄進 _navi* 欄位，再丟到背景
    private void LaunchNavigation(Actor player, float forbiddenZoneCushion)
    {
        var hints = autorot.Hints;
        // 放在所有目標區之後：「GoalZones 為空才補預設目標」的判斷不可被外部要求的目標區擋掉。
        ExternalApproachRequest.AddGoal(hints, WorldState, player);
        // 診斷用：記下丟進尋路的那一刻有幾個目標區（丟到背景之後主執行緒就會把 hints 清掉了）
        _naviGoalZoneCount = hints.GoalZones.Count;
        _naviFutureZones = hints.SnapshotFutureZones();
        var forbidden = hints.ForbiddenZones;
        if (_naviForbidden.Length != forbidden.Count)
            _naviForbidden = forbidden.Count == 0 ? [] : new (Func<WPos, float>, DateTime, ulong)[forbidden.Count];
        forbidden.CopyTo(_naviForbidden);
        var goals = hints.GoalZones;
        if (_naviGoals.Length != goals.Count)
            _naviGoals = goals.Count == 0 ? [] : new Func<WPos, float>[goals.Count];
        goals.CopyTo(_naviGoals);
        var preview = hints.PreviewForbiddenZones;
        if (_naviPreview.Length < preview.Count)
            _naviPreview = new (Func<WPos, float>, DateTime)[preview.Count];
        preview.CopyTo(_naviPreview);
        if (_naviPreviewCount > preview.Count)
            Array.Clear(_naviPreview, preview.Count, _naviPreviewCount - preview.Count);
        _naviPreviewCount = preview.Count;
        _naviMap = hints.CapturePathfindMap();
        _naviNow = WorldState.CurrentTime;
        _naviPosition = player.Position;
        _naviCasting = player.CastInfo != null;
        _naviSpeed = autorot.Bossmods.WorldState.Client.MoveSpeed;
        _naviCushion = forbiddenZoneCushion;
        _naviAvoidFutureAOEs = _config.AvoidFutureAOEs;
        _naviActivationCushion = _config.ActivationTimeCushion;
        _naviCastCushion = _config.SeparateCastCushion ? Math.Max(0f, _config.CastActivationTimeCushion) : float.NaN;
        _naviCtx.UrgentOrderFraction = _config.KeepUrgentZoneOrder ? NavigationDecision.UrgentOrderShare : 0f;
        _naviStickyOn = _config.NavigationReversalDebounce;
        _naviStickyDelay = _config.NavigationReversalDelay;
        _exLaunched = true;
        (_naviJob ??= new(this)).Start();
    }

    // 在執行緒池上跑；只讀 LaunchNavigation 抄好的欄位（與 NavigationDecision.Build 同一套步驟）
    private NavigationDecision BuildNavigationOnPool()
    {
        AIHints.InitPathfindMap(_naviCtx.Map, in _naviMap);
        NavigationDecision.Hysteresis? sticky = null;
        if (_naviStickyOn)
        {
            _naviSticky.SwitchDelay = _naviStickyDelay;
            sticky = _naviSticky;
        }
        else
        {
            _naviSticky.Reset();
        }
        return NavigationDecision.BuildFromSnapshot(_naviCtx, _naviNow, _naviPosition, _naviCasting, _naviForbidden, _naviGoals, _naviFutureZones, null,
            _naviSpeed, _naviCushion, _naviAvoidFutureAOEs, _naviActivationCushion, sticky, _naviCastCushion);
    }

    private void FocusMaster(Actor master)
    {
        var masterChanged = Service.TargetManager.FocusTarget?.EntityId != master.InstanceID;
        if (masterChanged)
        {
            ctrl.SetFocusTarget(master);
            _masterPrevPos = _masterMovementStart = master.Position;
            _masterLastMoved = WorldState.CurrentTime.AddSeconds(-1d);
        }
    }

    private bool TrackMasterMovement()
    {
        // keep track of master movement
        // idea is that if master is moving forward (e.g. running in outdoor or pulling trashpacks in dungeon), we want to closely follow and not stop to cast
        var masterIsMoving = true;
        if (_ex.MasterPosition != _masterPrevPos)
        {
            _masterLastMoved = _ex.Now;
            _masterPrevPos = _ex.MasterPosition;
        }
        else if ((_ex.Now - _masterLastMoved).TotalSeconds > 0.5d)
        {
            // master has stopped, consider previous movement finished
            _masterMovementStart = _masterPrevPos;
            masterIsMoving = false;
        }
        // else: don't consider master to have stopped moving unless he's standing still for some small time

        return masterIsMoving;
    }

    #region 移動為什麼沒發生 —— 三個狀態轉換診斷

    // 📌 只在狀態翻轉時記一行（這些判斷每幀都會走到）；預設集掛載兩支走 Information，擁有權換手與「算不出目的地」逐筆走 Debug、每分鐘由 MovementLog 彙總一行 Information。
    //    旗標一律 static：換角會重建 AIBehaviour，實例旗標會讓同一句重播。
    // 🔑 三行合起來把「角色不動」拆成互斥的三種原因：① 預設集根本沒掛上（沒有主要目標）⇒ 自動移動模組整段不執行
    //    ② 預設集掛上了、AI 也讓位了，但自動移動模組沒寫出方向　③ 沒人讓位，AI 自己有目標區卻算不出目的地（尋路回 null）

    private static bool? _loggedPresetGate;

    /// <summary>
    /// 把「自動循環預設被掛上／卸下」講出來。這是<b>趕路時什麼都沒發生</b>的頭號嫌疑。
    /// </summary>
    /// <remarks>
    /// 🔴 <c>Preset</c> 被卸下時 <c>RotationModuleManager</c> 會 Dispose 掉預設集裡的所有模組，
    /// 包含「自動移動」——於是它的 <c>Execute</c> 整段不跑：<b>不寫 ForcedMovement，也不產生
    /// 移動目標視覺化</b>。使用者看到的就是「站著不動、連提示線都沒有」。
    /// ⚠️ 脫戰趕路時場上的被動怪在 <c>AIHintsBuilder.FillEnemies</c> 只拿到
    /// <c>PriorityUndesirable</c>（-3），進不了 <c>AIHints.PriorityTargets</c>
    /// ⇒ <c>SelectPrimaryTarget</c> 選不到任何目標 ⇒ 這個閘門必然關著。
    /// </remarks>
    private void LogPresetGate(bool on, bool hasTarget, bool autorotAllowed)
    {
        if (_loggedPresetGate == on)
            return;
        _loggedPresetGate = on;
        if (on)
        {
            Service.Logger.Information("[AI] 自動循環預設已掛上（有主要目標且允許出招）：預設集裡的模組從現在起每幀執行，「自動移動」模組會開始寫移動方向與標線。");
        }
        else
        {
            var why = !hasTarget
                ? "沒有主要目標（脫戰趕路時場上的被動怪優先度是 -3，進不了 PriorityTargets）"
                : "目前不允許出招（只在深牢出招的開關擋住）";
            Service.Logger.Information($"[AI] 自動循環預設已卸下：{why}。⚠️ 這代表預設集裡的「自動移動」模組**整段不執行** —— 不寫移動方向、也不畫移動目標標線，趕路完全交給 AI 自動走位處理。");
        }
    }

    private static bool? _loggedPresetGateReachable;

    /// <summary>
    /// 講出「掛／卸預設的那個判斷這一段到底有沒有被執行」。
    /// </summary>
    /// <remarks>
    /// 🔴 <see cref="LogPresetGate"/> 沒印任何東西時有兩種完全不同的意思：
    /// <list type="number">
    /// <item>閘門有跑、狀態一直沒變 —— 但這不可能靜默，<c>_loggedPresetGate</c> 是 <c>static bool?</c> 起始 <c>null</c>，<b>每個 session 第一次呼叫必定會印</b>。</item>
    /// <item>閘門<b>整段沒被執行</b>（<c>ForbidActions</c>／AFK／凝視／Pyretic／<c>cancel</c> 任一成立）；這支記下是被哪個開關擋的。</item>
    /// </list>
    /// <para>
    /// 契約：這一段不執行時 <c>autorot.Preset</c> 完全不被 AI 碰 —— 手動掛上的預設原封
    /// 不動繼續跑，「沒有主要目標就卸下預設」那條規則在這個狀態下不成立；走位與閃避
    /// 不受影響（<c>UpdateMovement</c> 在這個判斷之外）。
    /// </para>
    /// </remarks>
    private void LogPresetGateReachable(bool runs, bool forbidTargeting, bool cancelled)
    {
        if (_loggedPresetGateReachable == runs)
            return;
        _loggedPresetGateReachable = runs;
        if (runs)
            LogGateReason("[AI] 預設掛載判斷恢復執行：改由「有沒有主要目標」決定掛不掛預設。", ref _saidGateRuns);
        else if (cancelled)
            LogGateReason("[AI] 預設掛載判斷不執行：AI 正在停用／切換預設（cancel）。", ref _saidGateCancelled);
        else
            LogGateReason("[AI] 預設掛載判斷不執行：禁止出招／AFK／凝視或 Pyretic 將至。", ref _saidGateForbidden);
    }

    // MultiMode 每次換角都重建 AIBehaviour，實例旗標跟著歸零 —— 記在 static 才擋得住重播：
    // 同一個理由整場遊戲只用 Information 講一次完整的一行，之後同理由降 Verbose。
    // 契約：只從 Execute 的信號量區段內碰；最壞情況是重複印一行，不必上鎖。
    private static bool _saidGateRuns, _saidGateCancelled, _saidGateForbidden;

    private static void LogGateReason(string msg, ref bool alreadySaid)
    {
        if (alreadySaid)
        {
            Service.Logger.Verbose(msg);
            return;
        }
        alreadySaid = true;
        Service.Logger.Information(msg);
    }

    private static bool _loggedYieldMovement;
    /// <summary>兩個方向的長說明各印過了沒；印過之後只留短行。</summary>
    private static bool _explainedYieldMovement;
    private static bool _explainedTakeBackMovement;

    /// <summary>
    /// 把「AI 把移動讓給預設集的自動移動模組」講出來。
    /// </summary>
    /// <remarks>
    /// 🔴 讓位期間本 AI <b>完全不設</b> <c>NaviTargetPos</c>。若角色同時也不動，代表接手的那一方
    /// 也沒有寫出方向 —— 那就是「兩邊都不動」的殭屍狀態，必須看這一行才分得出來是誰的問題。
    /// <para>⚠️ 換手若只是因為「沒有人要求移動」（<see cref="Autorotation.MiscAI.NormalMovement.IdleNoDestination"/>）就走 <c>Verbose</c>：那是閒置常態，而且對應的 <c>[NormalMovement]</c> 說明行也降了同一級。</para>
    /// </remarks>
    private void LogMovementOwnership(bool yield)
    {
        if (yield == _loggedYieldMovement)
            return;
        _loggedYieldMovement = yield;
        // 長說明只印第一次：翻轉本身是有用的訊號，但每次都重印整段說明純粹是雜訊。
        // 兩個方向各記一個旗標，兩邊的說明都至少出現一次。
        bool explain;
        if (yield)
        {
            explain = !_explainedYieldMovement;
            _explainedYieldMovement = true;
        }
        else
        {
            explain = !_explainedTakeBackMovement;
            _explainedTakeBackMovement = true;
        }
        var msg = yield
            ? (explain ? "[AI] 移動擁有權交給預設集的「自動移動」模組：本 AI 這段期間完全不設導航目標。若角色同時站著不動，代表接手的那一方也沒寫出移動方向。" : "[AI] 移動擁有權交給預設集的「自動移動」模組")
            : (explain ? "[AI] 移動擁有權回到 AI 自動走位：預設集裡的「自動移動」模組沒有舉手（不在預設集裡、Destination 軌設成 None、或它這一段算不出目的地而主動交還——後者上一行會有同級的 [NormalMovement] 說明）。" : "[AI] 移動擁有權回到 AI 自動走位");
        if (Autorotation.MiscAI.NormalMovement.IdleNoDestination)
        {
            Service.Logger.Verbose(msg);
            return;
        }
        Service.Logger.Debug(msg);
        MovementLog.Digest.Record(yield ? MovementLog.YieldToPreset : MovementLog.BackToAI, _ex.Now);
    }

    /// <summary>建導航決策那一刻場上有幾個目標區；給下面那支診斷區分「沒人給方向」與「給了方向但算不出來」。</summary>
    private int _naviGoalZoneCount;
    private static bool _loggedNoDestination;

    /// <summary>
    /// 把「有人給了目標區，尋路卻算不出目的地」講出來 —— 這正是趕路「走幾步就停」的形狀。
    /// </summary>
    /// <remarks>
    /// <c>NavigationDecision.Build</c> 在最佳格就是玩家腳下時回傳 <c>Destination == null</c>，
    /// 而那有兩種完全不同的成因：<b>真的已經站在最好的位置</b>，或<b>目標區根本沒被 rasterize</b>
    /// （玩家格出了尋路視窗、或本地副本與存活 List 的 race）。
    /// 🔴 「有目標區卻回 null」與「權重全 0」都不足以判成後者：玩家真的就站在最高權重格、以及安全優先閘門（沒畫上權重場）都是正常結果。
    /// 判準見 <see cref="IsNaviStuck"/>。
    /// </remarks>
    private void LogNoDestination(bool evaluated, bool stuck)
    {
        // 🔴 讓位期間「連問都沒問」——本 AI 的導航決策這一段根本不會被使用，
        //    把它當成 false 會印出**假的**「導航恢復」（實際上只是移動擁有權換手，尋路什麼都沒改變）。
        //    不知道的時候就什麼都不宣稱，維持上一次的判斷（同款解法見 MovementOverride.LogFollowPathYield）。
        if (!evaluated)
            return;
        if (stuck == _loggedNoDestination)
            return;
        _loggedNoDestination = stuck;
        Service.Logger.Debug(stuck
            ? $"[AI] 導航算不出目的地：丟進尋路時場上有 {_naviGoalZoneCount} 個目標區，尋路卻回報「已經在最佳位置」⇒ 這一段不會移動。{_naviDecision.DiagSummary()}"
            : "[AI] 導航恢復：尋路重新算得出目的地。");
        if (stuck)
            MovementLog.Digest.Record(MovementLog.AINoDestination, _ex.Now);
    }

    /// <summary>
    /// 尋路回 <c>null</c> 是不是<b>真的</b>異常。
    /// </summary>
    /// <remarks>
    /// 三個判準，任一成立就算異常：①玩家格根本不在尋路視窗內 ⇒ 目標區對他完全沒有作用。
    /// ②目標區畫上去了，整張權重場卻還是 0（或更低）⇒ 畫了等於沒畫。
    /// ③場上有權重更高的格子，尋路卻回 null ⇒ 明明有更好的位置卻不去。
    /// 其餘情形（玩家格權重就是場上最高，而且那個最高是正的）都是<b>正確行為</b>，不該報。
    /// 🔴 ②一定要帶上 <c>DiagGoalsRasterized</c>：沒有 rasterize 而權重全 0 是安全優先閘門（見 <c>NavigationDecision.Build</c>），那是刻意行為，不是異常。
    /// 📌 <c>Map.MaxPriority</c> 的初值就是 <c>0f</c>，②用 <c>&lt;= 0f</c> 是對「從來沒有被抬高過」的精確比對；用寬的 epsilon 會把「玩家站在一個小的、真實存在的最高點」誤報成異常。
    /// </remarks>
    private static bool IsNaviStuck(in NavigationDecision navi)
        => !navi.DiagPlayerInWindow
        || (navi.DiagGoalsRasterized && navi.DiagMaxPriority <= 0f)
        || navi.DiagMaxPriority > navi.DiagPlayerPriority + 1e-4f;

    private DateTime _stillInDangerSince, _stillInDangerLogged;

    /// <summary>
    /// 腳下危險區 1.5 秒內生效、尋路有目的地，角色卻沒在動：每秒最多一行，列出這一幀擋住移動的全部原因。
    /// </summary>
    /// <remarks>
    /// 只讀，不改任何移動決策。玩家格危險度＝生效秒數扣掉 ActivationTimeCushion（0＝已在緩衝內）。
    /// 要連續 0.5 秒才記：危險區剛出現那一刻，角色下一幀才起步，不算。
    /// 玩家格不可通行（負值）時看不出生效時間，改看覆蓋腳下的禁區：1.5 秒內有一個要生效才記（只在節流放行後才掃）。
    /// 契約：只從 UpdateMovement 呼叫（Execute 後半段，號誌區段內），讀的遊戲狀態都來自 _ex 快照。
    /// </remarks>
    private void LogStillInDanger(bool yieldMovement, string? branchReason, bool mustMoveNow)
    {
        ref readonly var navi = ref _naviDecision;
        var g = navi.DiagPlayerMaxG;
        var cushion = _naviActivationCushion;
        var blockedCell = g < 0f;
        // PvP 區域本來就不自動走位：不動是刻意的，不記
        var imminent = !_ex.PvPNoAutoMove && navi.Destination != null && navi.DiagPlayerInWindow && !_ex.Moving && (blockedCell || g == 0f || g + cushion <= 1.5f);
        if (!imminent)
        {
            _stillInDangerSince = default;
            return;
        }
        if (_stillInDangerSince == default)
            _stillInDangerSince = _ex.Now;
        var still = (_ex.Now - _stillInDangerSince).TotalSeconds;
        if (still < 0.5d || (_ex.Now - _stillInDangerLogged).TotalSeconds < 1d)
            return;
        _stillInDangerLogged = _ex.Now;
        var centerSoonest = SoonestZoneAt(_ex.PlayerPosition);
        var blockedSoonest = blockedCell ? centerSoonest : 0d;
        if (blockedSoonest > 1.5d)
            return; // 站在場地邊界格、腳下沒有快生效的禁區：不是「該閃卻沒動」

        var reasons = new List<string>(4);
        if (branchReason != null)
            reasons.Add(branchReason);
        if (yieldMovement)
            reasons.Add("讓位給預設集的「自動移動」模組（本 AI 不設導航目標）");
        var target = ctrl.NaviTargetPos;
        // 這三道擋的是所有自動移動（含預設集的自動移動模組），讓位時也要列
        if (_ex.AutoMovePaused)
            reasons.Add("「暫停自動移動」鍵按著，或其他插件暫停了自動移動與閃避");
        if (_ex.EscapeHatchHeld)
            reasons.Add("逃生鍵（詠唱期間允許移動需按住的按鍵）按著");
        if (_ex.UserMoveRequested)
            reasons.Add("使用者有移動輸入，AI 讓位");
        if (target == null && !yieldMovement && branchReason == null)
        {
            if (_ex.Now < _navStartTime)
                reasons.Add($"MoveDelay：目的地出現後先等 {_config.MoveDelay:f1} 秒（還剩 {(_navStartTime - _ex.Now).TotalSeconds:f1} 秒）");
            if (!mustMoveNow)
                reasons.Add($"MovementUrgencyThreshold＝{_config.MovementUrgencyThreshold:f1} 秒：尋路餘裕 {(ForceMovementIn == float.MaxValue ? "無限" : ForceMovementIn.ToString("f1"))} 秒仍大於門檻，判定還不急");
        }
        // 讓位時方向由預設集寫進 Hints.ForcedMovement，下游照樣過這兩道
        if (target != null || yieldMovement)
        {
            if (_ex.VnavPath)
                reasons.Add("vnavmesh 回報路徑執行中，BMR 讓路");
            if (_ex.MovementBlocked)
                reasons.Add("移動被出招鎖住（MovementBlocked）");
        }
        if (yieldMovement)
            reasons.Add(_ex.ExternalForcedMovement ? "預設集這一幀有寫出移動方向（Hints.ForcedMovement）" : $"預設集這一幀沒寫出移動方向：{DescribePresetIdle(_ex.PresetIdle)}");
        if (target != null)
        {
            if (!ctrl.AllowInterruptingCastByMovement && _ex.MoveMightInterruptCast)
                reasons.Add($"保護詠唱：移動可能打斷詠唱（詠唱剩 {_ex.PlayerCastRemaining ?? 0f:f1} 秒、尋路餘裕 {navi.LeewaySeconds:f1} 秒）");
            if (!yieldMovement && _ex.ExternalForcedMovement)
                reasons.Add("其他來源已指定移動方向（Hints.ForcedMovement），AI 的導航目標不被採用");
            if ((target.Value - _ex.PlayerPosition).LengthSq() <= 0.001f)
                reasons.Add("導航目標就在腳下");
        }
        AddControllerReasons(reasons, target != null && _ex.ControllerArrivalHold, _config.ArrivalHoldDistance, _ex.SincePomander);
        if (reasons.Count == 0)
            reasons.Add("找不到擋住的閘門（導航目標已交給控制器；可能是遊戲本身此刻不收移動輸入，例如被束縛或動作鎖定，見下一行的遊戲狀態）");
        var dist = (navi.Destination!.Value - _ex.PlayerPosition).Length();
        var cell = blockedCell
            ? $"玩家站在不可通行格（場地邊界或障礙物），覆蓋腳下的禁區最早 {blockedSoonest:f1} 秒後生效；緩衝 {cushion:f1} 秒"
            : centerSoonest == double.MaxValue
                ? $"玩家格危險度 {g:f2} 秒＋緩衝 {cushion:f1} 秒；中心不在禁區內，是格子層級的危險度"
                : $"玩家格危險度 {g:f2} 秒＋緩衝 {cushion:f1} 秒";
        Service.Logger.Information($"[AI] 腳下危險區即將生效（{cell}）、尋路目的地在 {dist:f1} 碼外，角色卻已 {still:f1} 秒沒動（動畫鎖 {_ex.AnimationLock:f2} 秒）：{string.Join("；", reasons)}");
        LogDangerSources(_ex.PlayerPosition);
    }

    // 覆蓋 pos 的禁區最早幾秒後生效（已生效＝0、沒有＝MaxValue）；禁區來源與 LogDangerSources 相同
    private double SoonestZoneAt(WPos pos)
    {
        var soonest = double.MaxValue;
        if (_exLaunched)
        {
            foreach (var z in _naviForbidden)
                if (z.Item1(pos) <= 0f)
                    soonest = Math.Min(soonest, Math.Max(0d, (z.Item2 - _ex.Now).TotalSeconds));
        }
        else
        {
            foreach (var z in autorot.Hints.ForbiddenZones)
                if (z.shapeDistance(pos) <= 0f)
                    soonest = Math.Min(soonest, Math.Max(0d, (z.activation - _ex.Now).TotalSeconds));
        }
        return soonest;
    }

    // 緊跟在上面那行之後（同樣每秒最多一次）。後半段可能在執行緒池上：禁區讀丟進尋路的那份快照，查 actor 與模組的部分排到框架執行緒再寫 log
    private void LogDangerSources(WPos pos)
    {
        var now = _ex.Now;
        var inside = 0;
        var soonest = double.MaxValue;
        List<ulong>? sources = null;
        if (_exLaunched)
        {
            foreach (var z in _naviForbidden)
                TallyZoneAt(z.Item1, z.Item2, z.Item3, pos, now, ref inside, ref soonest, ref sources);
        }
        else
        {
            foreach (var z in autorot.Hints.ForbiddenZones)
                TallyZoneAt(z.shapeDistance, z.activation, z.Source, pos, now, ref inside, ref soonest, ref sources);
        }
        var head = $"[AI] 腳下危險區來源：覆蓋腳下的禁區 {inside} 個（{(inside == 0 ? "沒有一個蓋到玩家格，可能是仇恨範圍或場地邊界" : $"最早 {soonest:f1} 秒後生效")}）；";
        var ids = sources == null ? [] : sources.ToArray();
        var ws = WorldState;
        try
        {
            _ = Service.Framework.Run(() => EmitDangerSources(head, pos, ids, ws));
        }
        catch (Exception)
        {
            Service.Logger.Information(head + "（排不進框架執行緒，略過模組與讀條查詢）");
        }
    }

    private static void TallyZoneAt(Func<WPos, float> shape, DateTime activation, ulong source, WPos pos, DateTime now, ref int inside, ref double soonest, ref List<ulong>? sources)
    {
        if (shape(pos) > 0f)
            return;
        ++inside;
        soonest = Math.Min(soonest, Math.Max(0d, (activation - now).TotalSeconds));
        if (source != 0 && (sources == null || (sources.Count < 3 && !sources.Contains(source))))
            (sources ??= []).Add(source);
    }

    // 框架執行緒；卸載後 AIHintsBuilder.Current 為 null，只寫前半。遊戲狀態比上一行晚 1 幀
    private static void EmitDangerSources(string head, WPos pos, ulong[] ids, WorldState ws)
    {
        try
        {
            var sb = new System.Text.StringBuilder(head);
            if (AIHintsBuilder.Current is { } builder)
                builder.DescribeDangerAt(pos, ids, sb);
            AppendInputLocks(sb, ws);
            Service.Logger.Information(sb.ToString());
        }
        catch (Exception ex)
        {
            Service.Logger.Information($"{head}（查來源失敗：{ex.GetType().Name}）");
        }
    }

    // 常態旗標不列：它們為真不代表擋輸入，列了只會淹掉真正的那一個
    private static bool IsRoutineCondition(ConditionFlag f)
        => f is ConditionFlag.NormalConditions or ConditionFlag.InCombat or ConditionFlag.BoundByDuty or ConditionFlag.BoundByDuty56 or ConditionFlag.BoundByDuty95 or ConditionFlag.InDeepDungeon or ConditionFlag.InDutyQueue;

    // 框架執行緒：此刻為真的 Condition（略過常態旗標）與身上 Status 表 LockMovement／LockControl 為真的狀態
    private static void AppendInputLocks(System.Text.StringBuilder sb, WorldState ws)
    {
        sb.Append("；遊戲狀態：為真的 Condition＝");
        var n = 0;
        var cond = Service.Condition;
        for (var i = 0; i < cond.MaxEntries; ++i)
        {
            if (!cond[i] || IsRoutineCondition((ConditionFlag)i))
                continue;
            sb.Append(n++ == 0 ? "" : "、").Append(((ConditionFlag)i).ToString());
        }
        if (n == 0)
            sb.Append("無（已略過一般／戰鬥中／任務中／深層迷宮／排隊中）");
        sb.Append("；鎖移動／鎖操作的狀態＝");
        n = 0;
        if (ws.Party.Player() is { } player)
        {
            foreach (ref readonly var s in player.Statuses.AsSpan())
            {
                if (s.ID == 0 || Service.LuminaRow<Lumina.Excel.Sheets.Status>(s.ID) is not { } row || !(row.LockMovement || row.LockControl))
                    continue;
                var kind = row.LockMovement && row.LockControl ? "鎖移動＋鎖操作" : row.LockMovement ? "鎖移動" : "鎖操作";
                var left = (s.ExpireAt - ws.CurrentTime).TotalSeconds;
                sb.Append(n++ == 0 ? "" : "、").Append($"{Utils.StatusString(s.ID)}（{kind}，剩 {(left is >= 0d and < 3600d ? left.ToString("f1") : "?")} 秒）");
            }
        }
        if (n == 0)
            sb.Append("無");
    }

    /// <summary>魔陶器送出後這麼久內算「遊戲不收移動」：遊戲停步約 1.0 秒、從效果封包起算，送出到效果封包另有 0.1～0.4 秒。</summary>
    public const double PomanderMoveLockSeconds = 1.5;

    private static double SecondsSinceTick(long tick) => tick == 0 ? double.MaxValue : (Environment.TickCount64 - tick) / 1000d;

    /// <summary>只給 LogStillInDanger：控制器到點停留、魔陶器停步兩個原因；純函式，不讀任何狀態。</summary>
    internal static void AddControllerReasons(List<string> reasons, bool arrivalHold, float holdDistance, double sincePomander)
    {
        if (arrivalHold)
            reasons.Add($"AI 控制器到點停留（目的地在 {holdDistance:f1} 碼內，防過衝；腳下離所有禁區至少 {ArrivalHold.HoldClearance:f1} 碼，安全否決不觸發）");
        if (sincePomander <= PomanderMoveLockSeconds)
            reasons.Add($"魔陶器使用後遊戲約 1 秒不收移動（最近一次 {sincePomander:f1} 秒前送出）");
    }

    private static string DescribePresetIdle(Autorotation.MiscAI.NormalMovement.IdleReason r) => r switch
    {
        Autorotation.MiscAI.NormalMovement.IdleReason.NotRun => "自動移動模組這一幀沒有跑（不在預設集或擲例外）",
        Autorotation.MiscAI.NormalMovement.IdleReason.OtherModuleMoving => "別的模組已指定移動方向（自動移動讓路）",
        Autorotation.MiscAI.NormalMovement.IdleReason.PendingKnockback => "擊退未結算，刻意不動",
        Autorotation.MiscAI.NormalMovement.IdleReason.PyreticImminent => "Pyretic 將至，刻意不動",
        Autorotation.MiscAI.NormalMovement.IdleReason.NoDestination => "算不出目的地（交還擁有權前的遲滯期間）",
        Autorotation.MiscAI.NormalMovement.IdleReason.Spinning => "旋轉移動中，只交出轉向",
        Autorotation.MiscAI.NormalMovement.IdleReason.Arrived => "已到目的地（0.1 碼內）",
        Autorotation.MiscAI.NormalMovement.IdleReason.ArrivalHold => "到點停留（防過衝）",
        Autorotation.MiscAI.NormalMovement.IdleReason.MisdirectionWrongWay => "迷惑中：強制方向不對，等方向轉過來",
        Autorotation.MiscAI.NormalMovement.IdleReason.CastProtected => "詠唱中、不打斷詠唱",
        Autorotation.MiscAI.NormalMovement.IdleReason.Flying => "飛行或潛水中，自動移動不動",
        _ => $"原因碼 {(int)r}",
    };

    #endregion

    private void UpdateMovement(Actor player, Actor master, Targeting target, bool gazeOrPyreticImminent, Angle misdirectionAngle, ActionQueue? queueForSprint)
    {
        // 🔴 讓路：預設集裡的「自動移動」模組正在負責移動時，這裡完全不做自己的移動決策。
        //    兩邊各自算目的地、逐幀交替接管，使用者看到的就是角色抖動（見 NormalMovement.OwnsMovement）。
        //    ⚠️ 只讓出「移動」這一項：目標選擇、InteractWithTarget、凝視／Pyretic 的中斷詠唱、
        //    衝刺推送全部照舊，所以這裡不是提早 return，而是只把 NaviTargetPos 壓成 null。
        //    讓出後由 NormalMovement 單獨寫 Hints.ForcedMovement ⇒ 移動只有一個擁有者。
        var yieldMovement = Autorotation.MiscAI.NormalMovement.OwnsMovement;
        LogMovementOwnership(yieldMovement);
        MovementLog.Digest.Tick(_ex.Now);
        _castInterruptDigest.Tick(_ex.Now);
        if (_ex.PlayerCastRemaining == null)
            _castInterruptRecorded = false;
        var playerPos = _ex.PlayerPosition;

        if (gazeOrPyreticImminent)
        {
            // gaze or pyretic imminent, drop any movement - we should have moved to safe zone already...
            ctrl.NaviTargetPos = null;
            ctrl.NaviTargetVertical = null;
            ctrl.ForceCancelCast = true;
            LogStillInDanger(yieldMovement, "凝視／Pyretic 迫近：AI 刻意停步", true);
            PublishPath(yieldMovement, true, false, false);
        }
        else if (misdirectionAngle != default && _naviDecision.Destination is WPos destination)
        {
            ctrl.AllowInterruptingCastByMovement = true;
            // 🔴 這一支也要指派 ForceCancelCast：ctrl 這個欄位只在 AI 被停用時才走 AIController.Clear()，AI 跑著的時候**沒有任何逐幀重置點**，
            //    上面那一支（凝視／Pyretic）設下的 true 會殘留。迷惑與凝視可以同時存在（ImminentSpecialMode 與 ForbiddenDirections 是兩個獨立來源），
            //    凝視過去了、迷惑還在時就會落到這一支 ⇒ 不指派的話旗標卡在 true，之後每一幀只要在詠唱就被取消。
            //    進得到這一支就代表凝視／Pyretic 不迫在眉睫（上一支優先），所以這裡的正解一定是 false。
            //    ⚠️ 這不會吃掉模組自己提出的取消請求：AIController 是用 |= 疊到 Hints 上，不是覆寫。
            ctrl.ForceCancelCast = false;
            var dir = destination - playerPos;
            var distSq = dir.LengthSq();
            var threshold = 45f.Degrees();
            var forceddir = _ex.ForcedMovementDirection;
            var allowMovement = forceddir.AlmostEqual(Angle.FromDirection(dir), threshold.Rad);
            if (allowMovement)
                allowMovement = CalculateUnobstructedPathLength(forceddir) >= Math.Min(3f, distSq);
            WPos? naviTarget = !yieldMovement && allowMovement && distSq >= 0.01f ? destination : null;
            ctrl.NaviTargetPos = naviTarget;
            LogStillInDanger(yieldMovement, !yieldMovement && ctrl.NaviTargetPos == null ? "迷惑中：強制移動方向與目的地方向差超過 45 度、前方被擋、或目的地就在腳下" : null, true);
            // 迷惑中不動是在等強制方向轉對，不是「還在等動身」⇒ 不畫預告
            PublishPath(yieldMovement, false, naviTarget != null, false);

            float CalculateUnobstructedPathLength(Angle dir)
            {
                var start = _naviCtx.Map.WorldToGrid(playerPos);
                var startx = start.x;
                var starty = start.y;
                if (!_naviCtx.Map.InBounds(startx, starty))
                    return 0f;

                var end = _naviCtx.Map.WorldToGrid(playerPos + 100f * dir.ToDirection());
                var startG = _naviCtx.Map.PixelMaxG[_naviCtx.Map.GridToIndex(startx, starty)];
                var pixels = _naviCtx.Map.EnumeratePixelsInLine(startx, starty, end.x, end.y);
                var len = pixels.Length;
                for (var i = 0; i < len; ++i)
                {
                    ref readonly var p = ref pixels[i];
                    var px = p.x;
                    var py = p.y;
                    if (!_naviCtx.Map.InBounds(px, py) || _naviCtx.Map.PixelMaxG[_naviCtx.Map.GridToIndex(px, py)] < startG)
                    {
                        var dest = _naviCtx.Map.GridToWorld(px, py, 0.5f, 0.5f);
                        return (dest - playerPos).LengthSq();
                    }
                }
                return float.MaxValue;
            }

            // debug
            //void drawLine(WPos from, WPos to, uint color) => Camera.Instance!.DrawWorldLine(new(from.X, player.PosRot.Y, from.Z), new(to.X, player.PosRot.Y, to.Z), color);
            //var toDest = _naviDecision.Destination.Value - player.Position;
            //drawLine(player.Position, _naviDecision.Destination.Value, Colors.Safe);
            //drawLine(_naviDecision.Destination.Value, _naviDecision.Destination.Value + toDest.Normalized().OrthoL(), Colors.Safe);
            //drawLine(player.Position, ctrl.NaviTargetPos.Value, Colors.Danger);
        }
        else
        {
            var toDest = _naviDecision.Destination != null ? _naviDecision.Destination.Value - playerPos : default;
            var distSq = toDest.LengthSq();

            // avoid relocating the instant a marginally "safer" spot appears when there's no real urgency yet (see MovementUrgencyThreshold);
            // still move immediately if that's actually needed to stay in range of whatever we're following
            var mustMoveNow = _ex.GoalsUrgent || _config.MovementUrgencyThreshold <= 0f || ForceMovementIn <= _config.MovementUrgencyThreshold;
            // 詠唱讓位扣著硬詠唱、人又沒在詠唱：站著等也唸不了 ⇒ 視同急迫門檻已到
            if (!mustMoveNow && _config.MoveWhileCastHeld && _ex.CastYieldHeld && _ex.PlayerCastRemaining == null && ForceMovementIn < float.MaxValue)
                mustMoveNow = true;
            if (!mustMoveNow)
            {
                var followActor = target.Target?.Actor ?? master;
                var maxRange = target.Target != null ? _config.MaxDistanceToTarget : _config.MaxDistanceToSlot;
                mustMoveNow = followActor != player && (_ex.FollowPosition - playerPos).LengthSq() > maxRange * maxRange;
            }

            // 只在「我方負責移動」時才有意義：讓位期間目的地本來就不該由這裡產生 ⇒ 那時是「沒問」不是「沒事」。
            // 收緊判準：只有「回 null」加「場上有目標區」還不夠（玩家真的就站在最高權重格、或安全優先閘門都是正常結果），見 IsNaviStuck。
            LogNoDestination(!yieldMovement, _naviDecision.Destination == null && _naviGoalZoneCount != 0 && IsNaviStuck(in _naviDecision));

            var naviTarget = !yieldMovement && _ex.Now >= _navStartTime && mustMoveNow ? _naviDecision.Destination : null;
            naviTarget = DodgeCommit(naviTarget, yieldMovement);
            ctrl.NaviTargetPos = naviTarget;
            ctrl.NaviTargetVertical = master != player ? _ex.MasterY : null;
            var castLeeway = _naviDecision.HasCastLeeway ? _naviDecision.CastLeewaySeconds : _naviDecision.LeewaySeconds;
            ctrl.AllowInterruptingCastByMovement = _ex.PlayerCastRemaining is float castRemaining && castLeeway <= castRemaining - 0.5d;
            RecordCastInterruptAllowed(ctrl.AllowInterruptingCastByMovement, castLeeway, naviTarget != null);
            ctrl.ForceCancelCast = false;
            LogStillInDanger(yieldMovement, null, mustMoveNow);
            // 沒讓位、有目的地卻沒交出目標的唯一原因＝移動決策延遲或移動急迫度緩衝還沒到 ⇒ 可以畫預告
            PublishPath(yieldMovement, false, naviTarget != null, true);

            //var cameraFacing = _ctrl.CameraFacing;
            //var dot = cameraFacing.Dot(_ctrl.TargetRot.Value);
            //if (dot < -0.707107f)
            //    _ctrl.TargetRot = -_ctrl.TargetRot.Value;
            //else if (dot < 0.707107f)
            //    _ctrl.TargetRot = cameraFacing.OrthoL().Dot(_ctrl.TargetRot.Value) > 0 ? _ctrl.TargetRot.Value.OrthoR() : _ctrl.TargetRot.Value.OrthoL();

            // sprint, if not in combat and far enough away from destination
            if (!_ex.PvPNoAutoMove && (_ex.PlayerInCombat ? _naviDecision.LeewaySeconds <= 0f && distSq > 25f : player != master && distSq > 400f))
            {
                queueForSprint?.Push(ActionDefinitions.IDSprint, player, ActionQueue.Priority.Minimal + 100f);
            }
        }
    }

    // 「AI 准許移動打斷詠唱」的診斷：每次詠唱第一次准許時記一筆（只記錄，不改判定）
    private static readonly MinuteLogDigest _castInterruptDigest = new("[AI][准許移動打斷詠唱][每分鐘彙總]",
        ["准許且這一幀要走", "准許但這一幀沒有要走"], [0, 0], ["兩次准許最短間隔"]);
    private bool _castInterruptRecorded;

    private void RecordCastInterruptAllowed(bool allowed, float castLeeway, bool moving)
    {
        if (!allowed || _castInterruptRecorded || _ex.PlayerCastRemaining is not float remaining)
            return;
        _castInterruptRecorded = true;
        var cushion = _naviDecision.HasCastLeeway ? $"詠唱中的閃避緩衝 {_naviCastCushion:f2} 秒" : $"生效緩衝 {_naviActivationCushion:f2} 秒";
        _castInterruptDigest.Record(moving ? 0 : 1, _ex.Now, $"最近一次：詠唱剩 {remaining:f2} 秒、尋路餘裕 {castLeeway:f2} 秒（{cushion}）");
    }

    /// <summary>閃避承諾（<see cref="AIConfig.DodgeCommitDistance"/>）：從危險區裡往外走的那一段結束、AI 沒有目的地（或目的地就在腳下）時，
    /// 沿原方向再走到離最近危險區邊緣該距離為止。設定為 0、讓位給預設集、詠唱中、這一幀沒有危險區快照＝原樣回傳。</summary>
    /// <remarks>只讀 <see cref="_naviForbidden"/>（這一幀交給背景尋路的快照，與 <see cref="IsAnchorSafe"/> 同理）；狀態只在後半段讀寫。</remarks>
    private WPos? DodgeCommit(WPos? naviTarget, bool yieldMovement)
    {
        var distance = _config.DodgeCommitDistance;
        if (!(distance > 0f) || yieldMovement || !_exLaunched || _ex.PlayerCastRemaining != null)
        {
            _commitUntil = default;
            return naviTarget;
        }
        var pos = _ex.PlayerPosition;
        // 目的地就在腳下（與迷惑那一支同一個門檻）＝已經到了
        if (naviTarget is WPos t && (t - pos).LengthSq() >= 0.01f)
        {
            if (EdgeDistance(pos) < 0f)
            {
                if (_commitUntil == default)
                    _commitEngaged = false;
                _commitDir = (t - pos).Normalized();
                _commitUntil = _ex.Now.AddSeconds(CommitTimeoutSeconds);
            }
            else if (_commitEngaged)
            {
                _commitUntil = default; // 多走之後 AI 又要去別處（例如回站位）：讓它去，不再推回來，免得來回拉扯
            }
            return naviTarget;
        }
        if (_commitUntil == default)
            return naviTarget;
        var edge = EdgeDistance(pos);
        var need = distance - edge;
        // 還在區內＝AI 自己判定站這裡最好（不是走出去了），不接手；已經夠遠＝結束
        if (_ex.Now >= _commitUntil || edge < 0f || need < 0.1f)
        {
            _commitUntil = default;
            return naviTarget;
        }
        var target = pos + _commitDir * need;
        if (!_ex.Bounds.Contains(target - _ex.Center) || EdgeDistance(target) <= edge || EdgeDistance(pos + _commitDir * (need * 0.5f)) < 0f
            || GoalPriority(target) < GoalPriority(pos))
        {
            _commitUntil = default;
            return naviTarget;
        }
        if (!_commitEngaged)
        {
            _commitEngaged = true;
            Service.Logger.Information($"[AI][閃避承諾] 走出危險區後離最近危險區邊緣 {edge:f1} 碼，沿原方向再走 {need:f1} 碼到 {distance:f1} 碼（DodgeCommitDistance）");
        }
        return target;

        float EdgeDistance(WPos p)
        {
            var d = float.MaxValue;
            foreach (var z in _naviForbidden)
                d = Math.Min(d, z.Item1(p));
            return d;
        }

        float GoalPriority(WPos p)
        {
            var s = 0f;
            foreach (var g in _naviGoals)
                s += g(p);
            return s;
        }
    }

    // 純顯示：只讀 _naviDecision、尋路快照與設定、不碰 ImGui／Dalamud 服務（可能在執行緒集區上跑）。內容沒變就沿用同一個實例，不每幀配置。
    // 提早預告只在 AI 自己判定「沒有要閃的危險」（餘裕無限）時補上；AI 自己的線一出現就畫 AI 的線。
    private void PublishPath(bool yielded, bool deliberateStop, bool moving, bool previewAllowed)
    {
        ref readonly var navi = ref _naviDecision;
        var kind = _pathConfig.ShowMovementPath
            ? AIPathDisplay.Classify(navi.Destination != null, yielded, deliberateStop, moving, previewAllowed, navi.LeewaySeconds)
            : AIPathDisplay.Kind.None;
        WPos dest;
        WPos? next;
        var early = false;
        if (kind != AIPathDisplay.Kind.None && navi.Destination is { } aiDest)
        {
            dest = aiDest;
            next = navi.NextWaypoint;
        }
        else if (kind == AIPathDisplay.Kind.None && _pathConfig.ShowMovementPath && previewAllowed && !yielded && !deliberateStop
            && !(navi.LeewaySeconds < float.MaxValue) && TryEarlyPreview(out dest, out next))
        {
            early = true;
        }
        else
        {
            TrackLine(null, float.MaxValue);
            Volatile.Write(ref _pathVis, null);
            return;
        }
        var urgent = !early && AIPathDisplay.IsUrgent(navi.LeewaySeconds, Autorotation.MiscAI.NormalMovement.UrgentLeewaySeconds);
        var preview = early || kind == AIPathDisplay.Kind.Preview;
        TrackLine(early ? AIPathLineDigest.Kind.EarlyPreview : preview ? AIPathLineDigest.Kind.Preview : urgent ? AIPathLineDigest.Kind.MovingUrgent : AIPathLineDigest.Kind.MovingAtOnce, navi.LeewaySeconds);
        var prev = _pathVis;
        if (prev != null && prev.Destination == dest && prev.NextWaypoint == next && prev.Urgent == urgent && prev.Preview == preview)
            return;
        Volatile.Write(ref _pathVis, new(dest, next, urgent, preview, true));
    }

    // 有「畫出來但還不危險」的 AOE 蓋到腳下：用這一幀的尋路快照在背景另算一次（不碰 AI 自己的尋路），拿最近一次的結果
    private bool TryEarlyPreview(out WPos dest, out WPos? next)
    {
        dest = default;
        next = null;
        if (!_exLaunched || _naviPreviewCount == 0 || AIPathPreview.SoonestCovering(_naviPreview, _naviPreviewCount, _naviPosition, _naviNow) == null)
        {
            _earlyPreview.Reset();
            return false;
        }
        _earlyPreview.TryStart(_naviForbidden, _naviPreview, _naviPreviewCount, _naviGoals, in _naviMap, _naviNow, _naviPosition, _naviCasting, _naviSpeed, _naviCushion, _naviActivationCushion);
        return _earlyPreview.TryGetResult(_ex.Now, out dest, out next);
    }

    // 線「從沒有到出現」記一筆（種類、離判定幾秒、當下餘裕與兩個時機設定）；提早預告之後 AI 自己的線出現時記早了幾秒
    private void TrackLine(AIPathLineDigest.Kind? kind, float leeway)
    {
        var now = _ex.Now;
        if (kind is not { } k)
        {
            _lineKind = null;
            AIPathLineDigest.Tick(now);
            return;
        }
        if (_lineKind == null)
        {
            _lineKind = k;
            _lineStart = now;
            _lineSawReal = k != AIPathLineDigest.Kind.EarlyPreview;
            var soonest = k == AIPathLineDigest.Kind.EarlyPreview ? AIPathPreview.SoonestCovering(_naviPreview, _naviPreviewCount, _naviPosition, _naviNow) : SoonestForbiddenCovering();
            AIPathLineDigest.Record(k, now, soonest is DateTime s ? (float)(s - now).TotalSeconds : float.NaN, leeway, _naviActivationCushion, _config.MovementUrgencyThreshold);
            return;
        }
        if (!_lineSawReal && k != AIPathLineDigest.Kind.EarlyPreview)
        {
            _lineSawReal = true;
            AIPathLineDigest.RecordGain(now, (float)(now - _lineStart).TotalSeconds);
        }
        AIPathLineDigest.Tick(now);
    }

    private DateTime? SoonestForbiddenCovering()
    {
        if (!_exLaunched)
            return null;
        DateTime? soonest = null;
        foreach (var z in _naviForbidden)
            if (z.Item2 > _naviNow && (soonest == null || z.Item2 < soonest) && z.Item1(_naviPosition) <= 0f)
                soonest = z.Item2;
        return soonest;
    }

    // 與 AIHints.ForbiddenTargets 是同一批（PotentialTargets 結尾連續、優先度不高於 PriorityUndesirable 的那一段）；每幀都走，直接掃
    private bool TargetIsForbidden(ulong actorId)
    {
        var all = autorot.Hints.PotentialTargets;
        for (var i = all.Count - 1; i >= 0; --i)
        {
            var e = all[i];
            if (e.Priority > AIHints.Enemy.PriorityUndesirable)
                break;
            if (e.Actor.InstanceID == actorId)
                return true;
        }
        return false;
    }
}
