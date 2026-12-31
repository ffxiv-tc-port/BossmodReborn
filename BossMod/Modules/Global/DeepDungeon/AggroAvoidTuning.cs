using static FFXIVClientStructs.FFXIV.Client.Game.InstanceContent.InstanceContentDeepDungeon;

namespace BossMod.Global.DeepDungeon;

// 仇恨迴避的三項修正與診斷：已進範圍時不准更深、卡住只怪真正擋路的形狀、被蓋住的目標改成延後；另記「被發現」與每層摘要。
// 契約：只產生走位提示（禁區、目標區取捨）與 Information 行；不碰原生層，委派只捕獲值。全部在框架執行緒上跑。
public abstract partial class AutoClear
{
    #region 純函式（離線探針直接呼叫）

    /// <summary>玩家已在形狀裡（<paramref name="playerValue"/> ≤ 0）時要加的負邊距：縮到玩家外 <see cref="AggroMarginStandoff"/>，往 0.25y 格往下取整。</summary>
    /// <remarks>契約：<c>playerValue - 回傳值 ≥ AggroMarginStandoff</c>＝玩家格恆在縮小後的形狀外；取整只會讓形狀更小，方便同位置沿用委派。</remarks>
    public static float AggroInsideShrinkMargin(float playerValue) => MathF.Floor((playerValue - AggroMarginStandoff) * 4f) / 4f;

    /// <summary>玩家已在 <paramref name="a"/> 的形狀裡時要畫的禁區：比玩家更深的地方；扇形另禁「在扇形內又比玩家更靠近怪」的地方。</summary>
    /// <remarks>
    /// 契約：玩家格的值 ≥ <see cref="AggroMarginStandoff"/>（兩項各自都滿足）。扇形的等值線往內縮時頂點會往前移，只縮等值線會讓路線
    /// 從怪的正前方擦過（離怪更近）；圓的等值線就是離中心的距離，不需要第二項。
    /// </remarks>
    public static Func<WPos, float> AggroInsideShape(Actor a, float radius, bool inPotd, Func<WPos, float> shape, WPos player)
    {
        var level = InflateAggroShape(shape, AggroInsideShrinkMargin(shape(player)));
        var r = AggroShapeRadius(a, radius, inPotd, out var kind, out _, out _);
        if (kind != MobAggroKind.Sight)
            return level;
        var center = a.Position;
        var reach = r + AggroInsideShrinkMargin((player - center).Length() - r);
        return p => Math.Min(level(p), Math.Max((p - center).Length() - reach, shape(p)));
    }

    /// <summary>與 <see cref="AggroShape"/> 同值的一點求值，不配置委派（給每幀掃很多怪的覆蓋判斷用）。</summary>
    public static float AggroShapeAt(Actor a, float radius, bool inPotd, WPos p)
    {
        var r = AggroShapeRadius(a, radius, inPotd, out var kind, out _, out _);
        if (r <= 0f)
            return float.MaxValue;
        var off = p - a.Position;
        var dist = off.Length() - r;
        if (kind != MobAggroKind.Sight)
            return dist;
        var nl = (a.Rotation + SightHalfAngle).ToDirection().OrthoL();
        var nr = (a.Rotation - SightHalfAngle).ToDirection().OrthoR();
        var side = Math.Max(off.Dot(nl), off.Dot(nr));
        var main = dist > side ? dist : side;
        if (!SightNearCone(a, r, out var nearR, out var nearHalf))
            return main;
        var wl = (a.Rotation + nearHalf).ToDirection().OrthoL();
        var wr = (a.Rotation - nearHalf).ToDirection().OrthoR();
        var near = Math.Max(off.Length() - nearR, Math.Max(off.Dot(wl), off.Dot(wr)));
        return main < near ? main : near;
    }

    public enum AggroStuckAction { None, RelaxMargin, Yield, FallbackYield, UnattributedStall }

