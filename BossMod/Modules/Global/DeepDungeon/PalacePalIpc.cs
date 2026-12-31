using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Ipc.Exceptions;

namespace BossMod.Global.DeepDungeon;

/// <summary>
/// 對 DeepDungeonLens／PalacePal 的唯讀 IPC 包裝：拿它們累積的陷阱與埋藏寶藏座標，補充 BMR 內建的那份表。
/// 先問 DeepDungeonLens，問不到才問 PalacePal；<b>一次查詢的資料只來自同一個來源</b>，不混用。
/// 每次呼叫都即時探測、失敗一律回 null，<b>不快取「可用」狀態</b>（使用者中途裝上／停用都要能反應），呼叫端自己節流。
/// </summary>
/// <remarks>
/// 🔴 <b>紅線</b>：唯讀，不回寫任何東西。端點名稱與型別是雙方逐字約定的合約，不可以自己改名。
/// <para>
/// ⚠️ <b>資料庫座標是「這個區域曾經出現過」的聯集，不是「這一層現在有」</b>（一個 territory 含 10 層，同 <see cref="GeneratedTrapData"/>）。
/// 陷阱照這個語意用是對的；<b>寶藏不能當成「這一層有」</b>（見 <see cref="GetHoards"/>）。
/// </para>
/// </remarks>
static class PalacePalIpc
{
    /// <summary>位置資料庫那組端點的合約版本：回別的值就不用那個來源，寧可退回內建表。</summary>
    public const int SupportedApiVersion = 1;

    /// <summary>
    /// 「現在真的看得到什麼」那組端點的版本線，判 <c>&gt;=</c>：對方新能力一律開新端點名，提高版本不代表既有語意變了。
    /// 🔴 <see cref="SupportedApiVersion"/> 的 <c>==</c> 是已經出貨的合約，不要跟著改。
    /// </summary>
    public const int SupportedVisibleApiVersion = 1;

    /// <summary>「我方確認資料庫」那組端點的版本線，判 <c>&gt;=</c>。</summary>
    public const int SupportedOwnConfirmedApiVersion = 1;

    /// <summary>
    /// 同一個來源的一次查詢。<c>Spots</c>＝位置資料庫；<c>OwnConfirmed</c>＝本機親眼確認過的點，跨趟累積：
    /// null＝這個來源沒有這組端點（舊版），空清單＝有端點、這區還沒有確認點。
    /// </summary>
    public sealed record class SpotData(string Source, List<Vector3> Spots, List<Vector3>? OwnConfirmed);

    private sealed class Source(string name, string apiVersion, string traps, string hoards,
        string visibleApiVersion, string visibleHoards, string visibleAge,
        string ownApiVersion, string ownTraps, string ownHoards)
    {
        public readonly string Name = name;
        public readonly Lazy<ICallGateSubscriber<int>> ApiVersion = Gate<int>(apiVersion);
        public readonly Lazy<ICallGateSubscriber<ushort, List<Vector3>>> Traps = Gate<ushort, List<Vector3>>(traps);
        public readonly Lazy<ICallGateSubscriber<ushort, List<Vector3>>> Hoards = Gate<ushort, List<Vector3>>(hoards);
        public readonly Lazy<ICallGateSubscriber<int>> VisibleApiVersion = Gate<int>(visibleApiVersion);
        public readonly Lazy<ICallGateSubscriber<ushort, List<Vector3>>> VisibleHoards = Gate<ushort, List<Vector3>>(visibleHoards);
        public readonly Lazy<ICallGateSubscriber<ushort, int>> VisibleAge = Gate<ushort, int>(visibleAge);
        public readonly Lazy<ICallGateSubscriber<int>> OwnApiVersion = Gate<int>(ownApiVersion);
        public readonly Lazy<ICallGateSubscriber<ushort, List<Vector3>>> OwnTraps = Gate<ushort, List<Vector3>>(ownTraps);
        public readonly Lazy<ICallGateSubscriber<ushort, List<Vector3>>> OwnHoards = Gate<ushort, List<Vector3>>(ownHoards);

        private static Lazy<ICallGateSubscriber<T>> Gate<T>(string endpoint) => new(() => Service.PluginInterface.GetIpcSubscriber<T>(endpoint));
        private static Lazy<ICallGateSubscriber<TArg, T>> Gate<TArg, T>(string endpoint) => new(() => Service.PluginInterface.GetIpcSubscriber<TArg, T>(endpoint));
    }

