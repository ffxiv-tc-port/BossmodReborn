namespace BossMod;

// 禁打目標（AI 優先度 PriorityForbidden）擋下出招、取消詠唱的診斷：每分鐘彙總一行 Information（沒發生就不印）。
// 契約：只在主執行緒（Draw 回呼）呼叫；只記錄，不改任何判定；出錯只少一段說明。
public static class ForbiddenTargetLog
{
    public const int NormalHeld = 0, EmergencyHeld = 1, EmergencyForced = 2, CastCancelled = 3;
    private const double DetailRefreshSeconds = 30d;

    private static readonly string[] _kindText = ["一般模式不放", "連送升的緊急模式不放（要強制放出請按住逃生鍵）", "逃生鍵按著、緊急模式照常放出", "詠唱中目標變禁打、取消詠唱"];
    private static readonly MinuteLogDigest _digest = new("[禁打目標][每分鐘彙總]",
        ["一般模式不放（逐幀）", "緊急模式不放（逐幀）", "逃生鍵按著放出（逐幀）", "取消詠唱"],
        [-1, -1, -1, 0], ["取消詠唱最短間隔"]);

    private static (int kind, ActionID action, ulong target) _lastKey;
    private static DateTime _lastDetail;

    public static void Record(int kind, ActionID action, Actor? target, DateTime now)
    {
        // 說明字串只在對象換了或隔一段時間才組，逐幀擋下時不配置
        string? detail = null;
        var key = (kind, action, target?.InstanceID ?? 0);
        if (key != _lastKey || (now - _lastDetail).TotalSeconds >= DetailRefreshSeconds)
        {
            _lastKey = key;
            _lastDetail = now;
            string name;
            try
            {
                name = action.Name();
            }
            catch (Exception)
            {
                name = "?"; // 查不到名稱只少名稱，ID 照印
            }
            detail = $"最近一次：{_kindText[kind]}「{name}」（{action.Type} {action.ID}）@ {target?.Name ?? "（無目標）"} [{target?.InstanceID ?? 0:X}]";
        }
        _digest.Record(kind, now, detail);
    }

    public static void Tick(DateTime now) => _digest.Tick(now);
}
