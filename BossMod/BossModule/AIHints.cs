namespace BossMod;

// information relevant for AI decision making process for a specific player
public sealed class AIHints
{
    public class Enemy
    {
        public const int PriorityPointless = -1; // attacking enemy won't improve your parse, but will give gauge and advance combo (e.g. boss locked to 1 HP, useless add in raid, etc)
        public const int PriorityInvincible = -2; // attacking enemy will have no effect at all besides breaking your combo, but hitting it with AOEs is fine
        public const int PriorityUndesirable = -3; // enemy can be attacked if targeted manually by a player, but should be considered forbidden for AOE actions (i.e. mobs that are not in combat, or are in combat with someone else's party)
        public const int PriorityForbidden = -4; // attacking this enemy will probably lead to a wipe; autoattacks and actions that target it will be forcibly prevented (if custom queueing is enabled)

        public Enemy(Actor actor, int priority, bool shouldBeTanked)
        {
            Actor = actor;
            Reset(priority, shouldBeTanked);
        }

        // 契約：Actor 以外的每個欄位都要在這裡設回新建時的值——AIHints.ReuseEnemy 逐幀沿用同一隻怪的實例，漏設＝上一幀的值漏進這一幀。
        internal void Reset(int priority, bool shouldBeTanked)
        {
            Priority = priority;
            AttackStrength = 0.05f;
            DesiredPosition = Actor.Position;
            DesiredRotation = Actor.Rotation;
            TankDistance = 2;
            ShouldBeTanked = shouldBeTanked;
            PreferProvoking = false;
            ForbidDOTs = false;
            ShouldBeInterrupted = false;
            ShouldBeStunned = false;
            ShouldBeDispelled = false;
            StayAtLongRange = false;
            Spikes = false;
            UrgentKill = false;
            SquadronFocus = 0;
            AvoidAOE = false;
        }

        public Actor Actor;
        public int Priority;
        //public float TimeToKill;
        public float AttackStrength; // target's predicted HP percent is decreased by this amount (0.05 by default)
        public WPos DesiredPosition; // tank AI will try to move enemy to this position
        public Angle DesiredRotation; // tank AI will try to rotate enemy to this angle
        public float TankDistance; // enemy will start moving if distance between hitboxes is bigger than this
        public bool ShouldBeTanked; // tank AI will try to tank this enemy
        public bool PreferProvoking; // tank AI will provoke enemy if not targeted
        public bool ForbidDOTs; // if true, dots on target are forbidden
        public bool ShouldBeInterrupted; // if set and enemy is casting interruptible spell, some ranged/tank will try to interrupt
        public bool ShouldBeStunned; // if set, AI will stun if possible
        public bool ShouldBeDispelled; // if set, AI will try to cast a dispel action; only relevant for foray content
        public bool StayAtLongRange; // if set, players with ranged attacks don't bother coming closer than max range (TODO: reconsider)
        public bool Spikes; // if set, autoattacks will be prevented
        // 模組宣告：時限內沒打掉會觸發致死／團滅機制。只有明確宣告的模組會設；
        // AutoFarm 的「不換目標」設定與外部自動化（IPC Hints.UrgentKillTargets）會為它破例切過去。
        public bool UrgentKill;
        // 模組宣告：分隊攻略任務中該號令分隊員去打的目標，數字大者優先、0＝不宣告。只有 SquadronCommander 讀，
        // 刻意與 UrgentKill 分開：這裡不改玩家目標、不讓 AutoDuty／AutoFarm 換目標。
        public int SquadronFocus;
        // 模組宣告：範圍技不可波及這隻（例：寶物庫還沒輪到的曼德拉）。只給外部循環插件讀（IPC Hints.AoeAvoidTargets）；
        // BMR 自己的範圍判斷看 Priority ⇒ 設這個旗標的模組要同時把 Priority 壓到 PriorityUndesirable 以下。
        public bool AvoidAOE;
    }

    public enum SpecialMode
    {
        Normal,
        Pyretic, // pyretic/acceleration bomb type of effects - no movement, no actions, no casting allowed at activation time
        NoMovement, // no movement allowed
        Freezing, // should be moving at activation time
        Misdirection, // temporary misdirection - if current time is greater than activation, use special pathfinding codepath
    }

    public enum PredictedDamageType
    {
        None,
        Tankbuster, // cast is expected to do a decent amount of damage, tank AI should use mitigation
        Raidwide, // cast is expected to hit everyone and deal minor damage; also used for spread components
        Shared, // cast is expected to hit multiple players; modules might have special behavior when intentionally taking this damage solo
    }

    public readonly struct DamagePrediction(BitMask players, DateTime activation, PredictedDamageType type = PredictedDamageType.None, uint sourceAction = 0, bool spread = false)
    {
        public readonly BitMask Players = players;
        public readonly DateTime Activation = activation;
        public readonly PredictedDamageType Type = type;
        // 造成這筆傷害的技能 AID（給 DamageSeverityTable 查危險度）；0＝元件沒填（瞬發、狀態機提示），走副本預設
        public readonly uint SourceAction = sourceAction;
        // 散開：每個被點名的人各吃一發，不是全體傷害；危險度表沒列就當低（見 DamageSeverityTable.Get）
        public readonly bool Spread = spread;
    }

    public static readonly ArenaBounds DefaultBounds = new ArenaBoundsSquare(30f, AllowObstacleMap: true);

    // information needed to build base pathfinding map (onto which forbidden/goal zones are later rasterized), if needed (lazy, since it's somewhat expensive and not always needed)
    public WPos PathfindMapCenter;
    public ArenaBounds PathfindMapBounds = DefaultBounds;
    // PathfindMapBounds 是不是真的場地邊界（正式模組、F.A.T.E. 半徑）；野外預設方形、障礙圖視窗、SimpleBossModule 都是 false
    public bool PathfindMapBoundsIsArena;
    public Bitmap.Region PathfindMapObstacles;
    private static readonly AI.AIConfig _config = Service.Config.Get<AI.AIConfig>();

    // list of potential targets
    public readonly Enemy?[] Enemies = new Enemy?[100];
    public Enemy? FindEnemy(Actor? actor) => Enemies.BoundSafeAt(actor?.CharacterSpawnIndex ?? -1);

    // 每幀重建敵人清單時沿用的實例；格位上換了 Actor 就新建。跨幀拿著舊實例的人（AI 背景後半段、循環模組欄位）只讀 Actor，沿用時 Actor 不變。
    private readonly Enemy?[] _enemyPool = new Enemy?[100];

    /// <summary>主執行緒建敵人清單用：<paramref name="index"/> 上次放的是同一個 <paramref name="actor"/> 就重設沿用，否則新建；結果等同 <c>new Enemy(actor, priority, shouldBeTanked)</c>。</summary>
    public Enemy ReuseEnemy(int index, Actor actor, int priority, bool shouldBeTanked)
    {
        var e = _enemyPool[index];
        if (e != null && ReferenceEquals(e.Actor, actor))
            e.Reset(priority, shouldBeTanked);
        else
            _enemyPool[index] = e = new(actor, priority, shouldBeTanked);
        return e;
    }

    // enemies in priority order
    public readonly List<Enemy> PotentialTargets = [];

