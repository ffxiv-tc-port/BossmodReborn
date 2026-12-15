using FFXIVClientStructs.FFXIV.Client.System.Framework;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;

namespace BossMod;

// 其他插件（施放端，例 WrathCombo）經 IPC 要求「帶我走到能對某目標施放的位置」的租約表。
// 契約：IPC 端點只排隊；租約與狀態只在框架執行緒（UpdateFrame／AddGoal）改。跨幀只存目標 id，每幀重查 Actor。
// 租約自己到期（上限 MaxSeconds），擁有者卸載時清掉；同時有多筆時只服務最早開始的那一筆。
// 做法是在 AI 目標區加一個「距目標 range 內（needLos 時另要看得到）」的低權重區：禁區是尋路的硬限制，不受影響；
// 權重低於模組目標的最小級距（1）與閃避方向偏好的擺幅（±0.5）⇒ 只在它們打平的安全格之間挑。

// 視線是近似：從目標頭頂高度（+2 米）水平放 RayCount 條射線，記每個方向多遠內沒被地形擋；格子落在兩條相鄰射線
// 都通的距離內才算看得到。高低差大的場地會偏保守或偏樂觀；碰撞模組拿不到時退成只看距離。
public static class ExternalApproachRequest
{
    public const float MaxSeconds = 5f;
    public const float MaxRange = 50f;
    public const float GoalWeight = 0.25f;
    public const int RayCount = 36;
    private const float EyeHeight = 2f;
    private const float LosMargin = 0.5f;
    private const long StaleEvalMs = 500;
    private const long VisRecomputeMinMs = 250;
    private const long VisMaxAgeMs = 2000;

    // IPC 回傳的整數值；新增只能往後加，已出貨的值不可改語意。
    public enum State
    {
        None = 0,              // 沒有這個擁有者的租約（或已到期／已釋放；剛送出的要求下一幀才反映）
        Approaching = 1,       // 目標區已加，還沒到位
        InPosition = 2,        // 已在距離內（needLos 時另看得到）；目標區照加，閃避時優先留在範圍內
        TargetUnavailable = 3, // 目標不在、已消失，或是已死的敵人
        SafetyFirst = 4,       // 目標區已加，但這一幀有危險區：只在安全格之間挑
        AIDisabled = 5,        // BMR AI 沒開：不做事
        PlayerCasting = 6,     // 玩家讀條中：不為這個要求起步
        SettingOff = 7,        // 使用者在 BMR 設定關掉了這個功能
        MovementBlocked = 8,   // AI 這一幀沒評估走位（禁止移動、外部暫停、擊退未結算、死亡等）
        Superseded = 9,        // 另一個插件的要求先開始，正在服務它
    }

    private readonly record struct Command(string Owner, ulong TargetId, float Range, bool NeedLos, float Seconds, bool Release);
    public sealed record class Lease(string Owner, ulong TargetId, float Range, bool NeedLos, long ExpiresAtMs, long StartMs, long Seq);
    private sealed record class Snapshot(string? ActiveOwner, State ActiveState, string[] OtherOwners);

    private static readonly object _queueLock = new();
    private static List<Command> _queue = [];
    private static volatile Snapshot _published = new(null, State.None, []);

    // 以下只在框架執行緒讀寫
    private static readonly List<Lease> _leases = [];
    private static long _seq;
    private static Lease? _active;
    private static bool _serving;
    private static long _nowMs;
    private static long _prevNowMs;
    private static State _evalState;
    private static long _evalSeq;
    private static long _lastEvalMs;
    private static State _frameState;
    private static readonly long[] _stateMs = new long[10];
    private static uint _goalFrame = uint.MaxValue;
    private static long _goalSeq;
    private static Func<WPos, float>? _goal;
    private static float[]? _vis;
    private static Vector3 _visEye;
    private static float _visRadius;
    private static long _visAtMs = long.MinValue / 2;
    private static ulong _visTarget;
    private static long _errorLoggedAtMs = long.MinValue / 2;

