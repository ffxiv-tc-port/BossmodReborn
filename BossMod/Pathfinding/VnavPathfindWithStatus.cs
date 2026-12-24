using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Ipc.Exceptions;
using System.Threading;

namespace BossMod.Pathfinding;

/// <summary>vnavmesh <c>NavmeshManager.PathfindStatus</c> 的鏡像；數值與提供端逐一相同（提供端只增不改）。</summary>
public enum VnavPathStatus { Complete = 0, Partial = 1, WithinRange = 2, NoStartPoint = 3, NoEndPoint = 4, NotReady = 5, Cancelled = 6, Error = 7 }

/// <summary>
/// vnavmesh 帶狀態的地面尋路 <c>Nav.PathfindWithStatus</c>；不可用時回 <see langword="null"/>，由呼叫端走自己原本的 <c>Nav.Pathfind</c>。
/// </summary>
/// <remarks>
/// 結果契約（提供端）：Task 不 Faulted／Canceled；Complete 的路徑與 <c>Nav.Pathfind</c> 逐點相同（尾端補上的原終點也在）；
/// Partial／WithinRange 的路徑不含走不到的原終點；Cancelled＝呼叫端 token、別的插件 <c>Nav.PathfindCancelAll</c>、網格換代。
/// 任何執行緒可呼叫（狀態只用 Interlocked）。
/// </remarks>
public static class VnavPathfindWithStatus
{
    public const string Owner = "BossModReborn";
    private const long RetryIntervalMs = 60_000;

    // 型別與提供端 RegisterFunc("Nav.PathfindWithStatus", ...) 逐字一致；不一致＝IpcTypeMismatchError（下面照樣退回舊端點）。
    private static readonly Lazy<ICallGateSubscriber<Vector3, Vector3, bool, float, string, CancellationToken, Task<(List<Vector3> Path, int Status, long Epoch, float GapToTarget)>>> Sub =
        new(() => Service.PluginInterface.GetIpcSubscriber<Vector3, Vector3, bool, float, string, CancellationToken, Task<(List<Vector3> Path, int Status, long Epoch, float GapToTarget)>>("vnavmesh.Nav.PathfindWithStatus"));

    private static long _retryAt;
    private static int _fallbackLogged;
    private static long _unexpectedLoggedAt = long.MinValue / 2;

    public static Task<(List<Vector3> Path, int Status, long Epoch, float GapToTarget)>? TryStart(Vector3 from, Vector3 to, CancellationToken cancel)
    {
        if (Service.PluginInterface == null)
            return null;
        var now = Environment.TickCount64;
        if (now < Interlocked.Read(ref _retryAt))
            return null;
        try
        {
            return Sub.Value.InvokeFunc(from, to, false, 0f, Owner, cancel);
        }
        catch (IpcError ex)
        {
            // 每 60 秒重探一次：中途更新 vnavmesh 不必重開遊戲。
            Interlocked.Exchange(ref _retryAt, now + RetryIntervalMs);
            if (Interlocked.Exchange(ref _fallbackLogged, 1) == 0)
                Service.Logger.Information($"[vnav] vnavmesh 沒有帶狀態的尋路端點 Nav.PathfindWithStatus（沒裝、版本早於 7.30.0.19，或型別不符：{ex.GetType().Name}）⇒ 改用 Nav.Pathfind，每 60 秒重探一次");
            return null;
        }
        catch (Exception ex)
        {
            // 提供端處理常式自己擲的不是 IpcError：這次退回舊端點，不擋下一次。
            var last = Interlocked.Read(ref _unexpectedLoggedAt);
            if (now - last >= 10_000 && Interlocked.CompareExchange(ref _unexpectedLoggedAt, now, last) == last)
                Service.Logger.Information($"[vnav] vnavmesh.Nav.PathfindWithStatus 擲出非 IPC 例外（這次改用 Nav.Pathfind；每 10 秒最多記一次）: {ex}");
            return null;
        }
    }
}
