using BossMod.Pathfinding;
using System.Threading;

namespace BossMod.AI;

/// <summary>
/// 閃避移動路徑的白色預告提早出現：把「畫出來但還不算危險」的 AOE（<see cref="AIHints.PreviewForbiddenZones"/>）也當危險區，
/// 另算一次只給疊加層看的尋路。
/// </summary>
/// <remarks>
/// 契約：不讀寫 AI 自己的尋路 Context、反轉去抖動、號誌與任何移動輸出；輸入一律是呼叫端抄好的快照，
/// 輸入緩衝只在 <see cref="TryStart"/> 搶到「沒在跑」之後才寫。背景只在執行緒集區跑，不碰 ImGui／Dalamud 服務（log 除外）。
/// <see cref="TryStart"/>／<see cref="TryGetResult"/>／<see cref="Reset"/> 同一時間只能有一條執行緒呼叫（AIBehaviour 後半段，號誌區段內）。
/// </remarks>
public sealed class AIPathPreview : IThreadPoolWorkItem
{
    /// <summary>結果過了這麼久（遊戲時間）就不畫：玩家已經走開或危險區換了。</summary>
    public const double ResultTtlSeconds = 0.3d;
    /// <summary>兩次背景尋路的最短間隔（遊戲時間）。</summary>
    public const double RestartIntervalSeconds = 0.1d;
    // 與 RasterizeForbiddenZones 的生效時刻分群窗同寬：同一波的預告區一起算
    private const double SameWaveSeconds = 0.5d;

    private readonly NavigationDecision.Context _ctx = new() { LogTag = "AI-preview", LogLookahead = false };
    private (Func<WPos, float>, DateTime, ulong)[] _zones = [];
    private Func<WPos, float>[] _goals = [];
    private AIHints.PathfindMapInputs _map;
    private DateTime _now;
    private WPos _position;
    private bool _casting;
    private float _speed, _cushion, _activationCushion;
    private int _running;
    private DateTime _lastStart;
    private static int _errorLogged;

    private readonly object _resultLock = new();
    private WPos? _dest, _next;
    private DateTime _resultStamp;

    /// <summary>預告區裡蓋到 <paramref name="pos"/>、生效在 <paramref name="now"/> 之後最早的那個時刻；沒有＝null。</summary>
    public static DateTime? SoonestCovering((Func<WPos, float> shapeDistance, DateTime activation)[] zones, int count, WPos pos, DateTime now)
    {
        DateTime? soonest = null;
        for (var i = 0; i < count; ++i)
        {
            ref readonly var z = ref zones[i];
            if (z.activation > now && (soonest == null || z.activation < soonest) && z.shapeDistance(pos) <= 0f)
                soonest = z.activation;
        }
        return soonest;
    }

    /// <summary>抄好輸入：真危險區＋生效不晚於「蓋到腳下最早那一波」的預告區，依生效時刻排序。沒有預告區蓋到腳下回 false。</summary>
    /// <remarks>呼叫端保證背景沒在跑（<see cref="TryStart"/> 或同步呼叫 <see cref="Compute"/> 的離線驗證）。</remarks>
    public bool Prepare((Func<WPos, float>, DateTime, ulong)[] forbidden, (Func<WPos, float> shapeDistance, DateTime activation)[] preview, int previewCount,
        Func<WPos, float>[] goals, in AIHints.PathfindMapInputs map, DateTime now, WPos position, bool casting, float speed, float cushion, float activationCushion)
    {
        if (SoonestCovering(preview, previewCount, position, now) is not DateTime soonest)
            return false;
        var cutoff = soonest.AddSeconds(SameWaveSeconds);
        var count = forbidden.Length;
        for (var i = 0; i < previewCount; ++i)
            if (preview[i].activation <= cutoff)
                ++count;
        if (_zones.Length != count)
            _zones = new (Func<WPos, float>, DateTime, ulong)[count];
        Array.Copy(forbidden, _zones, forbidden.Length);
        var n = forbidden.Length;
        for (var i = 0; i < previewCount; ++i)
        {
            ref readonly var p = ref preview[i];
            if (p.activation > cutoff)
                continue;
            // 插入排序（危險區本來就依生效時刻排好）：RasterizeForbiddenZones 的分群要求依生效時刻排序
            var j = n++;
            while (j > 0 && _zones[j - 1].Item2 > p.activation)
            {
                _zones[j] = _zones[j - 1];
                --j;
            }
            _zones[j] = (p.shapeDistance, p.activation, 0ul);
        }
        if (_goals.Length != goals.Length)
            _goals = goals.Length == 0 ? [] : new Func<WPos, float>[goals.Length];
        Array.Copy(goals, _goals, goals.Length);
        _map = map;
        _now = now;
        _position = position;
        _casting = casting;
        _speed = speed;
        _cushion = cushion;
        _activationCushion = activationCushion;
        return true;
    }