    /// <summary>卡住判定。<paramref name="attributable"/>＝人貼著加邊距的形狀（或目的地被形狀擋住）；<paramref name="attributionOn"/> 關＝舊規則。</summary>
    /// <remarks>契約：不可歸因的停頓不放寬也不讓路，只在 <see cref="AggroStuckFallbackSeconds"/> 秒後一律讓路（有上界）。</remarks>
    public static AggroStuckAction DecideAggroStuck(double stalledSeconds, bool hasMargin, bool attributable, bool attributionOn)
    {
        if (attributionOn && !attributable)
            return stalledSeconds >= AggroStuckFallbackSeconds ? AggroStuckAction.FallbackYield
                : stalledSeconds >= AggroMarginStuckSeconds ? AggroStuckAction.UnattributedStall : AggroStuckAction.None;
        if (stalledSeconds >= AggroMarginStuckSeconds && hasMargin)
            return AggroStuckAction.RelaxMargin;
        return stalledSeconds >= AggroStuckSeconds ? AggroStuckAction.Yield : AggroStuckAction.None;
    }

    /// <summary>寶箱挑選：最近的被蓋住時，有別的目標就改挑最近的沒被蓋住的（可能是 -1＝先去別處）；沒有別的目標才照舊挑最近的。</summary>
    /// <returns>要走去的候選索引；-1＝這一幀不走去任何寶箱。</returns>
    public static int PickCofferIndex(ReadOnlySpan<float> distance, ReadOnlySpan<bool> covered, bool otherTarget, out bool postponed)
    {
        int nearest = -1, free = -1;
        for (var i = 0; i < distance.Length; ++i)
        {
            if (nearest < 0 || distance[i] < distance[nearest])
                nearest = i;
            if (!covered[i] && (free < 0 || distance[i] < distance[free]))
                free = i;
        }
        postponed = nearest >= 0 && covered[nearest] && (free >= 0 || otherTarget);
        return postponed ? free : nearest;
    }

    /// <summary>寶箱從第一次被蓋住起滿 <see cref="AggroPostponeCapSeconds"/> 秒仍被蓋住時，要不要本層放棄它：聽覺／接近型放棄，視覺型與表外照舊走過去。</summary>
    /// <remarks>聽覺／接近是整個圓，走進去開箱一定被發現；視覺型站在背後就開得到。</remarks>
    public static bool AbandonCoveredCoffer(double coveredSeconds, MobAggroKind? coverer)
        => coveredSeconds >= AggroPostponeCapSeconds && coverer is MobAggroKind.Sound or MobAggroKind.Proximity;

    #endregion

    /// <summary>不可歸因的停頓最多容忍這麼久（秒）就一律讓路：遠處形狀堵住走廊、人停在遠處時的兜底。</summary>
    private const double AggroStuckFallbackSeconds = 10d;

    /// <summary>已在範圍內（只准往外）時，尋路連續這麼久（秒）算不出目的地就馬上讓路，不等一般的卡住判定。</summary>
    private const double AggroInsideBlockedSeconds = 0.5d;

    /// <summary>卡住要歸因給形狀：人離最近的加邊距形狀（真形狀距離）不超過「邊距＋這麼多」碼。</summary>
    private const float AggroStuckNearSlack = 1.5f;

    /// <summary>同一個寶箱本層從第一次被蓋住起最多延後這麼久（秒），之後仍被聽覺／接近型蓋住就本層放棄、其餘照舊走過去；防止一直有別的目標時永遠不決定。</summary>
    private const double AggroPostponeCapSeconds = 60d;

    /// <summary>上一幀判定被蓋住的目標，要離開形狀這麼多碼才算恢復；避免巡邏怪貼著寶箱時目標逐幀來回切換。</summary>
    private const float AggroPostponeHysteresis = 1f;

    /// <summary>傳送裝置不再被蓋住這麼久（秒）才結束這一輪等待；之後再被蓋住會重新等。</summary>
    private const double AggroPassageWaitResetSeconds = 3d;

    /// <summary>每層最多記幾行「被發現」；之後只計數，在每層摘要裡報。</summary>
    private const int AggroSpottedLogCap = 12;

    #region 上一幀每隻怪的形狀狀態（給「被發現」與進圈行）

    private enum AggroFrameState : byte { None, Off, InCombat, NotTravelling, Yielding, Evaluated }

    private enum AggroDraw : byte { Drawn, Shrunk, Inside, CoversCoffer, CoversPassage, CoversLight, Retreat }