    public int HighestPotentialTargetPriority;

    // forced target
    // this should be set only if either explicitly planned by user or by ai, otherwise it will be annoying to user
    public Actor? ForcedTarget;

    // low-level forced movement - if set, character will move in specified direction (ignoring casts, uptime, forbidden zones, etc), or stay in place if set to default
    public Vector3? ForcedMovement;

    // which direction should we point during the Spinning status in Alzadaal's Legacy? (yes, this is a bespoke movement gimmick for one dungeon boss)
    public Angle? SpinDirection;

    // 只認阿爾扎達爾（CFC 844）的旋轉移動（狀態 2973）；別的副本出現同一狀態時要加進來才會自動轉向。
    public static bool IsSpinning(WorldState ws, Actor player) => ws.CurrentCFCID == 844u && player.FindStatus(2973u) != null;

    // indicates to AI mode that it should try to interact with some object
    public Actor? InteractWithTarget;

    // positioning: list of shapes that are either forbidden to stand in now or will be in near future
    // AI will try to move in such a way to avoid standing in any forbidden zone after its activation or outside of some restricted zone after its activation, even at the cost of uptime
    public readonly List<(Func<WPos, float> shapeDistance, DateTime activation, ulong Source)> ForbiddenZones = [];

    /// <summary>模組預告「之後才會落下」的 AOE（例如同心圓的下一段）。</summary>
    /// <remarks>不是禁區：尋路不會因此不准站，只拿來判斷目前要去的位置接不接得上下一波（<see cref="Pathfinding.DodgeLookahead"/>）。
    /// 模組只在 <see cref="LookaheadEnabled"/> 時才需要填。</remarks>
    public readonly List<(Func<WPos, float> shapeDistance, DateTime activation)> FutureForbiddenZones = [];

    public static bool LookaheadEnabled => _config.DodgeLookahead;

    /// <summary>畫出來但還不算危險的 AOE（<see cref="Components.GenericAOEs"/> 的 Risky＝false）。</summary>
    /// <remarks>只給「閃避移動路徑」的白色預告用：尋路、移動決策與其他提示一律不讀它。疊加層關著時不收集。</remarks>
    public readonly List<(Func<WPos, float> shapeDistance, DateTime activation)> PreviewForbiddenZones = [];

    /// <summary>移動中的別人身上的分散圈（<see cref="Components.GenericStackSpread"/> 在 AIConfig.AllySpreadLead 開著時填）：詠唱讓位估圈緣多久碰到自己。</summary>
    public readonly record struct AllySpreadApproach(WPos Center, WDir Velocity, float Radius, DateTime Activation);
    public readonly List<AllySpreadApproach> AllySpreadApproaches = [];

    /// <summary>會推動玩家的擊退／吸引最早生效時間（不在範圍內、擊退抵銷有效、生效時間未知的不算）；MaxValue＝沒有。詠唱讓位讀。</summary>
    public DateTime KnockbackAt = DateTime.MaxValue;

    /// <summary>隊伍成員速度估計（AIHintsBuilder 每幀掛上；設定關閉時為 null；Clear() 不動它）。</summary>
    public AI.ActorVelocityTracker? Velocities;

    public static bool PreviewZonesWanted => _pathConfig.ShowMovementPath;
    private static readonly Autorotation.AutorotationConfig _pathConfig = Service.Config.Get<Autorotation.AutorotationConfig>();

    // positioning: list of goal functions
    // AI will try to move to reach non-forbidden point with highest goal value (sum of values returned by all functions)
    // guideline: rotation modules should return 1 if it would use single-target action from that spot, 2 if it is also a positional, 3 if it would use aoe that would hit minimal viable number of targets, +1 for each extra target
    // other parts of the code can return small (e.g. 0.01) values to slightly (de)prioritize some positions, or large (e.g. 1000) values to effectively soft-override target position (but still utilize pathfinding)
    public readonly List<Func<WPos, float>> GoalZones = [];

    // positioning: next positional hint (TODO: reconsider, maybe it should be a list prioritized by in-gcds, and imminent should be in-gcds instead? or maybe it should be property of an enemy? do we need correct?)
    public (Actor? Target, Positional Pos, bool Imminent, bool Correct) RecommendedPositional;

    /// <summary>
    /// 純顯示用的方位提示。形狀與 <see cref="RecommendedPositional"/> 相同,語意**完全不同**。
    /// </summary>
    /// <remarks>
    /// 🔴 這個欄位存在的唯一理由是**不能重用 <see cref="RecommendedPositional"/>**:
    /// <c>AI.AIBehaviour.SelectPrimaryTarget</c> 會把那個欄位讀去設 <c>Targeting.PreferredPosition</c>,
    /// 也就是「AI 請開始繞到目標的側背」。把顯示用的推測寫進去等於**改變移動行為** ——
    /// 使用者只是想看提示,結果角色自己跑起來。
    /// <para>
    /// 🔴 因此本欄位的消費端只有 <c>UIRotationWindow.DrawPositional</c>(畫世界疊加層)。
    /// <b>AI 與循環的任何路徑都不得讀它</b>;新增讀取點之前請先想清楚那是不是又把顯示接回了行為。
    /// </para>
    /// <para>
    /// 寫入端是 <c>Framework.Plugin.DrawUI</c>,而且只在設定
    /// <c>AutorotationConfig.ShowPositionalsWithoutPreset</c> 開著時才算 —— 旗標關閉時零開銷。
    /// </para>
    /// </remarks>
    public (Actor? Target, Positional Pos, bool Imminent, bool Correct) PositionalHintDisplayOnly;

    // orientation restrictions (e.g. for gaze attacks): a list of forbidden orientation ranges, now or in near future
    // AI will rotate to face allowed orientation at last possible moment, potentially losing uptime
    public readonly List<(Angle center, Angle halfWidth, DateTime activation)> ForbiddenDirections = [];

    // closest special movement/targeting/action mode, if any
    public (SpecialMode mode, DateTime activation) ImminentSpecialMode;

    // for misdirection: if forced movement is set, make real direction be within this angle
    public Angle MisdirectionThreshold;

    // predicted incoming damage (raidwides, tankbusters, etc.)
    // AI will attempt to shield & mitigate
    public readonly List<DamagePrediction> PredictedDamage = [];

    // 本場實測的危險度升級（AIHintsBuilder 每幀掛上；Clear() 不動它）；null＝只看資料表
    public DamageSeverityObserver? SeverityObserver;

    // list of party members with cleansable debuffs that are dangerous enough to sacrifice a GCD to cleanse them, i.e. doom, throttle, some types of vuln debuff, etc
    public BitMask ShouldCleanse;

    // maximal time we can spend casting before we need to move
    // this is used by the action queue to skip casts that we won't be able to finish and execute lower-priority fallback actions instead
    public float MaxCastTime = float.MaxValue;
    // 這一幀誰限制了 MaxCastTime（IPC Hints.MaxCastTimeSource 照值回傳，已出貨的值不可改語意）：只要有危險類寫入就是 Hazard，
    // 只有策略類寫入才是 Strategy ⇒ 呼叫端看到 Strategy 可以確定沒有危險在限制詠唱。
    public enum CastLimitSource { None = 0, Hazard = 1, Strategy = 2 }
    public CastLimitSource MaxCastTimeSource;