    // 順序＝優先順序。PalacePal 在線時 DeepDungeonLens 會取消註冊自己那 9 支，自然落到下一個。
    private static readonly Source[] _sources =
    [
        new("DeepDungeonLens",
            "DeepDungeonLens.Locations.ApiVersion", "DeepDungeonLens.Locations.GetTrapLocations", "DeepDungeonLens.Locations.GetHoardLocations",
            "DeepDungeonLens.Visible.ApiVersion", "DeepDungeonLens.Visible.GetHoardLocations", "DeepDungeonLens.Visible.GetLocationsAgeMillis",
            "DeepDungeonLens.OwnConfirmed.ApiVersion", "DeepDungeonLens.OwnConfirmed.GetTrapLocations", "DeepDungeonLens.OwnConfirmed.GetHoardLocations"),
        new("PalacePal",
            "PalacePal.ApiVersion", "PalacePal.GetTrapLocations", "PalacePal.GetHoardLocations",
            "PalacePal.VisibleLocationApiVersion", "PalacePal.GetVisibleHoardLocations", "PalacePal.GetVisibleLocationsAgeMillis",
            "PalacePal.OwnConfirmedApiVersion", "PalacePal.GetOwnConfirmedTrapLocations", "PalacePal.GetOwnConfirmedHoardLocations"),
    ];

    /// <summary>這個區域已知的陷阱座標；null＝兩個來源都拿不到（沒裝／版本不合／對方出錯）。</summary>
    public static SpotData? GetTraps(ushort territory) => Query(territory, static s => s.Traps, static s => s.OwnTraps);

    /// <summary>這個區域已知的埋藏寶藏座標；null＝拿不到。唯一呼叫端是使用者手動開的「嘗試踩可能的寶箱點」（開始那一刻取一次）。</summary>
    /// <remarks>
    /// 🔴 <b>不要接回小地圖常駐顯示</b>（使用者裁決移除）：①這份清單是整座深牢跨樓層的聯集，
    /// 攤到單層 25 格的小地圖上幾乎格格命中，等於零資訊的噪音；②來源插件本身就會畫自己的世界標記，BMR 再畫一份是雙份。
    /// 「嘗試踩可能的寶箱點」是使用者另外點名的：只在模式開著時畫出正在確認的點。
    /// </remarks>
    public static SpotData? GetHoards(ushort territory) => Query(territory, static s => s.Hoards, static s => s.OwnHoards);

    /// <summary>來源插件這一幀真的看得到的埋藏寶藏座標；<c>null</c>＝不知道（沒裝／舊版／快照太舊）。</summary>
    /// <remarks>
    /// 🔴 <c>null</c>＝不知道，空清單＝知道而且是 0 個，呼叫端不可以把兩者當成同一件事。
    /// 🔑 先問快照年齡再要座標：對方裝著但沒在深牢裡跑時端點照樣在，回的是殘影。
    /// </remarks>
    public static (string Source, List<Vector3> Hoards)? GetVisibleHoards(ushort territory, int maxAgeMillis)
    {
        foreach (var s in _sources)
        {
            if (Version(s, s.VisibleApiVersion) is >= SupportedVisibleApiVersion
                && Call(s, s.VisibleAge, territory, -1) is var age && age >= 0 && age <= maxAgeMillis
                && Call(s, s.VisibleHoards, territory, null) is { } hoards)
                return (s.Name, hoards);
        }
        return null;
    }

    // 🔴 先問版本再取資料，不是「取到東西就用」：同名端點可能回傳語意不同的座標清單，失敗形式是安靜地畫錯／閃錯地方。
    private static SpotData? Query(ushort territory, Func<Source, Lazy<ICallGateSubscriber<ushort, List<Vector3>>>> spots,
        Func<Source, Lazy<ICallGateSubscriber<ushort, List<Vector3>>>> own)
    {
        foreach (var s in _sources)
        {
            if (Version(s, s.ApiVersion) is SupportedApiVersion && Call(s, spots(s), territory, null) is { } list)
                return new(s.Name, list, Version(s, s.OwnApiVersion) is >= SupportedOwnConfirmedApiVersion ? Call(s, own(s), territory, null) : null);
        }
        return null;
    }

    // 沒裝／沒註冊是常態：先看 HasFunction，不靠擲例外得知。IpcError 只剩「剛好在中間卸載」，安靜回 null。
    private static int? Version(Source s, Lazy<ICallGateSubscriber<int>> gate)
    {
        try
        {
            return gate.Value.HasFunction ? gate.Value.InvokeFunc() : null;
        }
        catch (IpcError)
        {
            return null;
        }
        catch (Exception ex)
        {
            LogUnexpected(s, ex);
            return null;
        }
    }

    private static T Call<T>(Source s, Lazy<ICallGateSubscriber<ushort, T>> gate, ushort territory, T fallback)
    {
        try
        {
            return gate.Value.HasFunction ? gate.Value.InvokeFunc(territory) : fallback;
        }
        catch (IpcError)
        {
            return fallback;
        }
        catch (Exception ex)
        {
            LogUnexpected(s, ex);
            return fallback;
        }
    }

    private static void LogUnexpected(Source s, Exception ex)
        => Service.Logger.Information($"[DD pal] {s.Name} 的 IPC 擲出非 IPC 例外（已忽略，不影響 BMR）: {ex}");
}
