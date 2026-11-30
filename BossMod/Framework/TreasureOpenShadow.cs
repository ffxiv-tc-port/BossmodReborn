using System.Globalization;

namespace BossMod;

// 本檔假設與契約：
// - 影子比對「寶箱已開」兩種判法：舊＝開寶箱封包事件（EventOpenTreasure，深層迷宮自動探索靠它跳過開過的寶箱），
//   新＝遊戲物件的 Treasure.Flags 已開位元。只記紀錄、不改行為：不發 WorldState op、不寫 Actor 欄位。
// - 呼叫端傳值不傳指標，本類別不碰原生記憶體；只在框架執行緒用。
// - 任何例外都在這裡吞掉並永久停用（事件處理器擲出會讓同一事件後面的訂閱者收不到）。
internal sealed class TreasureOpenShadow(Action<string> sink)
{
    public const byte FlagOpened = 1; // FFXIVClientStructs Treasure.TreasureFlags.Opened
    public const long ToleranceMs = 3000; // 兩邊各自更新時間差在這之內不算不一致
    private const int LoggedCapacity = 256;

    private sealed class Entry
    {
        public uint Oid;
        public Vector3 Position;
        public bool SeenAsTreasure;
        public byte Flags, State, Kind;
        public long FlagOpenedAt = -1, PacketAt = -1;
        public bool Logged;
    }

    private readonly Dictionary<ulong, Entry> _chests = [];
    private readonly HashSet<ulong> _logged = [];
    private readonly Dictionary<ulong, byte> _verdicts = []; // 本區每個寶箱一筆：0＝都沒開、1＝都已開、2＝不一致（取最嚴重）
    private bool _disabled;

    public void Observe(ulong id, uint oid, Vector3 position, byte flags, byte state, byte kind, long nowMs)
    {
        if (_disabled)
            return;
        try
        {
            if (!_chests.TryGetValue(id, out var e))
                _chests[id] = e = new();
            e.Oid = oid;
            e.Position = position;
            e.SeenAsTreasure = true;
            e.Flags = flags;
            e.State = state;
            e.Kind = kind;
            if (e.FlagOpenedAt < 0 && (flags & FlagOpened) != 0)
                e.FlagOpenedAt = nowMs;
            if (e.Logged || (e.FlagOpenedAt >= 0) == (e.PacketAt >= 0))
                return;
            var since = e.FlagOpenedAt >= 0 ? e.FlagOpenedAt : e.PacketAt;
            if (nowMs - since > ToleranceMs)
                Report(id, e, $"只有一邊判已開、已持續 {nowMs - since} 毫秒");
        }
        catch (Exception ex)
        {
            Disable(ex);
        }
    }

    public void NotePacket(ulong id, long nowMs)
    {
        if (_disabled)
            return;
        try
        {
            if (!_chests.TryGetValue(id, out var e))
                _chests[id] = e = new();
            if (e.PacketAt < 0)
                e.PacketAt = nowMs;
        }
        catch (Exception ex)
        {
            Disable(ex);
        }
    }

    public void Remove(ulong id, long nowMs)
    {
        if (_disabled)
            return;
        try
        {
            if (_chests.Remove(id, out var e))
                Settle(id, e, nowMs, "寶箱消失時只有一邊判已開");
        }
        catch (Exception ex)
        {
            Disable(ex);
        }
    }

    // 換區前呼叫：結算還在的寶箱並寫一行本區統計（本區沒看到寶箱就不寫）。
    public void ZoneChanged(uint oldZone, long nowMs)
    {
        if (_disabled)
            return;
        try
        {
            foreach (var (id, e) in _chests)
                Settle(id, e, nowMs, "換區時只有一邊判已開");
            _chests.Clear();
            _logged.Clear();
            int unopened = 0, opened = 0, mismatch = 0;
            foreach (var v in _verdicts.Values)
            {
                if (v == 0) ++unopened;
                else if (v == 1) ++opened;
                else ++mismatch;
            }
            _verdicts.Clear();
            if (unopened + opened + mismatch > 0)
                sink(string.Create(CultureInfo.InvariantCulture, $"[TreasureShadow] 區域 {oldZone} 寶箱已開判斷比對（只記紀錄、不改行為）：共 {unopened + opened + mismatch} 個寶箱，兩邊都判已開 {opened}、兩邊都沒開 {unopened}、不一致 {mismatch}"));
        }
        catch (Exception ex)
        {
            Disable(ex);
        }
    }

    private void Settle(ulong id, Entry e, long nowMs, string why)
    {
        var flag = e.FlagOpenedAt >= 0;
        var packet = e.PacketAt >= 0;
        if (!e.Logged && flag != packet)
            Report(id, e, $"{why}（判已開那邊在 {nowMs - (flag ? e.FlagOpenedAt : e.PacketAt)} 毫秒前）");
        byte verdict = e.Logged ? (byte)2 : flag ? (byte)1 : (byte)0;
        if (!_verdicts.TryGetValue(id, out var prev) || prev < verdict)
            _verdicts[id] = verdict;
    }

    private void Report(ulong id, Entry e, string why)
    {
        e.Logged = true;
        if (_logged.Count >= LoggedCapacity)
            _logged.Clear();
        if (!_logged.Add(id))
            return;
        var oldSide = e.PacketAt >= 0 ? "已開" : "沒收到";
        var newSide = !e.SeenAsTreasure ? "讀不到（不是寶箱類型的物件）" : e.FlagOpenedAt >= 0 ? "已開" : "未開";
        var raw = e.SeenAsTreasure ? $"Flags=0x{e.Flags:X2} State={e.State} 種類={e.Kind}" : "Flags=?";
        var gap = e.PacketAt >= 0 && e.FlagOpenedAt >= 0 ? $"，兩邊相差 {e.FlagOpenedAt - e.PacketAt} 毫秒" : "";
        sink(string.Create(CultureInfo.InvariantCulture,
            $"[TreasureShadow] 寶箱已開判斷不一致（只記紀錄、不改行為）：DataId {e.Oid}（實體 {id:X8}）位置 ({e.Position.X:F1}, {e.Position.Y:F1}, {e.Position.Z:F1})；舊判法（開寶箱封包）={oldSide}，新判法（Treasure.Flags 已開位元）={newSide}；{raw}；{why}{gap}"));
    }

    private void Disable(Exception ex)
    {
        _disabled = true;
        _chests.Clear();
        try
        {
            sink($"[TreasureShadow] 寶箱已開影子比對出錯，本次載入停用（不影響任何功能）：{ex.GetType().Name}: {ex.Message}");
        }
        catch
        {
        }
    }
}