    /// <summary>MaxCastTime 只降不升、不低於 0（與各寫入點原本的式子逐值相同），並記下來源；seconds 為 float.MaxValue＝沒有限制、不記來源。</summary>
    public void LimitMaxCastTime(float seconds, CastLimitSource source)
    {
        MaxCastTime = Math.Max(0, Math.Min(MaxCastTime, seconds));
        if (seconds != float.MaxValue && (source == CastLimitSource.Hazard || MaxCastTimeSource == CastLimitSource.None))
            MaxCastTimeSource = source;
    }

    public bool ForceCancelCast;

    // actions that we want to be executed, gathered from various sources (manual input, autorotation, planner, ai, modules, etc.)
    public readonly ActionQueue ActionsToExecute = new();

    // buffs to be canceled asap
    public readonly List<(uint statusId, ulong sourceId)> StatusesToCancel = [];

    // misc stuff to execute
    public bool WantJump;
    public bool WantDismount;

    /// <summary>
    /// 本幀有模組真的放下了「拉開距離」的目標區（風箏）。
    /// </summary>
    /// <remarks>
    /// 🔑 存在的理由是<b>權重場會互相碾壓，而且是靜默的</b>：風箏的目標區權重只有 0.05，
    /// 但只要場上有任何 AOE 預警，AI 就會加一個 <see cref="GoalDodgeDirection"/>，
    /// 其中的「不要往後退」懲罰項約 −1.0 —— 風箏當場失效，沒有任何錯誤訊息。
    /// <para>
    /// 由設定風箏的模組設定、由 AI 讀取，讓 AI 知道「這一幀往後退是刻意的」。
    /// ⚠️ 這是<b>純提示</b>：AI 只用它決定要不要加那個後退懲罰，不會因此改變閃避判定，
    /// 也不會讓任何原本禁止進入的區域變成可進入。
    /// </para>
    /// </remarks>
    public bool WantKiting;

    /// <summary>本幀的目標區是保命走位：AI 立刻走，不等「移動急迫度緩衝」（那個設定只為了躲招前多站一會兒，會讓腳下安全時的目標區整段不動）。</summary>
    public bool GoalsUrgent;

    /// <summary>本幀眩暈保留給這些讀條（技能 ID）；<see langword="null"/>＝沒有保留。</summary>
    /// <remarks>
    /// 契約：非 null 時 <see cref="ApplyControlReservations"/> 清掉「不是正在讀這些技能」的敵人的 <see cref="Enemy.ShouldBeStunned"/>；
    /// 自己挑眩暈目標的消費端（IPC <c>Hints.StunsReserved</c> 的讀者）只可暈眩仍帶旗標的敵人。寫入端是 <c>Components.ControlReservation</c>。
    /// </remarks>
    public uint[]? StunReservedFor;

    /// <summary>同 <see cref="StunReservedFor"/>，對象是打斷（<see cref="Enemy.ShouldBeInterrupted"/>、IPC <c>Hints.InterruptsReserved</c>）。</summary>
    public uint[]? InterruptReservedFor;

    /// <summary>清掉會控制角色或目標的欄位，危險區、技能佇列與其他提示不動。其他插件接手區域時用（<see cref="ExternalZoneYield"/>）。</summary>
    /// <remarks>新增「會替玩家動作」的欄位時要一起加進來。StatusesToCancel 屬於出招，刻意不清。</remarks>
    public void ClearControl()
    {
        ForcedTarget = null;
        ForcedMovement = null;
        SpinDirection = null;
        InteractWithTarget = null;
        ForceCancelCast = false;
        WantJump = false;
        WantDismount = false;
    }

    // clear all stored data
    public void Clear()
    {
        PathfindMapCenter = default;
        PathfindMapBounds = DefaultBounds;
        PathfindMapBoundsIsArena = false;
        PathfindMapObstacles = default;
        Array.Fill(Enemies, null);
        PotentialTargets.Clear();
        ForcedTarget = null;
        ForcedMovement = null;
        SpinDirection = null;
        InteractWithTarget = null;
        ForbiddenZones.Clear();
        FutureForbiddenZones.Clear();
        PreviewForbiddenZones.Clear();
        AllySpreadApproaches.Clear();
        KnockbackAt = DateTime.MaxValue;
        (_zoneFnPrev, _zoneFnCur) = (_zoneFnCur, _zoneFnPrev);
        _zoneFnCur.Clear();
        (_previewFnPrev, _previewFnCur) = (_previewFnCur, _previewFnPrev);
        _previewFnCur.Clear();
        GoalZones.Clear();
        RecommendedPositional = default;
        PositionalHintDisplayOnly = default;
        ForbiddenDirections.Clear();
        ImminentSpecialMode = default;
        MisdirectionThreshold = 15f.Degrees();
        PredictedDamage.Clear();
        ShouldCleanse.Reset();
        MaxCastTime = float.MaxValue;
        MaxCastTimeSource = CastLimitSource.None;
        ForceCancelCast = false;
        ActionsToExecute.Clear();
        StatusesToCancel.Clear();
        WantJump = false;
        WantDismount = false;
        WantKiting = false;
        GoalsUrgent = false;
        StunReservedFor = null;
        InterruptReservedFor = null;
    }

    /// <summary>所有提示來源都寫完後呼叫一次：保留生效時，清掉不屬於保留讀條的眩暈／打斷旗標。</summary>
    public void ApplyControlReservations()
    {
        if (StunReservedFor == null && InterruptReservedFor == null)
            return;
        var count = PotentialTargets.Count;
        for (var i = 0; i < count; ++i)
        {
            var e = PotentialTargets[i];
            var aid = e.Actor.CastInfo?.Action.ID ?? 0;
            if (StunReservedFor != null && e.ShouldBeStunned && (aid == 0 || Array.IndexOf(StunReservedFor, aid) < 0))
                e.ShouldBeStunned = false;
            if (InterruptReservedFor != null && e.ShouldBeInterrupted && (aid == 0 || Array.IndexOf(InterruptReservedFor, aid) < 0))
                e.ShouldBeInterrupted = false;
        }
    }

    public void PrioritizeTargetsByOID(uint oid, int priority = default)
    {
        var count = PotentialTargets.Count;
        for (var i = 0; i < count; ++i)
        {
            var h = PotentialTargets[i];
            if (h.Actor.OID == oid)
            {
                ref var hPriority = ref h.Priority;
                // Math.Max(priority, h.Priority)
                var diff = priority - hPriority;
                var mask = diff >> 31; // mask is -1 if diff < 0, 0 if diff >= 0
                hPriority = priority - (diff & mask);
            }
        }
    }

    public void PrioritizeTargetsByOID(uint[] oids, int priority = default)
    {
        var count = PotentialTargets.Count;
        for (var i = 0; i < count; ++i)
        {
            var h = PotentialTargets[i];
            var len = oids.Length;
            for (var j = 0; j < len; ++j)
            {
                if (oids[j] == h.Actor.OID)
                {
                    ref var hPriority = ref h.Priority;
                    // Math.Max(priority, h.Priority)
                    var diff = priority - hPriority;
                    var mask = diff >> 31; // mask is -1 if diff < 0, 0 if diff >= 0
                    hPriority = priority - (diff & mask);
                    break;
                }
            }
        }
    }

