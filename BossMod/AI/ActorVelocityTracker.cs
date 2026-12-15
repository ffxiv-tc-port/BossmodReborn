namespace BossMod.AI;

// 隊伍成員（含聯盟、NPC 隊員）的移動速度估計：視窗內最舊的樣本到最新位置的位移／時間。
// 契約：只存 InstanceID、時間與座標，不留 Actor 參照；換區、時間倒退時整份清空；這一次 Update 沒出現的 id 移除。
// 其他玩家的位置是伺服器下發、頻率不固定 ⇒ 不用 PrevPosRot（只差一幀，太跳）。
public sealed class ActorVelocityTracker
{
    public const double Window = 0.5d, MinSpan = 0.2d, SampleInterval = 0.05d;
    public const float MaxSpeed = 15f; // 超過＝傳送或位置跳動，不當成速度
    private const int Capacity = 16; // 視窗 / 取樣間隔 + 餘裕

    private sealed class Track
    {
        public readonly DateTime[] Times = new DateTime[Capacity];
        public readonly WPos[] Positions = new WPos[Capacity];
        public int Head, Count;
        public DateTime LatestTime;
        public WPos Latest;
        public uint Frame;
    }

    private readonly Dictionary<ulong, Track> _tracks = [];
    private readonly List<ulong> _stale = [];
    private ushort _zone;
    private DateTime _lastUpdate;
    private uint _frame;

    public void Update(WorldState ws)
    {
        var now = ws.CurrentTime;
        BeginFrame(ws.CurrentZone, now);
        for (var i = 0; i < PartyState.MaxAllies; ++i)
            if (ws.Party[i] is { } a)
                Record(a.InstanceID, a.Position, now);
        EndFrame();
    }

    public void BeginFrame(ushort zone, DateTime now)
    {
        if (zone != _zone || now < _lastUpdate)
        {
            _tracks.Clear();
            _zone = zone;
        }
        _lastUpdate = now;
        ++_frame;
    }

    public void Record(ulong id, WPos pos, DateTime now)
    {
        if (!_tracks.TryGetValue(id, out var t))
            _tracks[id] = t = new();
        t.Frame = _frame;
        t.Latest = pos;
        t.LatestTime = now;
        if (t.Count > 0 && (now - t.Times[(t.Head + Capacity - 1) % Capacity]).TotalSeconds < SampleInterval)
            return;
        t.Times[t.Head] = now;
        t.Positions[t.Head] = pos;
        t.Head = (t.Head + 1) % Capacity;
        if (t.Count < Capacity)
            ++t.Count;
    }

    public void EndFrame()
    {
        _stale.Clear();
        foreach (var (id, t) in _tracks)
            if (t.Frame != _frame)
                _stale.Add(id);
        foreach (var id in _stale)
            _tracks.Remove(id);
    }

    /// <summary>false＝樣本跨度不足 <see cref="MinSpan"/>、已過時或速度不合理；呼叫端照舊用當下位置。</summary>
    public bool TryGetVelocity(ulong id, DateTime now, out WDir velocity)
    {
        velocity = default;
        if (!_tracks.TryGetValue(id, out var t) || (now - t.LatestTime).TotalSeconds > SampleInterval * 4d)
            return false;
        for (var k = t.Count; k > 0; --k)
        {
            var i = (t.Head + Capacity - k) % Capacity; // 由舊到新
            var span = (t.LatestTime - t.Times[i]).TotalSeconds;
            if (span > Window)
                continue;
            if (span < MinSpan)
                return false;
            var v = (t.Latest - t.Positions[i]) / (float)span;
            if (v.LengthSq() > MaxSpeed * MaxSpeed)
                return false;
            velocity = v;
            return true;
        }
        return false;
    }
}
