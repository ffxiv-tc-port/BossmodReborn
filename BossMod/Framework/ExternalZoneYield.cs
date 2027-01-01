namespace BossMod;

// 其他插件經 IPC 要求「這個區域的移動與選怪由我負責」的租約表：每筆都會自己到期（上限 MaxSeconds），擁有者卸載時清掉。
// 生效時 BMR 不移動、不寫目標、不互動、不做衝刺閃避、不為閃避取消詠唱，深層迷宮模組也不建立；出招、減傷、雷達、提示照常。
// 執行緒：Yield／Release 可來自任何執行緒（鎖內以新陣列發布）；每幀判定與 Effective 只讀 volatile 欄位、不取鎖。
// 鎖內不做 I/O、不寫 log、不取 Dalamud 的插件清單（呼叫端在鎖外先拿好）。
public static class ExternalZoneYield
{
    public const float MaxSeconds = 15f;

    public readonly record struct Lease(string Owner, long ExpiresAtMs);

    private static readonly object _lock = new();
    private static volatile Lease[] _leases = [];
    private static volatile bool _effective;

    /// <summary>上一次 <see cref="UpdateFrame"/> 判定的結果（每幀快照）；所有輸出點與 IPC 唯讀端點都讀這個。</summary>
    public static bool Effective => _effective;

    public static bool HasLeases => _leases.Length != 0;

    /// <summary>同一擁有者重送＝取代（續期）。秒數夾到 <see cref="MaxSeconds"/>；非有限數、≤0、空擁有者、擁有者未載入一律拒收。</summary>
    public static bool Yield(string owner, float seconds, long nowMs, Func<bool> ownerIsLoaded)
    {
        if (string.IsNullOrWhiteSpace(owner) || !float.IsFinite(seconds) || seconds <= 0f)
            return false;
        var lease = new Lease(owner, nowMs + (long)(Math.Min(seconds, MaxSeconds) * 1000f));
        lock (_lock)
        {
            // ownerIsLoaded 在鎖內求值：與卸載清除互斥，不會留下沒人清的租約。
            if (!ownerIsLoaded())
                return false;
            _leases = [.. Array.FindAll(_leases, l => l.Owner != owner && l.ExpiresAtMs > nowMs), lease];
        }
        return true;
    }

    /// <summary>移除該擁有者的租約；有清到才 true。</summary>
    public static bool Release(string owner)
    {
        lock (_lock)
        {
            var old = _leases;
            var kept = Array.FindAll(old, l => l.Owner != owner);
            if (kept.Length == old.Length)
                return false;
            _leases = kept;
            return true;
        }
    }

    public static void Reset()
    {
        lock (_lock)
            _leases = [];
        _effective = false;
    }

    /// <summary>框架執行緒每幀呼叫一次，發布 <see cref="Effective"/>；<paramref name="owner"/>＝第一個未到期的擁有者。沒有任何租約時只讀一個欄位就返回。</summary>
    public static bool UpdateFrame(long nowMs, out string? owner)
    {
        owner = null;
        var leases = _leases;
        var expired = false;
        foreach (var l in leases)
        {
            if (l.ExpiresAtMs > nowMs)
                owner ??= l.Owner;
            else
                expired = true;
        }
        if (expired)
            lock (_lock)
                _leases = Array.FindAll(_leases, l => l.ExpiresAtMs > nowMs);
        return _effective = owner != null;
    }
}