    public void PrioritizeAll()
    {
        var count = PotentialTargets.Count;
        for (var i = 0; i < count; ++i)
        {
            var h = PotentialTargets[i];
            // Math.Max(h.priority, 0)
            var mask = h.Priority >> 31; // 0 if positive, -1 if negative
            h.Priority &= ~mask; // clears to 0 if negative
        }
    }

    public void SetPriority(Actor? actor, int priority)
    {
        var enemy = FindEnemy(actor);
        enemy?.Priority = priority;
    }

    public void InteractWithOID(WorldState ws, uint oid) => InteractWithTarget = ws.Actors.FirstOrDefault(a => a.OID == oid && a.IsTargetable);
    public void InteractWithOID<OID>(WorldState ws, OID oid) where OID : Enum => InteractWithOID(ws, (uint)(object)oid);

    public void AddForbiddenZone(Func<WPos, float> shapeDistance, DateTime activation = default, ulong source = default) => ForbiddenZones.Add((shapeDistance, activation, source));
    public void AddForbiddenZone(AOEShape shape, WPos origin, Angle rot = default, DateTime activation = default, ulong source = default) => ForbiddenZones.Add((ShapeDistanceReused(shape, origin, rot), activation, source));

    public void AddFutureForbiddenZone(Func<WPos, float> shapeDistance, DateTime activation) => FutureForbiddenZones.Add((shapeDistance, activation));
    public void AddFutureForbiddenZone(AOEShape shape, WPos origin, Angle rot, DateTime activation) => FutureForbiddenZones.Add((ShapeDistanceReused(shape, origin, rot), activation));

    // 另用一組沿用表：不佔危險區那組的容量，危險區拿到的委派與沒有這一項時完全相同
    public void AddPreviewForbiddenZone(AOEShape shape, WPos origin, Angle rot, DateTime activation)
        => PreviewForbiddenZones.Add((ShapeDistanceReused(shape, origin, rot, _previewFnCur, _previewFnPrev), activation));

    // 上一幀（含本幀稍早）用同一個形狀實例、逐位元相同的位置與角度建過的距離委派直接沿用：輸入相同的純函式，求值結果相同。
    // 只收下面這幾種密封形狀——Distance 只讀 init 參數、閉包不帶可變狀態；AOEShapeCustom（自帶快取與清單）與模組自訂形狀照舊每次新建。
    private List<(AOEShape Shape, WPos Origin, Angle Rot, Func<WPos, float> Fn)> _zoneFnPrev = [], _zoneFnCur = [];
    private List<(AOEShape Shape, WPos Origin, Angle Rot, Func<WPos, float> Fn)> _previewFnPrev = [], _previewFnCur = [];
    private const int ZoneFnMemoCap = 256;

    private Func<WPos, float> ShapeDistanceReused(AOEShape shape, WPos origin, Angle rot) => ShapeDistanceReused(shape, origin, rot, _zoneFnCur, _zoneFnPrev);

    private static Func<WPos, float> ShapeDistanceReused(AOEShape shape, WPos origin, Angle rot, List<(AOEShape Shape, WPos Origin, Angle Rot, Func<WPos, float> Fn)> cur,
        List<(AOEShape Shape, WPos Origin, Angle Rot, Func<WPos, float> Fn)> prev)
    {
        if (shape is not (AOEShapeCircle or AOEShapeCone or AOEShapeDonut or AOEShapeDonutSector or AOEShapeRect or AOEShapeCross or AOEShapeTriCone or AOEShapeCapsule))
            return shape.Distance(origin, rot);
        if (FindZoneFn(cur, shape, origin, rot) is { } fn)
            return fn;
        fn = FindZoneFn(prev, shape, origin, rot) ?? shape.Distance(origin, rot);
        if (cur.Count < ZoneFnMemoCap)
            cur.Add((shape, origin, rot, fn));
        return fn;
    }

    private static Func<WPos, float>? FindZoneFn(List<(AOEShape Shape, WPos Origin, Angle Rot, Func<WPos, float> Fn)> memo, AOEShape shape, WPos origin, Angle rot)
    {
        var x = BitConverter.SingleToInt32Bits(origin.X);
        var z = BitConverter.SingleToInt32Bits(origin.Z);
        var r = BitConverter.SingleToInt32Bits(rot.Rad);
        var count = memo.Count;
        for (var i = 0; i < count; ++i)
        {
            var m = memo[i];
            if (ReferenceEquals(m.Shape, shape) && BitConverter.SingleToInt32Bits(m.Origin.X) == x && BitConverter.SingleToInt32Bits(m.Origin.Z) == z && BitConverter.SingleToInt32Bits(m.Rot.Rad) == r)
                return m.Fn;
        }
        return null;
    }

    // 背景執行緒（AIBehaviour 的背景尋路）只能拿這份快照，主執行緒下一幀會 Clear() 原清單
    public (Func<WPos, float> shapeDistance, DateTime activation)[] SnapshotFutureZones() => FutureForbiddenZones.Count == 0 ? [] : [.. FutureForbiddenZones];

    public void AddPredictedDamage(BitMask players, DateTime activation, PredictedDamageType type = PredictedDamageType.Raidwide, uint sourceAction = 0, bool spread = false) => PredictedDamage.Add(new(players, activation, type, sourceAction, spread));

    /// <summary>同一波預告的合併窗：活化時刻差這麼多秒以內視為同一發（例：散開與全體傷害同時結算）。</summary>
    public const float RaidwideCoalesceSeconds = 0.5f;

    /// <summary>資料表的危險度（<see cref="DamageSeverityTable.Get(ushort, in DamagePrediction)"/>），再依本場實測只升不降（<see cref="SeverityObserver"/>）。</summary>
    public DamageSeverity SeverityOf(ushort cfc, in DamagePrediction d)
    {
        var sev = DamageSeverityTable.Get(cfc, in d);
        return SeverityObserver?.Adjust(cfc, d.SourceAction, sev) ?? sev;
    }

    /// <summary>同上，給沒有預告實體的來源（狀態機提示）：AID 0 走副本預設。</summary>
    public DamageSeverity SeverityOf(ushort cfc, uint aid, PredictedDamageType type)
    {
        var sev = DamageSeverityTable.Get(cfc, aid, type);
        return SeverityObserver?.Adjust(cfc, aid, sev) ?? sev;
    }

    /// <summary>
    /// 第一筆 <see cref="PredictedDamageType.Raidwide"/>（與 IPC <c>Hints.NextRaidwideDamageIn</c> 同一筆）的危險度；
    /// 合併窗內另有更危險的同類預告就改取那筆。<paramref name="index"/>＝取用那筆的索引；沒有預告回 -1 與 <see cref="DamageSeverity.Unknown"/>。
    /// </summary>
    /// <remarks>合併是為了不讓同時結算的低危散開蓋掉真正的全體傷害。</remarks>
    public DamageSeverity NextRaidwideSeverity(ushort cfc, out int index)
    {
        index = -1;
        var res = DamageSeverity.Unknown;
        var anchor = default(DateTime);
        var span = CollectionsMarshal.AsSpan(PredictedDamage);
        for (var i = 0; i < span.Length; ++i)
        {
            ref readonly var d = ref span[i];
            if (d.Type != PredictedDamageType.Raidwide)
                continue;
            if (index < 0)
            {
                anchor = d.Activation;
                index = i;
                res = SeverityOf(cfc, in d);
                continue;
            }
            if (Math.Abs((d.Activation - anchor).TotalSeconds) >= RaidwideCoalesceSeconds)
                continue;
            var sev = SeverityOf(cfc, in d);
            if (DamageSeverityTable.Rank(sev) > DamageSeverityTable.Rank(res))
            {
                index = i;
                res = sev;
            }
        }
        return res;
    }