    /// <summary>排隊一筆要求；同一擁有者再送＝續期（同目標）或換目標。秒數夾到 <see cref="MaxSeconds"/>、距離夾到 <see cref="MaxRange"/>。</summary>
    /// <returns>收下排隊＝true；擁有者未載入、目標 id 為 0、數值非正常值一律 false。</returns>
    public static bool Request(string owner, ulong targetId, float range, bool needLos, float seconds, Func<bool> ownerIsLoaded)
    {
        if (string.IsNullOrWhiteSpace(owner) || targetId == 0 || !float.IsFinite(range) || range <= 0f || !float.IsFinite(seconds) || seconds <= 0f)
            return false;
        var cmd = new Command(owner, targetId, Math.Min(range, MaxRange), needLos, Math.Min(seconds, MaxSeconds), false);
        lock (_queueLock)
        {
            // ownerIsLoaded 在鎖內求值：與卸載時排入的釋放互斥，釋放一定排在它後面。
            if (!ownerIsLoaded())
                return false;
            _queue.Add(cmd);
        }
        return true;
    }

    /// <summary>排隊釋放；回傳這個擁有者當下有沒有生效或排隊中的要求。</summary>
    public static bool Release(string owner)
    {
        if (string.IsNullOrWhiteSpace(owner))
            return false;
        var snap = _published;
        lock (_queueLock)
        {
            var had = snap.ActiveOwner == owner || Array.IndexOf(snap.OtherOwners, owner) >= 0 || _queue.Exists(c => c.Owner == owner && !c.Release);
            _queue.Add(new(owner, 0, 0f, false, 0f, true));
            return had;
        }
    }

    public static State GetState(string owner)
    {
        var snap = _published;
        if (owner == null)
            return State.None;
        if (snap.ActiveOwner == owner)
            return snap.ActiveState;
        return Array.IndexOf(snap.OtherOwners, owner) >= 0 ? State.Superseded : State.None;
    }

    public static void Reset()
    {
        lock (_queueLock)
            _queue = [];
        _leases.Clear();
        _active = null;
        _serving = false;
        _evalSeq = _goalSeq = 0;
        _goal = null;
        _vis = null;
        _published = new(null, State.None, []);
    }

    /// <summary>框架執行緒每幀一次、在循環模組與 AI 之前：套用排隊的要求、清到期、選出要服務的租約並發布狀態。</summary>
    public static void UpdateFrame(long nowMs, bool aiEnabled, bool settingOn, bool movementHeld, Action<string>? log)
    {
        _prevNowMs = _nowMs;
        _nowMs = nowMs;
        if (_active != null && _prevNowMs != 0)
            _stateMs[(int)_frameState] += Math.Max(0, nowMs - _prevNowMs);

        if (_active == null && _leases.Count == 0 && _published.ActiveOwner == null && _queue.Count == 0)
            return; // 沒有任何要求：只讀幾個欄位就返回（排隊中的那筆最晚下一幀處理）
        List<Command>? cmds = null;
        lock (_queueLock)
        {
            if (_queue.Count != 0)
            {
                cmds = _queue;
                _queue = [];
            }
        }
        if (cmds != null)
            foreach (var c in cmds)
                Apply(c, nowMs, log);
        for (var i = _leases.Count - 1; i >= 0; --i)
            if (_leases[i].ExpiresAtMs <= nowMs)
                End(i, "租約到期（對方沒有續約）", nowMs, log);

        Lease? next = null;
        foreach (var l in _leases)
            if (next == null || l.Seq < next.Seq)
                next = l;
        if (next?.Seq != _active?.Seq)
        {
            _active = next;
            Array.Clear(_stateMs);
            if (next != null)
                LogStart(next, aiEnabled, settingOn, log);
        }

        _serving = _active != null && settingOn && aiEnabled && !movementHeld;
        _frameState = _active == null ? State.None
            : !settingOn ? State.SettingOff
            : !aiEnabled ? State.AIDisabled
            : movementHeld ? State.MovementBlocked
            : _evalSeq == _active.Seq && nowMs - _lastEvalMs <= StaleEvalMs ? _evalState
            : nowMs - _active.StartMs <= StaleEvalMs ? State.Approaching
            : State.MovementBlocked;
        Publish();
    }