    private sealed class AggroDrawFrame
    {
        public AggroFrameState State;
        public bool Relaxed;
        public ulong PullTarget;
        public int Count;
        public readonly ulong[] Ids = new ulong[MaxAggroCircles];
        public readonly AggroDraw[] Draws = new AggroDraw[MaxAggroCircles];
        public readonly float[] Margins = new float[MaxAggroCircles];
        public readonly List<ulong> OutOfWindow = [];

        public void Reset(AggroFrameState state)
        {
            State = state;
            Relaxed = false;
            PullTarget = 0;
            Count = 0;
            OutOfWindow.Clear();
        }

        public void Add(ulong id, AggroDraw draw, float margin)
        {
            if (Count >= Ids.Length)
                return;
            Ids[Count] = id;
            Draws[Count] = draw;
            Margins[Count] = margin;
            ++Count;
        }

        public string Describe(ulong id)
        {
            switch (State)
            {
                case AggroFrameState.None:
                    return "沒有資料";
                case AggroFrameState.Off:
                    return "沒畫：迴避關閉";
                case AggroFrameState.InCombat:
                    return "沒畫：戰鬥中";
                case AggroFrameState.NotTravelling:
                    return "沒畫：沒在趕路";
                case AggroFrameState.Yielding:
                    return "沒畫：讓路中";
            }
            for (var i = 0; i < Count; ++i)
            {
                if (Ids[i] != id)
                    continue;
                return Draws[i] switch
                {
                    AggroDraw.Drawn => $"有畫（邊距 {Margins[i]:f2}y{(Relaxed ? "，放寬中" : "")}）",
                    AggroDraw.Shrunk => $"有畫：人已在裡面，只禁止往更深處（{Margins[i]:f2}y）",
                    AggroDraw.Retreat => "有畫：人已在裡面，正在往外退",
                    AggroDraw.Inside => "沒畫：人已在裡面（跳過）",
                    AggroDraw.CoversCoffer => "沒畫：蓋住寶箱",
                    AggroDraw.CoversPassage => "沒畫：蓋住傳送裝置",
                    _ => "沒畫：蓋住光點",
                };
            }
            return id == PullTarget ? "沒畫：是目前目標" : OutOfWindow.Contains(id) ? "沒畫：出尋路範圍" : "沒畫：不在最近 6 隻內";
        }
    }

    private AggroDrawFrame _aggroDrawPrev = new(), _aggroDrawCur = new();

    /// <summary>每次 <see cref="AddAggroAvoidance"/> 開頭呼叫：上一幀的紀錄移到 Prev，本幀從頭記。</summary>
    private void AggroDrawNextFrame(AggroFrameState state)
    {
        (_aggroDrawPrev, _aggroDrawCur) = (_aggroDrawCur, _aggroDrawPrev);
        _aggroDrawCur.Reset(state);
    }

    #endregion

    #region 每層摘要

    private byte _aggroSumFloor = 255;
    private readonly int[] _aggroSumEntered = new int[4];
    private readonly int[] _aggroSumSpotted = new int[4];
    private int _aggroSumSpottedTransformed, _aggroSumSpottedLogged, _aggroSumRelax, _aggroSumYield, _aggroSumFallback, _aggroSumUnattributed;
    private int _aggroSumShrunk, _aggroSumPassageWaits, _aggroSumPassageTimeouts;
    private readonly HashSet<ulong> _aggroSumPostponed = [];
    private readonly HashSet<ulong> _aggroSumCoverSkipIds = [];

    private static int AggroKindIndex(MobAggroKind? kind) => kind is MobAggroKind k ? (int)k : 3;
    private static readonly string[] AggroKindNames = ["視覺", "聽覺", "接近", "表外"];

    private void AggroSumTouch()
    {
        if (_aggroSumFloor == 255)
            _aggroSumFloor = Palace.Floor;
    }