    /// <summary>
    /// 下一筆值得考慮減傷的 <see cref="PredictedDamageType.Raidwide"/>（IPC <c>Hints.NextMitigableRaidwide*</c>）：活化時刻未過、危險度不是低的預告中最早的那波，
    /// 波內（<see cref="RaidwideCoalesceSeconds"/>）取最危險的一筆；全部都是低時改取最早那波的低危預告。回傳索引，沒有回 -1 與 <see cref="DamageSeverity.Unknown"/>。
    /// </summary>
    /// <remarks>
    /// 與 <see cref="NextRaidwideSeverity"/> 不同：低危預告不擋住後面的，時間、危險度、來源都取同一筆。
    /// <paramref name="now"/> 用世界時鐘，與模組寫入的活化時刻同一基準。
    /// </remarks>
    public int NextMitigableRaidwide(ushort cfc, DateTime now, out DamageSeverity severity)
    {
        var span = CollectionsMarshal.AsSpan(PredictedDamage);
        DateTime firstLow = DateTime.MaxValue, firstOther = DateTime.MaxValue;
        for (var i = 0; i < span.Length; ++i)
        {
            ref readonly var d = ref span[i];
            if (d.Type != PredictedDamageType.Raidwide || d.Activation < now)
                continue;
            ref var first = ref SeverityOf(cfc, in d) == DamageSeverity.Low ? ref firstLow : ref firstOther;
            if (d.Activation < first)
                first = d.Activation;
        }

        var lowOnly = firstOther == DateTime.MaxValue;
        var start = lowOnly ? firstLow : firstOther;
        var index = -1;
        severity = DamageSeverity.Unknown;
        if (start == DateTime.MaxValue)
            return index;
        var end = start.AddSeconds(RaidwideCoalesceSeconds);
        for (var i = 0; i < span.Length; ++i)
        {
            ref readonly var d = ref span[i];
            if (d.Type != PredictedDamageType.Raidwide || d.Activation < start || d.Activation >= end)
                continue;
            var sev = SeverityOf(cfc, in d);
            if (!lowOnly && sev == DamageSeverity.Low)
                continue;
            if (index < 0 || IsBetter(sev, in d, severity, in span[index]))
            {
                index = i;
                severity = sev;
            }
        }
        return index;

        // 較危險的優先；同樣危險時有來源的優先（WC 要靠來源判屬性），再來是較早的
        static bool IsBetter(DamageSeverity sev, in DamagePrediction d, DamageSeverity curSev, in DamagePrediction cur)
        {
            int rank = DamageSeverityTable.Rank(sev), curRank = DamageSeverityTable.Rank(curSev);
            if (rank != curRank)
                return rank > curRank;
            if ((d.SourceAction != 0) != (cur.SourceAction != 0))
                return d.SourceAction != 0;
            return d.Activation < cur.Activation;
        }
    }

    /// <summary>沿狀態機往後找高危全體傷害的上限秒數（比最長的團減冷卻還長）。</summary>
    public const float HighRaidwideLookaheadSeconds = 300f;

    /// <summary>狀態機提示與某筆全體傷害預告差這麼多秒以內＝同一發，以預告為準（有來源技能、時間準）。</summary>
    public const float TimelineMatchSeconds = 2f;

    /// <summary>
    /// 下一次高危全體傷害的時刻（IPC <c>Hints.NextHighRaidwideIn</c>）：本幀預告與狀態機往後的 <see cref="StateMachine.StateHint.Raidwide"/> 提示取最早；沒有回 <see cref="DateTime.MaxValue"/>。
    /// 危險度一律經 <see cref="SeverityOf(ushort, in DamagePrediction)"/>（含本場實測升級）。
    /// </summary>
    /// <remarks>
    /// 狀態機只走單一後繼（遇到分支就停，同 <see cref="StateMachine.NextTransitionWithFlag"/>）；提示狀態的技能取自己的 <see cref="StateMachine.State.CastAIDs"/>，
    /// 沒有就取同一組（ID 高 16 位相同）前面最近的讀條，再沒有走副本預設；多個候選取最危險。已逾時的目前狀態當成現在結束，後面順延。
    /// </remarks>
    public DateTime NextHighRaidwide(ushort cfc, DateTime now, StateMachine? sm)
    {
        var best = DateTime.MaxValue;
        var span = CollectionsMarshal.AsSpan(PredictedDamage);
        for (var i = 0; i < span.Length; ++i)
        {
            ref readonly var d = ref span[i];
            if (d.Type == PredictedDamageType.Raidwide && d.Activation >= now && d.Activation < best && SeverityOf(cfc, in d) == DamageSeverity.High)
                best = d.Activation;
        }

        var state = sm?.ActiveState;
        if (state == null)
            return best;
        var time = sm!.LastTransition;
        var limit = now.AddSeconds(HighRaidwideLookaheadSeconds);
        var groupAIDs = (uint[]?)null;
        var group = 0u;
        var overdueChecked = false;
        while (state != null && time < best && time < limit)
        {
            time = time.AddSeconds(state.Duration);
            if (!overdueChecked)
            {
                overdueChecked = true;
                if (time < now)
                    time = now;
            }
            var g = state.ID & 0xFFFF0000u;
            if (state.CastAIDs != null)
            {
                groupAIDs = state.CastAIDs;
                group = g;
            }
            if (state.EndHint.HasFlag(StateMachine.StateHint.Raidwide) && time < best && !NearRaidwidePrediction(span, time)
                && StateSeverity(cfc, state.CastAIDs ?? (group == g ? groupAIDs : null)) == DamageSeverity.High)
            {
                best = time;
                break;
            }
            state = state.NextStates?.Length == 1 ? state.NextStates[0] : null;
        }
        return best;

        static bool NearRaidwidePrediction(ReadOnlySpan<DamagePrediction> span, DateTime t)
        {
            for (var i = 0; i < span.Length; ++i)
            {
                if (span[i].Type == PredictedDamageType.Raidwide && Math.Abs((span[i].Activation - t).TotalSeconds) <= TimelineMatchSeconds)
                    return true;
            }
            return false;
        }
    }

    private DamageSeverity StateSeverity(ushort cfc, uint[]? aids)
    {
        if (aids == null || aids.Length == 0)
            return SeverityOf(cfc, 0, PredictedDamageType.Raidwide);
        var res = DamageSeverity.Unknown;
        foreach (var aid in aids)
        {
            var sev = SeverityOf(cfc, aid, PredictedDamageType.Raidwide);
            if (DamageSeverityTable.Rank(sev) > DamageSeverityTable.Rank(res))
                res = sev;
        }
        return res;
    }