    /// <summary>用 <see cref="Prepare"/> 抄好的輸入跑一次尋路（與 AI 同一支，不去抖動、不預判下一波）。</summary>
    public NavigationDecision Compute()
    {
        AIHints.InitPathfindMap(_ctx.Map, in _map);
        return NavigationDecision.BuildFromSnapshot(_ctx, _now, _position, _casting, _zones, _goals, [], null, _speed, _cushion, false, _activationCushion, null);
    }

    /// <summary>背景沒在跑、距上次夠久、有預告區蓋到腳下時抄輸入並丟到執行緒集區；true＝已丟出。</summary>
    public bool TryStart((Func<WPos, float>, DateTime, ulong)[] forbidden, (Func<WPos, float> shapeDistance, DateTime activation)[] preview, int previewCount,
        Func<WPos, float>[] goals, in AIHints.PathfindMapInputs map, DateTime now, WPos position, bool casting, float speed, float cushion, float activationCushion)
    {
        if ((now - _lastStart).TotalSeconds is >= 0d and < RestartIntervalSeconds)
            return false;
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
            return false;
        if (!Prepare(forbidden, preview, previewCount, goals, in map, now, position, casting, speed, cushion, activationCushion))
        {
            Volatile.Write(ref _running, 0);
            return false;
        }
        _lastStart = now;
        ThreadPool.UnsafeQueueUserWorkItem(this, preferLocal: false);
        return true;
    }

    // 在執行緒集區上跑：擲出去＝整個遊戲結束，所以全包
    void IThreadPoolWorkItem.Execute()
    {
        try
        {
            var d = Compute();
            var ok = d.Destination != null && d.LeewaySeconds < float.MaxValue;
            lock (_resultLock)
            {
                _dest = ok ? d.Destination : null;
                _next = ok ? d.NextWaypoint : null;
                _resultStamp = _now;
            }
        }
        catch (Exception ex)
        {
            lock (_resultLock)
                _dest = null;
            if (Interlocked.Exchange(ref _errorLogged, 1) == 0)
                Service.Logger.Warning($"[AI 閃避路徑] 提早預告的尋路擲出例外，這一次不畫預告（之後同樣的錯誤不再記）：{ex}");
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }

    /// <summary>最近一次背景尋路的結果；沒有、沒有目的地或已經超過 <see cref="ResultTtlSeconds"/> 回 false。</summary>
    public bool TryGetResult(DateTime now, out WPos destination, out WPos? nextWaypoint)
    {
        lock (_resultLock)
        {
            if (_dest is WPos d && (now - _resultStamp).TotalSeconds is >= 0d and <= ResultTtlSeconds)
            {
                destination = d;
                nextWaypoint = _next;
                return true;
            }
        }
        destination = default;
        nextWaypoint = null;
        return false;
    }

    /// <summary>條件不再成立：丟掉舊結果（還在跑的那一次做完會再寫一次，靠 <see cref="ResultTtlSeconds"/> 過期）。</summary>
    public void Reset()
    {
        lock (_resultLock)
            _dest = null;
    }
}

/// <summary>疊加層的線每次「從沒有到出現」記一筆，每分鐘一行 Information（只在那一分鐘有線出現時寫）。</summary>
/// <remarks>任何執行緒都可呼叫；鎖內只做計數與組字串，寫 log 在鎖外。</remarks>
public static class AIPathLineDigest
{
    /// <remarks><see cref="MovingAtOnce"/>＝黃線（餘裕 ≥ 換色門檻）、<see cref="MovingUrgent"/>＝紅線；彙總的「第一眼就黃線」沿用舊意思＝兩者合計。</remarks>
    public enum Kind { Preview, MovingAtOnce, EarlyPreview, MovingUrgent, Count }

    /// <summary>離判定超過這個秒數＝常駐禁區（例如以 <c>DateTime.MaxValue</c> 當生效時刻的場地外），計入「不知道」；與光柵化把生效時刻夾在 120 秒內同口徑。</summary>
    public const float PermanentLeadSeconds = 120f;

    private const int Cap = 128;
    private static readonly object _lock = new();
    private static readonly int[] _counts = new int[(int)Kind.Count];
    private static readonly float[] _leads = new float[Cap], _gains = new float[Cap], _sortScratch = new float[Cap];
    private static readonly float[] _leeways = new float[Cap], _cushions = new float[Cap], _thresholds = new float[Cap];
    private static int _nLeads, _nGains, _unknownLead, _permanentLead, _nLeeways, _nSettings;
    private static DateTime _windowStart, _windowLast;