    /// <summary>換層時（<see cref="ResetFloorState"/>）呼叫：印上一層的摘要並清空本檔所有逐層狀態。</summary>
    private void FlushAggroFloorState()
    {
        if (_aggroSumFloor != 255)
        {
            Service.Logger.Information(
                $"[DD] 仇恨迴避本層摘要：樓層 {_aggroSumFloor}，進範圍 {AggroKindCounts(_aggroSumEntered)}；" +
                $"被發現 {AggroKindCounts(_aggroSumSpotted)}（另有變身中 {_aggroSumSpottedTransformed}；逐行記了 {_aggroSumSpottedLogged}）；" +
                $"已在範圍內改成不准更深 {_aggroSumShrunk} 次、先往外退 {_aggroSumRetreat} 次（退出去 {_aggroSumRetreatDone}）、引開擋路的怪 {_aggroSumPull} 次（打起來 {_aggroSumPullDone}）；放寬邊距 {_aggroSumRelax} 次、讓路 {_aggroSumYield} 次（其中 10 秒兜底 {_aggroSumFallback}）、" +
                $"不是被形狀擋住而沒放寬的停頓 {_aggroSumUnattributed} 次；目標被蓋住而照舊走進去 {_aggroSumCoverSkipIds.Count} 個、" +
                $"延後的寶箱／光點 {_aggroSumPostponed.Count} 個、在傳送裝置旁等怪走開 {_aggroSumPassageWaits} 次（逾時 {_aggroSumPassageTimeouts}）。");
        }
        _aggroSumFloor = 255;
        Array.Clear(_aggroSumEntered);
        Array.Clear(_aggroSumSpotted);
        _aggroSumSpottedTransformed = _aggroSumSpottedLogged = _aggroSumRelax = _aggroSumYield = _aggroSumFallback = _aggroSumUnattributed = 0;
        _aggroSumShrunk = _aggroSumPassageWaits = _aggroSumPassageTimeouts = 0;
        _aggroSumPostponed.Clear();
        _aggroSumCoverSkipIds.Clear();
        _aggroSumRetreat = _aggroSumRetreatDone = 0;
        _aggroRetreat = default;
        _aggroRetreatManualAt = default;
        ResetAggroPull();

        _aggroNoticed.Clear();
        _aggroTargetedAt.Clear();
        _aggroRecentNotices.Clear();
        _aggroPostponeSince.Clear();
        _aggroPostponeLogged.Clear();
        _aggroCoveredPrev.Clear();
        _aggroCoveredCur.Clear();
        _aggroLightPostponed = false;
        _aggroPassageWaitId = 0;
        _aggroPassageWaitDone = false;
        _aggroStallNoted = false;
        _aggroUnattributedLoggedFloor = 255;
        _aggroDrawPrev.Reset(AggroFrameState.None);
        _aggroDrawCur.Reset(AggroFrameState.None);
    }

    private static string AggroKindCounts(int[] c)
        => $"{c[0] + c[1] + c[2] + c[3]}（視覺 {c[0]}／接近 {c[2]}／聽覺 {c[1]}／表外 {c[3]}）";

    #endregion

    #region 被發現

    // 怪「自己發現玩家」：脫戰時 AggroPlayer 或目標指向玩家由假變真、前 3 秒玩家沒選中過牠。每隻怪每層只算一次。
    private readonly HashSet<ulong> _aggroNoticed = [];
    private readonly Dictionary<ulong, DateTime> _aggroTargetedAt = [];
    private readonly List<(WPos Pos, DateTime At)> _aggroRecentNotices = [];
    private DateTime _aggroOutOfCombatAt, _aggroCombatEndedAt;
    private bool _aggroWasInCombat;

    /// <summary>上一幀走去的目標種類；被發現那一幀常已因拉怪數上限停止趕路，所以記上一幀的。</summary>
    private string _aggroGoalPrev = "無";

    // 位置／朝向快照每秒換一次，發現當下拿「上一份」（1～2 秒前）算怪的位移與轉向、玩家速度。
    private Dictionary<ulong, (WPos Pos, Angle Rot)> _aggroSnapPrev = [], _aggroSnapCur = [];
    private DateTime _aggroSnapPrevAt, _aggroSnapCurAt;