    /// <summary>本幀最早一筆打到 <paramref name="slot"/> 的死刑（<see cref="PredictedDamageType.Tankbuster"/>）還有幾秒；沒有回 <see cref="float.MaxValue"/>。</summary>
    /// <remarks>活化時刻已過（剩餘 &lt; 0）的不算：那時再開減傷已經來不及。<paramref name="now"/> 要用世界時鐘，與模組寫入的活化時刻同一基準。</remarks>
    public float NextTankbusterOnSlotIn(int slot, DateTime now)
    {
        var res = float.MaxValue;
        foreach (ref readonly var d in CollectionsMarshal.AsSpan(PredictedDamage))
        {
            if (d.Type != PredictedDamageType.Tankbuster || !d.Players[slot])
                continue;
            var dt = (float)(d.Activation - now).TotalSeconds;
            if (dt >= 0f && dt < res)
                res = dt;
        }
        return res;
    }

    public void AddSpecialMode(SpecialMode mode, DateTime activation)
    {
        if (ImminentSpecialMode == default || ImminentSpecialMode.activation > activation)
            ImminentSpecialMode = (mode, activation);
    }

    /// <summary>熱病類（到期那刻不能在移動）從到期前 <paramref name="freezeLeadSeconds"/> 秒起就停手；
    /// 在 [停手, 到期＋解凍後窗] 判定的禁區把生效時間夾到停手時刻，所有讀禁區的地方（尋路、詠唱讓位、位移閃避）照常再扣緩衝。</summary>
    /// <remarks>沒有熱病、或已經在停手中時不動任何欄位。解凍後窗＝AI 生效緩衝＋1 秒：更早判定的解凍後來不及走出去。</remarks>
    public void ClampZonesToPyreticFreeze(DateTime now, float freezeLeadSeconds)
    {
        if (ImminentSpecialMode.mode != SpecialMode.Pyretic)
            return;
        var freeze = ImminentSpecialMode.activation.AddSeconds(-freezeLeadSeconds);
        if (now >= freeze)
            return;
        var last = ImminentSpecialMode.activation.AddSeconds(_config.ActivationTimeCushion + 1d);
        var zones = CollectionsMarshal.AsSpan(ForbiddenZones);
        for (var i = 0; i < zones.Length; ++i)
        {
            ref var z = ref zones[i];
            if (z.activation >= freeze && z.activation <= last)
                z.activation = freeze;
        }
    }

    // normalize all entries after gathering data: sort by priority / activation timestamp
    // TODO: note that the name is misleading - it actually happens mid frame, before all actions are gathered (eg before autorotation runs), but further steps (eg ai) might consume previously gathered data
    public void Normalize()
    {
        PotentialTargets.Sort((b, a) => a.Priority.CompareTo(b.Priority));
        HighestPotentialTargetPriority = Math.Max(0, PotentialTargets.FirstOrDefault()?.Priority ?? 0);
        ForbiddenZones.Sort((a, b) => a.activation.CompareTo(b.activation));
        ForbiddenDirections.Sort((a, b) => a.activation.CompareTo(b.activation));
        PredictedDamage.Sort((a, b) => a.Activation.CompareTo(b.Activation));
    }

    /// <summary><see cref="InitPathfindMap(Pathfinding.Map)"/> 讀的全部輸入；在主執行緒取好，背景執行緒拿它建地圖就不碰還活著的 hints。</summary>
    public readonly record struct PathfindMapInputs(ArenaBounds Bounds, WPos Center, Bitmap.Region Obstacles, bool UseObstacles);

    public PathfindMapInputs CapturePathfindMap() => new(PathfindMapBounds, PathfindMapCenter, PathfindMapObstacles, PathfindMapObstacles.Bitmap != null && !_config.DisableObstacleMaps);

    public void InitPathfindMap(Pathfinding.Map map) => InitPathfindMap(map, CapturePathfindMap());

    public static void InitPathfindMap(Pathfinding.Map map, in PathfindMapInputs inputs)
    {
        inputs.Bounds.PathfindMap(map, inputs.Center);
        var obstacles = inputs.Obstacles;
        if (inputs.UseObstacles)
        {
            var offX = -obstacles.Rect.Left;
            var offY = -obstacles.Rect.Top;
            var r = obstacles.Rect.Clamped(obstacles.Bitmap.FullRect);
            var height = map.Height;
            var width = map.Width;
            var rTop = r.Top;
            var rBottom = r.Bottom;
            var rLeft = r.Left;
            var rRight = r.Right;

            for (var y = rTop; y < rBottom; ++y)
            {
                var my = y + offY;
                if (my < 0 || my >= height)
                {
                    continue;
                }
                for (var x = rLeft; x < rRight; ++x)
                {
                    if (!obstacles.Bitmap[x, y])
                    {
                        continue;
                    }

                    var mx = x + offX;
                    if (mx < 0 || mx >= width)
                    {
                        continue;
                    }
                    map.PixelMaxG[map.GridToIndex(mx, my)] = -900f;
                }
            }
        }
    }

    // query utilities
    public List<Enemy> PotentialTargetsEnumerable => PotentialTargets;
    public List<Enemy> PriorityTargets
    {
        get
        {
            var count = PotentialTargets.Count;
            var targets = new List<Enemy>();
            for (var i = 0; i < count; ++i)
            {
                var e = PotentialTargets[i];
                if (e.Priority != HighestPotentialTargetPriority)
                    break;
                targets.Add(e);
            }
            return targets;
        }
    }

    /// <summary>
    /// 標了 <see cref="Enemy.UrgentKill"/> 的敵人，照 <see cref="Enemy.Priority"/> 由高到低、同優先度照 <see cref="PotentialTargets"/> 原順序。
    /// IPC <c>Hints.UrgentKillTargets</c>／<c>Hints.UrgentKillPriorities</c> 共用：同一份 hints 兩邊逐項對應。沒有時回空陣列、不配置。
    /// </summary>
    /// <remarks>不信 <see cref="Normalize"/> 的排序：之後的循環模組（AutoFarm 等）還會改 Priority。</remarks>
    public Enemy[] UrgentKillByPriority()
    {
        var count = PotentialTargets.Count;
        var n = 0;
        for (var i = 0; i < count; ++i)
            if (PotentialTargets[i].UrgentKill)
                ++n;
        if (n == 0)
            return [];
        var res = new Enemy[n];
        var j = 0;
        for (var i = 0; i < count && j < n; ++i)
        {
            var e = PotentialTargets[i];
            if (!e.UrgentKill)
                continue;
            // 穩定插入排序：n 很小，同優先度保持原順序
            var k = j++;
            while (k > 0 && res[k - 1].Priority < e.Priority)
            {
                res[k] = res[k - 1];
                --k;
            }
            res[k] = e;
        }
        return j == n ? res : res[..j];
    }

    // PriorityTargets 的長度：它是 PotentialTargets 開頭連續的一段，直接掃不另建清單
    private int PriorityTargetCount()
    {
        var n = 0;
        while (n < PotentialTargets.Count && PotentialTargets[n].Priority == HighestPotentialTargetPriority)
            ++n;
        return n;
    }