    /// <summary>
    /// AI 建目標區時呼叫（AIBehaviour 與自動移動模組各一處，主執行緒、在丟去尋路之前）。同一幀重複呼叫只加一次、不重算。
    /// 例外只記 log、不往外擲：這裡壞掉不可以拖垮同一幀的閃避。
    /// </summary>
    public static void AddGoal(AIHints hints, WorldState ws, Actor player)
    {
        var lease = _active;
        if (lease == null || !_serving)
            return;
        try
        {
            var frame = ws.Frame.Index;
            if (_goalFrame == frame && _goalSeq == lease.Seq)
            {
                if (_goal != null && !hints.GoalZones.Contains(_goal))
                    hints.GoalZones.Add(_goal);
                return;
            }
            _goalFrame = frame;
            _goalSeq = lease.Seq;
            _goal = null;
            var state = Evaluate(hints, ws, player, lease, NativeRayClearDistance);
            SetEval(lease, state);
        }
        catch (Exception ex)
        {
            SetEval(lease, State.MovementBlocked);
            if (_nowMs - _errorLoggedAtMs >= 60000)
            {
                _errorLoggedAtMs = _nowMs;
                Service.Logger?.Error(ex, "[BMR IPC] 接近要求的目標區計算失敗（這一幀不加目標區，閃避照常）；60 秒內不再記");
            }
        }
    }

    /// <summary>純計算部分（離線可測）：ray(origin, 單位方向, 最遠距離) 回沒被擋的距離。</summary>
    public static State Evaluate(AIHints hints, WorldState ws, Actor player, Lease lease, Func<Vector3, Vector3, float, float> ray)
    {
        var target = ws.Actors.Find(lease.TargetId);
        if (target == null || target.IsDestroyed || target.IsDead && !target.IsAlly)
            return State.TargetUnavailable;
        if (player.CastInfo != null)
            return State.PlayerCasting;
        var radius = lease.Range + target.HitboxRadius;
        float[]? clear = null;
        var losOk = true;
        if (lease.NeedLos)
        {
            clear = Visibility(target, radius, ray);
            var from = new Vector3(player.PosRot.X, player.PosRot.Y + EyeHeight, player.PosRot.Z);
            var to = new Vector3(target.PosRot.X, target.PosRot.Y + EyeHeight, target.PosRot.Z);
            var off = to - from;
            var len = off.Length();
            losOk = len < 0.1f || ray(from, off / len, len) >= len;
        }
        _goal = MakeGoal(target.Position, radius, clear, GoalWeight);
        hints.GoalZones.Add(_goal);
        var inRange = (player.Position - target.Position).LengthSq() <= radius * radius;
        return inRange && losOk ? State.InPosition : hints.ForbiddenZones.Count != 0 ? State.SafetyFirst : State.Approaching;
    }

    /// <summary>距 center 在 radius 內（給了 clear 時另要落在相鄰兩條射線都通的距離內）＝weight，其餘 0。clear 建好後不再改（背景尋路會讀）。</summary>
    public static Func<WPos, float> MakeGoal(WPos center, float radius, float[]? clear, float weight)
    {
        var rsq = radius * radius;
        if (clear == null)
            return p => (p - center).LengthSq() <= rsq ? weight : 0f;
        var n = clear.Length;
        var step = MathF.Tau / n;
        return p =>
        {
            var off = p - center;
            var dsq = off.LengthSq();
            if (dsq > rsq)
                return 0f;
            var a = MathF.Atan2(off.Z, off.X);
            if (a < 0f)
                a += MathF.Tau;
            var i = (int)(a / step) % n;
            var limit = Math.Min(clear[i], clear[(i + 1) % n]);
            return dsq <= limit * limit ? weight : 0f;
        };
    }

    /// <summary>從目標頭頂高度水平放 <see cref="RayCount"/> 條射線，回每條「多遠內沒被擋」（扣安全邊）。</summary>
    public static float[] BuildVisibility(Vector3 eye, float maxDist, Func<Vector3, Vector3, float, float> ray)
    {
        var res = new float[RayCount];
        var step = MathF.Tau / RayCount;
        for (var i = 0; i < RayCount; ++i)
        {
            var a = i * step;
            var d = ray(eye, new(MathF.Cos(a), 0f, MathF.Sin(a)), maxDist);
            res[i] = d >= maxDist ? maxDist : Math.Max(0f, d - LosMargin);
        }
        return res;
    }

    private static float[] Visibility(Actor target, float radius, Func<Vector3, Vector3, float, float> ray)
    {
        var eye = new Vector3(target.PosRot.X, target.PosRot.Y + EyeHeight, target.PosRot.Z);
        var age = _nowMs - _visAtMs;
        var same = _vis != null && _visTarget == target.InstanceID;
        var moved = !same || (eye - _visEye).LengthSquared() > 0.25f || Math.Abs(radius - _visRadius) > 0.25f;
        if (same && (!moved && age < VisMaxAgeMs || age < VisRecomputeMinMs))
            return _vis!;
        _vis = BuildVisibility(eye, radius, ray);
        _visEye = eye;
        _visRadius = radius;
        _visAtMs = _nowMs;
        _visTarget = target.InstanceID;
        return _vis;
    }