    private void TrackAggroSpotted(Actor player, AIHints hints, Actor? coffer, Actor? passage, Actor? hoardLight)
    {
        var now = World.CurrentTime;
        if (player.TargetID != 0)
            _aggroTargetedAt[player.TargetID] = now;
        if (!player.InCombat)
            _aggroOutOfCombatAt = now;
        if (_aggroWasInCombat && !player.InCombat)
            _aggroCombatEndedAt = now;
        _aggroWasInCombat = player.InCombat;

        var targets = hints.PotentialTargets;
        if ((now - _aggroSnapCurAt).TotalSeconds >= 1d)
        {
            (_aggroSnapPrev, _aggroSnapCur) = (_aggroSnapCur, _aggroSnapPrev);
            _aggroSnapPrevAt = _aggroSnapCurAt;
            _aggroSnapCur.Clear();
            _aggroSnapCurAt = now;
            _aggroSnapCur[player.InstanceID] = (player.Position, player.Rotation);
            for (var i = 0; i < targets.Count; ++i)
            {
                var m = targets[i].Actor;
                if (!m.IsDeadOrDestroyed && !m.AggroPlayer && !m.InCombat)
                    _aggroSnapCur[m.InstanceID] = (m.Position, m.Rotation);
            }
        }

        for (var i = 0; i < targets.Count; ++i)
        {
            var a = targets[i].Actor;
            if (a.IsDeadOrDestroyed || !(a.AggroPlayer || a.TargetID == player.InstanceID) || !_aggroNoticed.Add(a.InstanceID))
                continue;
            var linked = false;
            for (var j = 0; j < _aggroRecentNotices.Count; ++j)
                linked |= (now - _aggroRecentNotices[j].At).TotalSeconds <= 3d && _aggroRecentNotices[j].Pos.InCircle(a.Position, 15f);
            if (_aggroRecentNotices.Count >= 8)
                _aggroRecentNotices.RemoveAt(0);
            _aggroRecentNotices.Add((a.Position, now));
            // 已經在戰鬥中加入的、或玩家 3 秒內選中過的（主動開怪）不算被發現。
            if ((now - _aggroOutOfCombatAt).TotalSeconds > 0.5d)
                continue;
            if (_aggroTargetedAt.TryGetValue(a.InstanceID, out var targetedAt) && (now - targetedAt).TotalSeconds <= 3d)
                continue;
            LogAggroSpotted(player, a, now, linked);
        }
        _aggroGoalPrev = coffer != null ? "寶箱" : passage != null ? "傳送裝置" : hoardLight != null ? "光點" : _travelGoalAdded ? "房間" : "無";
    }

    private void LogAggroSpotted(Actor player, Actor a, DateTime now, bool linked)
    {
        AggroSumTouch();
        var inPotd = Palace.DungeonId == DeepDungeonState.DungeonType.POTD;
        var radius = Config.AggroAvoidRadius;
        AggroShapeRadius(a, radius > 0f ? radius : 10f, inPotd, out var kind, out var isMimic, out _);
        var transformed = IsPlayerTransformed(player);
        if (transformed)
            ++_aggroSumSpottedTransformed;
        else
            ++_aggroSumSpotted[AggroKindIndex(kind)];
        if (_aggroSumSpottedLogged >= AggroSpottedLogCap)
            return;
        ++_aggroSumSpottedLogged;

        var off = player.Position - a.Position;
        var facing = MathF.Abs((off.ToAngle() - a.Rotation).Normalized().Deg);
        var motion = "無快照";
        var speed = "?";
        if (_aggroSnapPrevAt != default)
        {
            var age = (float)(now - _aggroSnapPrevAt).TotalSeconds;
            if (_aggroSnapPrev.TryGetValue(a.InstanceID, out var ms))
                motion = $"{age:f1} 秒內位移 {(a.Position - ms.Pos).Length():f1}y、轉向 {MathF.Abs((a.Rotation - ms.Rot).Normalized().Deg):f0}°";
            if (_aggroSnapPrev.TryGetValue(player.InstanceID, out var ps) && age > 0f)
                speed = $"{(player.Position - ps.Pos).Length() / age:f1}y/s";
        }
        var sinceCombat = _aggroCombatEndedAt == default ? "還沒打過" : $"{(now - _aggroCombatEndedAt).TotalSeconds:f1} 秒";
        Service.Logger.Information(
            $"[DD] 被發現：樓層 {Palace.Floor}，「{a.Name}」（NameID {a.NameID}、OID {a.OID:X}、{AggroKindNames[AggroKindIndex(kind)]}{(isMimic ? "、擬態怪" : "")}）" +
            $"中心距−hitbox {off.Length() - a.HitboxRadius:f1}y、在牠面向 {facing:f0}° 方向；怪 {motion}；玩家速度 {speed}；" +
            $"上一幀這隻的形狀：{_aggroDrawCur.Describe(a.InstanceID)}；上一幀正走去 {_aggroGoalPrev}（被蓋住的寶箱／光點 {_aggroCoveredPrev.Count} 個）；" +
            $"{AggroMoverText(now)}；離上次脫戰 {sinceCombat}；變身中 {(transformed ? "是" : "否")}；15y 內 3 秒內有別的怪剛發現玩家 {(linked ? "是" : "否")}。");
    }

