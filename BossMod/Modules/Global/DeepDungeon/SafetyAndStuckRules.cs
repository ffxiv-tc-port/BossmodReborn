namespace BossMod.Global.DeepDungeon;

// 咒印解除後整層不閃陷阱、站著找不到路時交給 vnavmesh 的判定。
// 契約：純函式，只讀參數；AutoClear 與離線探針共用同一份。
public abstract partial class AutoClear
{
    /// <summary>咒印解除只對收到訊息的那一層有效。</summary>
    /// <remarks>換層自然失效，不依賴換層重置路徑；樓層 0＝不在深宮＝無效。</remarks>
    public static bool SafetyActiveOn(byte safetyFloor, byte currentFloor) => currentFloor != 0 && safetyFloor == currentFloor;

    public enum StuckRerouteKind { None, WallPush, NoRoute }

    /// <summary>卡住時尋路至少要連續這麼久算不出目的地，才算 BMR 的地形圖把路擋死。</summary>
    public const double StuckNoRouteMinSeconds = 3d;

    /// <summary>找不到路而改道中：BMR 自己連續這麼久算得出目的地，就收回 vnavmesh。</summary>
    public const double StuckNoRouteHandBackSeconds = 1d;

    /// <summary>卡住偵測要放棄房間的那一刻，要不要先交給 vnavmesh。</summary>
    /// <remarks>契約：撞牆照舊只看 <paramref name="wallPushOn"/>；找不到路要開關開、尋路連續算不出 ≥ <see cref="StuckNoRouteMinSeconds"/>、
    /// 而且不是被繞怪形狀擋住（那種歸仇恨迴避的放寬／讓路處理）。都不成立＝照舊放棄。</remarks>
    public static StuckRerouteKind DecideStuckReroute(bool wallPushOn, bool wallPush, bool noRouteOn, double noDestinationSeconds, bool aggroInTheWay)
    {
        if (wallPushOn && wallPush)
            return StuckRerouteKind.WallPush;
        if (noRouteOn && !aggroInTheWay && noDestinationSeconds >= StuckNoRouteMinSeconds)
            return StuckRerouteKind.NoRoute;
        return StuckRerouteKind.None;
    }
}