    public List<Enemy> ForbiddenTargets
    {
        get
        {
            var count = PotentialTargets.Count;
            var targets = new List<Enemy>();
            for (var i = count - 1; i >= 0; --i)
            {
                var e = PotentialTargets[i];
                if (e.Priority > Enemy.PriorityUndesirable)
                    break;
                targets.Add(e);
            }
            return targets;
        }
    }

    // TODO: verify how source/target hitboxes are accounted for by various aoe shapes
    // 與 ForbiddenTargets.Any(pred) ? 0 : PriorityTargets.Count(pred) 同集合、同順序呼叫 pred（禁打段由尾往前、遇真即停），只是不建兩份清單
    public int NumPriorityTargetsInAOE(Func<Enemy, bool> pred)
    {
        for (var i = PotentialTargets.Count - 1; i >= 0; --i)
        {
            var e = PotentialTargets[i];
            if (e.Priority > Enemy.PriorityUndesirable)
                break;
            if (pred(e))
                return 0;
        }
        var count = 0;
        for (var i = 0; i < PotentialTargets.Count; ++i)
        {
            var e = PotentialTargets[i];
            if (e.Priority != HighestPotentialTargetPriority)
                break;
            if (pred(e))
                ++count;
        }
        return count;
    }
    public int NumPriorityTargetsInAOECircle(WPos origin, float radius) => NumPriorityTargetsInAOE(a => TargetInAOECircle(a.Actor, origin, radius));
    public int NumPriorityTargetsInAOECone(WPos origin, float radius, WDir direction, Angle halfAngle) => NumPriorityTargetsInAOE(a => TargetInAOECone(a.Actor, origin, radius, direction, halfAngle));
    public int NumPriorityTargetsInAOERect(WPos origin, WDir direction, float lenFront, float halfWidth, float lenBack = 0) => NumPriorityTargetsInAOE(a => TargetInAOERect(a.Actor, origin, direction, lenFront, halfWidth, lenBack));
    public bool TargetInAOECircle(Actor target, WPos origin, float radius) => target.Position.InCircle(origin, radius + target.HitboxRadius);
    public bool TargetInAOECone(Actor target, WPos origin, float radius, WDir direction, Angle halfAngle) => Intersect.CircleCone(target.Position, target.HitboxRadius, origin, radius, direction, halfAngle);
    public bool TargetInAOERect(Actor target, WPos origin, WDir direction, float lenFront, float halfWidth, float lenBack = default)
    {
        var rectCenterOffset = (lenFront - lenBack) * 0.5f;
        var rectCenter = origin + direction * rectCenterOffset;
        return Intersect.CircleRect(target.Position, target.HitboxRadius, rectCenter, direction, halfWidth, (lenFront + lenBack) * 0.5f);
    }

    // goal zones
    // simple goal zone that returns 1 if target is in range, useful for single-target actions
    public Func<WPos, float> GoalSingleTarget(WPos target, float radius, float weight = 1f)
    {
        var effRsq = radius * radius;
        var g = _lastSingleTargetGoal;
        if (g != null && g.Matches(target, effRsq, weight))
            return g.Fn;
        g = new(target, effRsq, weight);
        _lastSingleTargetGoal = g;
        return g.Fn;
    }

    // 目標區委派同參數（逐位元相同）沿用上一次的，只記一筆：AI 跟隨目標站著不動時每次執行都會用同一組參數重建。
    // 委派只讀建構時的唯讀欄位＝純函式，可與背景尋路共用；持有者整顆換掉、不就地改，併發呼叫最多少一次沿用。
    private SingleTargetGoal? _lastSingleTargetGoal;
    private DonutGoal? _lastDonutGoal;

    private sealed class SingleTargetGoal
    {
        private readonly WPos _target;
        private readonly float _effRsq, _weight;
        public readonly Func<WPos, float> Fn;

        public SingleTargetGoal(WPos target, float effRsq, float weight)
        {
            _target = target;
            _effRsq = effRsq;
            _weight = weight;
            Fn = Eval;
        }

        public bool Matches(WPos target, float effRsq, float weight) => SameBits(_target.X, target.X) && SameBits(_target.Z, target.Z) && SameBits(_effRsq, effRsq) && SameBits(_weight, weight);
        private float Eval(WPos p) => (p - _target).LengthSq() <= _effRsq ? _weight : default;
    }

    private sealed class DonutGoal
    {
        private readonly WPos _center;
        private readonly float _innerSQ, _outerSQ, _weight;
        public readonly Func<WPos, float> Fn;

        public DonutGoal(WPos center, float innerSQ, float outerSQ, float weight)
        {
            _center = center;
            _innerSQ = innerSQ;
            _outerSQ = outerSQ;
            _weight = weight;
            Fn = Eval;
        }

        public bool Matches(WPos center, float innerSQ, float outerSQ, float weight) => SameBits(_center.X, center.X) && SameBits(_center.Z, center.Z) && SameBits(_innerSQ, innerSQ) && SameBits(_outerSQ, outerSQ) && SameBits(_weight, weight);

        private float Eval(WPos p)
        {
            var distSq = (p - _center).LengthSq();
            if (distSq <= _innerSQ || distSq >= _outerSQ)
                return default;
            return _weight;
        }
    }

    private static bool SameBits(float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);
    public Func<WPos, float> GoalSingleTarget(Actor target, float range, float weight = 1f) => GoalSingleTarget(target.Position, range + target.HitboxRadius, weight);

    // simple goal zone that returns 1 if target is in range (usually melee), 2 if it's also in correct positional
    // 📌 cushion：把方位區的判定從「剛好跨過對角線」往區域中心收緊，讓呼叫端可以要求距離方位邊界 cushion 碼以上才算數
    //    （避免緊貼邊界站位、目標微轉一下就掉出方位）。sqrt2 是把「到方位分界線的垂直距離」換算成 front/side 這兩個投影量的差值所需的係數（分界線是 45度斜線）。
    // ⚠️ 預設 cushion = 0f ≡ 不收緊（三個比較式退回原式）。唯一的呼叫端是 GoToPositional 的 EdgeBuffer 設定軌，
    //    它的預設選項 None 也是 0f ⇒ 沒動過設定的使用者拿到的仍然是不收緊。
    public Func<WPos, float> GoalSingleTarget(WPos target, Angle rotation, Positional positional, float radius, float cushion = 0f)
    {
        if (positional == Positional.Any)
            return GoalSingleTarget(target, radius); // more efficient implementation
        const float sqrt2 = 1.41421356f;
        return GoalPositional(target, rotation.ToDirection(), positional, radius * radius, cushion * sqrt2);
    }

    // lambda 獨立成方法：寫在上面那個方法裡，編譯器會在方法入口就配閉包＝Positional.Any 那條路也白配一個
    private static Func<WPos, float> GoalPositional(WPos target, WDir targetDir, Positional positional, float effRsq, float cushionThreshold)
    {
        return p =>
        {
            var offset = p - target;
            var lsq = offset.LengthSq();
            if (lsq > effRsq)
                return 0; // out of range
            // note: this assumes that extra dot is cheaper than sqrt?..
            var front = targetDir.Dot(offset);
            var side = Math.Abs(targetDir.Dot(offset.OrthoL()));
            var inPositional = positional switch
            {
                Positional.Flank => side - Math.Abs(front) > cushionThreshold,
                Positional.Rear => -front - side > cushionThreshold,
                Positional.Front => front - side > cushionThreshold, // TODO: reconsider this, it's not a real positional?..
                _ => false
            };
            return inPositional ? 2f : 1f;
        };
    }
    public Func<WPos, float> GoalSingleTarget(Actor target, Positional positional, float range = 2.6f, float cushion = 0f) => GoalSingleTarget(target.Position, target.Rotation, positional, range + target.HitboxRadius, cushion);