    #endregion

    #region 被蓋住的目標改成延後

    private readonly List<Actor> _aggroCofferCandidates = [];
    private readonly Dictionary<ulong, DateTime> _aggroPostponeSince = [];
    private readonly HashSet<ulong> _aggroPostponeLogged = [];
    private HashSet<ulong> _aggroCoveredPrev = [], _aggroCoveredCur = [];
    private bool _aggroLightPostponed;

    private bool AggroPostponeEnabled(Actor player)
        => Config.AggroPostponeCoveredTargets && Config.AggroAvoid && Config.AggroAvoidRadius > 0f && !player.InCombat;

    /// <summary>最近一隻偵測範圍蓋住 <paramref name="p"/> 的未仇恨怪；目前目標不算（迴避本來就不畫它）。</summary>
    private Actor? AggroCoverer(AIHints hints, WPos p, float slack, ulong ignoreId)
    {
        var radius = Config.AggroAvoidRadius;
        var inPotd = Palace.DungeonId == DeepDungeonState.DungeonType.POTD;
        var targets = hints.PotentialTargets;
        for (var i = 0; i < targets.Count; ++i)
        {
            var a = targets[i].Actor;
            if (a.AggroPlayer || a.InCombat || a.IsDeadOrDestroyed || a.InstanceID == ignoreId)
                continue;
            var reach = a.HitboxRadius + radius + MimicExtraRadius + slack;
            if ((a.Position - p).LengthSq() <= reach * reach && AggroShapeAt(a, radius, inPotd, p) <= slack)
                return a;
        }
        return null;
    }

    /// <summary>這一幀這個目標算不算被蓋住（含遲滯與本層上限）；蓋住就記進 <see cref="_aggroCoveredCur"/>。</summary>
    private bool AggroTargetCovered(Actor player, AIHints hints, Actor target, DateTime now, out Actor? mob)
    {
        mob = null;
        var id = target.InstanceID;
        if (Approaching(player, target) == null)
            return false;
        if (_aggroPostponeSince.TryGetValue(id, out var since) && (now - since).TotalSeconds >= AggroPostponeCapSeconds)
            return false;
        mob = AggroCoverer(hints, target.Position, _aggroCoveredPrev.Contains(id) ? AggroPostponeHysteresis : 0f, player.TargetID);
        if (mob == null)
            return false;
        _aggroCoveredCur.Add(id);
        _aggroPostponeSince.TryAdd(id, now);
        return true;
    }