    // 拿不到碰撞模組＝當作沒被擋（退成只看距離）；與 ActionManagerEx 視線判斷同一支射線函式、同樣的過濾旗標。
    private static unsafe float NativeRayClearDistance(Vector3 origin, Vector3 dir, float maxDist)
    {
        var fwk = Framework.Instance();
        var collision = fwk != null ? fwk->BGCollisionModule : null;
        if (collision == null)
            return maxDist;
        RaycastHit hit;
        var flags = stackalloc int[] { 0x4000, 0, 0x4000, 0 };
        if (!collision->RaycastMaterialFilter(&hit, &origin, &dir, maxDist, 1, flags))
            return maxDist;
        return Math.Min(maxDist, (hit.Point - origin).Length());
    }

    private static void SetEval(Lease lease, State state)
    {
        _evalSeq = lease.Seq;
        _evalState = state;
        _lastEvalMs = _nowMs;
        if (lease.Seq == _active?.Seq && _frameState != state)
        {
            _frameState = state;
            Publish();
        }
    }

    private static void Apply(Command c, long nowMs, Action<string>? log)
    {
        var idx = _leases.FindIndex(l => l.Owner == c.Owner);
        if (c.Release)
        {
            if (idx >= 0)
                End(idx, "對方釋放", nowMs, log);
            return;
        }
        var expires = nowMs + (long)(c.Seconds * 1000f);
        if (idx >= 0 && _leases[idx].TargetId == c.TargetId)
        {
            _leases[idx] = _leases[idx] with { Range = c.Range, NeedLos = c.NeedLos, ExpiresAtMs = expires };
            if (_active?.Owner == c.Owner)
                _active = _leases[idx];
            return;
        }
        if (idx >= 0)
            End(idx, "換目標", nowMs, log);
        _leases.Add(new(c.Owner, c.TargetId, c.Range, c.NeedLos, expires, nowMs, ++_seq));
    }

    private static void End(int idx, string reason, long nowMs, Action<string>? log)
    {
        var l = _leases[idx];
        _leases.RemoveAt(idx);
        if (_active?.Owner != l.Owner)
            return;
        var sb = new System.Text.StringBuilder();
        for (var s = 1; s < _stateMs.Length; ++s)
            if (_stateMs[s] > 0)
                sb.Append($"、{Describe((State)s)} {_stateMs[s] / 1000d:f1} 秒");
        log?.Invoke($"[BMR IPC] {l.Owner} 的接近要求結束：{reason}；目標 {l.TargetId:X}，共 {(nowMs - l.StartMs) / 1000d:f1} 秒{sb}");
        _active = null;
        _frameState = State.None;
    }

    private static void LogStart(Lease l, bool aiEnabled, bool settingOn, Action<string>? log)
    {
        var why = !settingOn ? "；設定已關閉，不會移動" : !aiEnabled ? "；BMR AI 沒開，不會移動" : "";
        log?.Invoke($"[BMR IPC] {l.Owner} 要求帶到目標 {l.TargetId:X} 的 {l.Range:f1} 米內{(l.NeedLos ? "且看得到" : "")}（低權重 AI 走位目標，閃避與首領模組優先；讀條中不起步；對方不續約 {MaxSeconds:f0} 秒內失效）{why}");
    }

    private static void Publish()
    {
        var owner = _active?.Owner;
        var state = _active == null ? State.None : _frameState;
        string[] others = _leases.Count <= 1 && _active != null || _leases.Count == 0 ? [] : [.. _leases.Where(l => l.Seq != _active?.Seq).Select(l => l.Owner)];
        var cur = _published;
        if (cur.ActiveOwner == owner && cur.ActiveState == state && cur.OtherOwners.AsSpan().SequenceEqual(others))
            return;
        _published = new(owner, state, others);
    }

    public static string Describe(State s) => s switch
    {
        State.Approaching => "接近中",
        State.InPosition => "已到位",
        State.TargetUnavailable => "目標不在",
        State.SafetyFirst => "閃避優先",
        State.AIDisabled => "AI 沒開",
        State.PlayerCasting => "讀條中",
        State.SettingOff => "設定關閉",
        State.MovementBlocked => "走位被擋",
        State.Superseded => "讓給別的插件",
        _ => "無",
    };
}