    // simple goal zone that returns number of targets in aoes; note that performance is a concern for these functions, and perfection isn't required, so eg they ignore forbidden targets, etc
    public Func<WPos, float> GoalAOECircle(float radius)
    {
        var count = PriorityTargetCount();
        var targets = new (WPos pos, float radius)[count];
        for (var i = 0; i < count; ++i)
        {
            var e = PotentialTargets[i];
            targets[i] = (e.Actor.Position, e.Actor.HitboxRadius);
        }
        return p =>
        {
            var countInCircle = 0;
            for (var i = 0; i < count; ++i)
            {
                var t = targets[i];
                if (t.pos.InCircle(p, radius + t.radius))
                    ++countInCircle;
            }

            return countInCircle;
        };
    }

    public Func<WPos, float> GoalAOECone(Actor primaryTarget, float radius, Angle halfAngle)
    {
        var count = PriorityTargetCount();
        var targets = new (WPos pos, float radius)[count];
        for (var i = 0; i < count; ++i)
        {
            var e = PotentialTargets[i];
            targets[i] = (e.Actor.Position, e.Actor.HitboxRadius);
        }
        var aimPoint = primaryTarget.Position;
        var effRange = radius + primaryTarget.HitboxRadius;
        var effRsq = effRange * effRange;
        return p =>
        {
            var toTarget = aimPoint - p;
            var lenSq = toTarget.LengthSq();
            if (lenSq > effRsq)
                return 0;
            var dir = toTarget / MathF.Sqrt(lenSq);
            var countInCone = 0;
            for (var i = 0; i < count; ++i)
            {
                var t = targets[i];
                if (t.pos.InCircleCone(p, radius + t.radius, dir, halfAngle))
                    ++countInCone;
            }

            return countInCone;
        };
    }

    public Func<WPos, float> GoalAOERect(Actor primaryTarget, float lenFront, float halfWidth, float lenBack = default)
    {
        var count = PriorityTargetCount();
        var targets = new (WPos pos, float radius)[count];
        for (var i = 0; i < count; ++i)
        {
            var e = PotentialTargets[i];
            targets[i] = (e.Actor.Position, e.Actor.HitboxRadius);
        }
        var aimPoint = primaryTarget.Position;
        var effRange = lenFront + primaryTarget.HitboxRadius;
        var effRsq = effRange * effRange;

        return p =>
        {
            var toTarget = aimPoint - p;
            var lenSq = toTarget.LengthSq();
            if (lenSq > effRsq)
                return 0;

            var dir = toTarget / MathF.Sqrt(lenSq);

            var countInRect = 0;
            for (var i = 0; i < count; ++i)
            {
                if (targets[i].pos.InRect(p, dir, lenFront, lenBack, halfWidth))
                    ++countInRect;
            }

            return countInRect;
        };
    }

    // combined goal zone: returns 'aoe' priority if targets hit are at or above minimum, otherwise returns 'single-target' priority
    public Func<WPos, float> GoalCombined(Func<WPos, float> singleTarget, Func<WPos, float> aoe, int minAOETargets)
    {
        if (minAOETargets >= 50)
            return singleTarget; // assume aoe is never efficient, so don't bother
        return p =>
        {
            var aoeTargets = aoe(p) - minAOETargets;
            return aoeTargets >= 0 ? 3f + aoeTargets : singleTarget(p);
        };
    }

    // goal zone that returns a value between 0 and weight depending on distance to point; useful for downtime movement targets
    public Func<WPos, float> GoalProximity(WPos destination, float maxDistance, float maxWeight)
    {
        var maxDistSq = maxDistance * maxDistance;
        var invDistSq = 1f / maxDistSq;

        return p =>
        {
            var delta = p - destination;
            var distSq = delta.LengthSq();

            var weight = 1f - Math.Clamp(invDistSq * distSq, 0f, 1f);
            return maxWeight * weight;
        };
    }
    public Func<WPos, float> GoalProximity(Actor target, float range, float weight = 1f) => GoalProximity(target.Position, range + target.HitboxRadius, weight);

    // goal zone used as a tie-breaker while dodging: prefers positions behind the target's facing direction over its front/flanks,
    // and penalizes positions that retreat further away from the target than the player's current distance (discourages simply backing away)
    /// <param name="penalizeRetreat">
    /// 是否懲罰「比現在更遠離目標」的位置。預設 true。
    /// ⚠️ 這個懲罰項的量級（每遠離 1y 約 −0.5×weight）遠大於風箏之類的小權重提示（0.05），
    /// 所以刻意要拉開距離時必須關掉它，否則風箏會被靜默碾平 ——
    /// 見 <see cref="WantKiting"/>。關掉的只是這個「別後退」的偏好，
    /// 「躲到目標背後」的偏好與所有實際的閃避判定都不受影響。
    /// </param>
    public Func<WPos, float> GoalDodgeDirection(Actor target, WPos playerPos, float weight = 0.5f, bool penalizeRetreat = true)
    {
        var origin = target.Position;
        var facing = target.Rotation.ToDirection();
        var curDist = (playerPos - origin).Length();
        return p =>
        {
            var offset = p - origin;
            var dist = offset.Length();
            if (dist < 0.01f)
                return default;
            var behind = -facing.Dot(offset / dist); // 1 = directly behind target, -1 = directly in front
            if (!penalizeRetreat)
                return weight * behind;
            var retreat = Math.Max(0f, dist - curDist); // positive if this cell is further from target than our current position
            return weight * (behind - retreat * 0.5f);
        };
    }

    public Func<WPos, float> GoalDonut(WPos center, float innerRadius, float outerRadius, float weight = 1f)
    {
        var innerR = Math.Max(0f, innerRadius);
        var outerR = Math.Max(innerR + 1f, outerRadius);
        var innerSQ = innerR * innerR;
        var outerSQ = outerR * outerR;
        var g = _lastDonutGoal;
        if (g != null && g.Matches(center, innerSQ, outerSQ, weight))
            return g.Fn;
        g = new(center, innerSQ, outerSQ, weight);
        _lastDonutGoal = g;
        return g.Fn;
    }

    public Func<WPos, float> PullTargetToLocation(Actor target, WPos destination, float destRadius = 2f)
    {
        var enemy = FindEnemy(target);
        if (enemy == null)
            return _ => 0;

        var adjRange = enemy.TankDistance + target.HitboxRadius + 0.5f;
        var desiredToTarget = target.Position - destination;
        var leewaySq = destRadius * destRadius;
        if (desiredToTarget.LengthSq() > leewaySq)
        {
            var dest = destination - adjRange * desiredToTarget.Normalized();
            return GoalSingleTarget(dest, PathfindMapBounds.MapResolution, 10f);
        }
        return _ => default;
    }
}