    /// <summary>
    /// 寶箱／光點被未仇恨怪的偵測範圍蓋住時改成延後：有別的目標（沒被蓋住的寶箱或光點、去別的房間）就先去那裡，每幀重評；
    /// 怪走開或已仇恨就恢復；沒有別的目標（或只剩傳送裝置）才照舊走過去。同一個寶箱本層最多延後 <see cref="AggroPostponeCapSeconds"/> 秒，見 <see cref="AbandonCoveredCofferAtCap"/>。
    /// </summary>
    /// <remarks>
    /// 契約：<paramref name="nearest"/> 是舊規則挑的寶箱，開關關掉或判不出來時原樣回傳；除了上限到時的放棄（<see cref="AbandonCoveredCofferAtCap"/>）只決定「這一幀走去哪個」，
    /// 所以「寶箱走不到」「遠距寶箱」「讓路放棄寶箱」照舊只看最後走去的那一個。光點延後的結果放在 <see cref="_aggroLightPostponed"/>。
    /// </remarks>
    private Actor? PickCofferAroundAggro(Actor player, AIHints hints, Actor? nearest, Actor? hoardLight, bool canNavigate)
    {
        (_aggroCoveredPrev, _aggroCoveredCur) = (_aggroCoveredCur, _aggroCoveredPrev);
        _aggroCoveredCur.Clear();
        _aggroLightPostponed = false;
        if (!AggroPostponeEnabled(player))
            return nearest;

        var now = World.CurrentTime;
        var desired = DesiredRoom;
        var travelElsewhere = _travelGoalAdded && _destinationSource != DestinationSource.FarCoffer
            && !(desired > 0 && desired < Palace.Rooms.Length && Palace.Rooms[desired].HasFlag(RoomFlags.Passage));
        var light = canNavigate && Config.AutoMoveTreasure && Config.BandedCoffer && hoardLight != null && Palace.GetPomanderState(PomanderID.Intuition).Active ? hoardLight : null;
        Actor? lightMob = null;
        var lightCovered = light != null && AggroTargetCovered(player, hints, light, now, out lightMob);

        for (var i = _aggroCofferCandidates.Count - 1; i >= 0; --i)
            if (AbandonCoveredCofferAtCap(player, hints, _aggroCofferCandidates[i], now))
                _aggroCofferCandidates.RemoveAt(i);

        var count = _aggroCofferCandidates.Count;
        if (count > 64)
            return nearest != null && _unreachableCoffers.Contains(nearest.InstanceID) ? null : nearest;
        Span<float> dist = stackalloc float[count];
        Span<bool> covered = stackalloc bool[count];
        Actor? nearestMob = null;
        for (var i = 0; i < count; ++i)
        {
            var c = _aggroCofferCandidates[i];
            dist[i] = player.DistanceToHitbox(c);
            covered[i] = AggroTargetCovered(player, hints, c, now, out var mob);
            if (c == nearest)
                nearestMob = mob;
        }
        var idx = PickCofferIndex(dist, covered, travelElsewhere || light != null && !lightCovered, out var postponed);
        var pick = idx >= 0 ? _aggroCofferCandidates[idx] : null;
        if (nearest != null && nearestMob != null)
            LogAggroPostpone(player, nearest, nearestMob, postponed, pick != null ? "別的寶箱" : light != null && !lightCovered ? "光點" : "別的房間");

        if (light != null && lightCovered && (pick != null && !_aggroCoveredCur.Contains(pick.InstanceID) || travelElsewhere))
        {
            _aggroLightPostponed = true;
            LogAggroPostpone(player, light, lightMob!, true, pick != null ? "寶箱" : "別的房間");
        }
        else if (light != null && lightCovered)
            LogAggroPostpone(player, light, lightMob!, false, "");
        return pick;
    }

    /// <summary>延後滿上限仍被聽覺／接近型蓋住的寶箱：寫進 <see cref="_unreachableCoffers"/>（換層清空），回 true 讓呼叫端這一幀就把它從候選拿掉。</summary>
    /// <remarks>上限過後每幀照樣判（怪晃回來蓋住也放棄）；AI 沒在替玩家走路時不放棄，與其他寶箱放棄同一道閘門。</remarks>
    private bool AbandonCoveredCofferAtCap(Actor player, AIHints hints, Actor coffer, DateTime now)
    {
        var id = coffer.InstanceID;
        if (!_aggroPostponeSince.TryGetValue(id, out var since) || (now - since).TotalSeconds < AggroPostponeCapSeconds
            || Approaching(player, coffer) == null || !AiDriving())
            return false;
        var mob = AggroCoverer(hints, coffer.Position, _aggroCoveredPrev.Contains(id) ? AggroPostponeHysteresis : 0f, player.TargetID);
        var kind = mob != null ? MobAggroData.Lookup(mob.NameID) : null;
        if (mob == null || !AbandonCoveredCoffer((now - since).TotalSeconds, kind))
            return false;
        _unreachableCoffers.Add(id);
        Service.Logger.Information(
            $"[DD] 放棄寶箱：延後 {AggroPostponeCapSeconds:f0} 秒後仍被「{mob.Name}」（{AggroKindNames[AggroKindIndex(kind)]}）蓋住，本層不開" +
            $"（樓層 {Palace.Floor}、{AggroTargetLabel(coffer)} OID {coffer.OID:X}、{player.DistanceToHitbox(coffer):f1}y 外）。");
        return true;
    }

    private static string AggroTargetLabel(Actor target) => target.OID == (uint)OID.BandedCofferIndicator ? "埋藏寶藏光點" : target.Name.Length > 0 ? target.Name : "寶箱";

