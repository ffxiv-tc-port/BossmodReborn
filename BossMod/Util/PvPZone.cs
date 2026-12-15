namespace BossMod;

/// <summary>目前區域是不是 PvP 區（TerritoryType.IsPvpZone，與 Dalamud ClientState.IsPvP 同一欄）。</summary>
/// <remarks>契約：按區域 ID 快取，換區才查表；只在框架執行緒呼叫。查不到列＝不是 PvP 區。</remarks>
public static class PvPZone
{
    private static ushort _zoneId = ushort.MaxValue;
    private static bool _pvp;

    public static bool Is(ushort zone)
    {
        if (zone != _zoneId)
        {
            _pvp = Service.LuminaRow<Lumina.Excel.Sheets.TerritoryType>(zone)?.IsPvpZone ?? false;
            _zoneId = zone;
        }
        return _pvp;
    }
}