    /// <param name="lead">出現時離判定幾秒；NaN＝不知道（找不到蓋到腳下的那一波）。</param>
    /// <param name="leeway">出現時的尋路餘裕；不是有限值（沒有要閃的危險，例如提早預告）就不計。</param>
    /// <param name="cushion">當下的 <c>ActivationTimeCushion</c>。</param>
    /// <param name="threshold">當下的 <c>MovementUrgencyThreshold</c>。</param>
    public static void Record(Kind kind, DateTime now, float lead, float leeway, float cushion, float threshold)
    {
        string? summary;
        lock (_lock)
        {
            summary = TakeSummaryIfDue(now);
            Touch(now);
            ++_counts[(int)kind];
            if (float.IsNaN(lead) || lead > PermanentLeadSeconds)
            {
                ++_unknownLead;
                if (lead > PermanentLeadSeconds)
                    ++_permanentLead;
            }
            else if (_nLeads < Cap)
            {
                _leads[_nLeads++] = lead;
            }
            if (leeway < float.MaxValue && _nLeeways < Cap)
                _leeways[_nLeeways++] = leeway;
            if (_nSettings < Cap)
            {
                _cushions[_nSettings] = cushion;
                _thresholds[_nSettings++] = threshold;
            }
        }
        if (summary != null)
            Service.Logger.Information(summary);
    }

    /// <summary>提早預告之後，AI 自己的線（白或黃）晚了幾秒才出現。</summary>
    public static void RecordGain(DateTime now, float gain)
    {
        string? summary;
        lock (_lock)
        {
            summary = TakeSummaryIfDue(now);
            Touch(now);
            if (_nGains < Cap)
                _gains[_nGains++] = gain;
        }
        if (summary != null)
            Service.Logger.Information(summary);
    }

    public static void Tick(DateTime now)
    {
        string? summary;
        lock (_lock)
            summary = TakeSummaryIfDue(now);
        if (summary != null)
            Service.Logger.Information(summary);
    }

    private static void Touch(DateTime now)
    {
        if (_windowStart == default)
            _windowStart = now;
        if (now > _windowLast)
            _windowLast = now;
    }

    private static string? TakeSummaryIfDue(DateTime now)
    {
        if (_windowStart == default || (now - _windowStart).TotalSeconds < MinuteLogDigest.WindowSeconds)
            return null;
        var sb = new StringBuilder();
        sb.Append("[AI 閃避路徑][每分鐘彙總] ").Append(_windowStart.ToString("HH:mm:ss")).Append('～').Append(_windowLast.ToString("HH:mm:ss"))
            .Append("：線出現 ").Append(_counts[0] + _counts[1] + _counts[2] + _counts[3]).Append(" 次（白色預告 ").Append(_counts[0])
            .Append("、第一眼就黃線 ").Append(_counts[1] + _counts[3]).Append("、畫出但還不危險就提早預告 ").Append(_counts[2]).Append("）；出現時離判定 ");
        AppendStats(sb, _leads, _nLeads);
        if (_unknownLead != 0)
            sb.Append("（不知道 ").Append(_unknownLead).Append(" 次）");
        sb.Append("；提早預告比 AI 自己的線早 ");
        AppendStats(sb, _gains, _nGains);
        sb.Append("；第一眼就在走拆開：黃線（餘裕 ≥1 秒）").Append(_counts[1]).Append(" 次、紅線 ").Append(_counts[3]).Append(" 次");
        if (_permanentLead != 0)
            sb.Append("；離判定不知道裡有 ").Append(_permanentLead).Append(" 次是常駐禁區（生效在 120 秒後）");
        sb.Append("；出現時尋路餘裕 ");
        AppendMedian(sb, _leeways, _nLeeways);
        sb.Append("、閃避時機安全緩衝 ");
        AppendMedian(sb, _cushions, _nSettings);
        sb.Append("、移動急迫度緩衝 ");
        AppendMedian(sb, _thresholds, _nSettings);
        Array.Clear(_counts);
        _nLeads = _nGains = _unknownLead = _permanentLead = _nLeeways = _nSettings = 0;
        _windowStart = _windowLast = default;
        return sb.ToString();
    }

    // 「不知道」印 ?，不寫成 0
    private static void AppendStats(StringBuilder sb, float[] values, int n)
    {
        if (n == 0)
        {
            sb.Append("中位 ? 秒、最短 ? 秒");
            return;
        }
        Array.Copy(values, _sortScratch, n);
        Array.Sort(_sortScratch, 0, n);
        var median = (n & 1) == 1 ? _sortScratch[n >> 1] : 0.5f * (_sortScratch[(n >> 1) - 1] + _sortScratch[n >> 1]);
        sb.Append("中位 ").Append(median.ToString("f1")).Append(" 秒、最短 ").Append(_sortScratch[0].ToString("f1")).Append(" 秒");
    }

    private static void AppendMedian(StringBuilder sb, float[] values, int n)
    {
        if (n == 0)
        {
            sb.Append("中位 ? 秒");
            return;
        }
        Array.Copy(values, _sortScratch, n);
        Array.Sort(_sortScratch, 0, n);
        var median = (n & 1) == 1 ? _sortScratch[n >> 1] : 0.5f * (_sortScratch[(n >> 1) - 1] + _sortScratch[n >> 1]);
        sb.Append("中位 ").Append(median.ToString("f1")).Append(" 秒");
    }
}