    private void LogAggroPostpone(Actor player, Actor target, Actor mob, bool postponed, string instead)
    {
        if (postponed)
        {
            AggroSumTouch();
            _aggroSumPostponed.Add(target.InstanceID);
        }
        if (!_aggroPostponeLogged.Add(target.InstanceID ^ (postponed ? 0UL : 1UL << 63)))
            return;
        Service.Logger.Information(postponed
            ? $"[DD] 仇恨迴避延後目標：樓層 {Palace.Floor}，{AggroTargetLabel(target)}（{player.DistanceToHitbox(target):f1}y 外）在「{mob.Name}」的偵測範圍內 ⇒ 先去{instead}；" +
              $"每幀重評，怪走開或已仇恨就恢復，本層最多延後 {AggroPostponeCapSeconds:f0} 秒。"
            : $"[DD] 仇恨迴避：樓層 {Palace.Floor}，{AggroTargetLabel(target)}（{player.DistanceToHitbox(target):f1}y 外）在「{mob.Name}」的偵測範圍內，但沒有別的目標可先去 ⇒ 照舊走過去。");
    }

    // 傳送裝置被蓋住時保留形狀、站在外面等；逾時或人已在那隻的範圍裡就照舊走進去。
    private ulong _aggroPassageWaitId;
    private DateTime _aggroPassageWaitSince, _aggroPassageCoveredAt;
    private bool _aggroPassageWaitDone;

    private bool AggroPassageWait(Actor passage, Actor mob, DateTime now)
    {
        var wait = Config.AggroPassageWaitSeconds;
        if (!Config.AggroPostponeCoveredTargets || wait <= 0f)
            return false;
        _aggroPassageCoveredAt = now;
        if (_aggroPassageWaitId != passage.InstanceID)
        {
            (_aggroPassageWaitId, _aggroPassageWaitSince, _aggroPassageWaitDone) = (passage.InstanceID, now, false);
            AggroSumTouch();
            ++_aggroSumPassageWaits;
            Service.Logger.Information(
                $"[DD] 仇恨迴避等待：樓層 {Palace.Floor}，傳送裝置在「{mob.Name}」的偵測範圍內 ⇒ 保留形狀、在範圍外等最多 {wait:f0} 秒，逾時才照舊走進去。");
        }
        if (!_aggroPassageWaitDone && (now - _aggroPassageWaitSince).TotalSeconds >= wait)
        {
            _aggroPassageWaitDone = true;
            ++_aggroSumPassageTimeouts;
            Service.Logger.Information($"[DD] 仇恨迴避等待逾時：樓層 {Palace.Floor}，等了 {wait:f0} 秒「{mob.Name}」仍蓋住傳送裝置 ⇒ 照舊走進去。");
        }
        return !_aggroPassageWaitDone;
    }

    private void AggroPassageNotCovered(DateTime now)
    {
        if (_aggroPassageWaitId != 0 && (now - _aggroPassageCoveredAt).TotalSeconds > AggroPassageWaitResetSeconds)
            _aggroPassageWaitId = 0;
    }

    #endregion

    #region 卡住歸因

    /// <summary>這一幀趕路要去的下一個門口（下一間房那一側）；沒有就是 null。只給卡住歸因判「目的地被形狀擋住」。</summary>
    private WPos? _aggroTravelDoor;

    private bool _aggroStallNoted;
    private byte _aggroUnattributedLoggedFloor = 255;

    private string AggroNavDestText(DateTime now)
        => Autorotation.MiscAI.NormalMovement.Instance == null ? "自動移動模組不在（判斷不了）"
            : Autorotation.MiscAI.NormalMovement.NoDestinationSince is DateTime s ? $"已 {(now - s).TotalSeconds:f1} 秒算不出" : "有";

    /// <summary>被發現／進圈行用：尋路算不算得出目的地、移動此刻由誰在下指令（上一幀的結果）。</summary>
    private string AggroMoverText(DateTime now)
        => $"尋路目的地 {AggroNavDestText(now)}、移動由{(Autorotation.MiscAI.NormalMovement.OwnsMovement ? "自動移動模組" : "AI 自動走位")}下指令、玩家手動輸入 {(MovementOverride.Instance?.IsMoveRequested() == true ? "有" : "無")}";

    #endregion
}
