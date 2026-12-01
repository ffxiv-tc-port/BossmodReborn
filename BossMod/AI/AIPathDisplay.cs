namespace BossMod.AI;

/// <summary>AI 自動走位要不要畫進「閃避移動路徑」疊加層。純函式、不碰遊戲狀態，也不參與任何移動決策。</summary>
/// <remarks>本檔不得引用其他型別：離線探針把這一個檔單獨編譯成突變體。</remarks>
internal static class AIPathDisplay
{
    public enum Kind { None, Preview, Moving }

    /// <param name="hasDestination">AI 這一次的尋路有沒有目的地。</param>
    /// <param name="yielded">移動讓給預設集的自動移動模組（那邊自己畫）。</param>
    /// <param name="deliberateStop">凝視／Pyretic 刻意停步。</param>
    /// <param name="moving">AI 這一幀有交出移動目標。</param>
    /// <param name="previewAllowed">沒交出目標的原因是「還在等動身」（移動決策延遲／移動急迫度緩衝），不是別的限制。</param>
    /// <param name="leewaySeconds">尋路餘裕；腳下與整條路都安全時是 <c>float.MaxValue</c>（＝沒有要閃的危險）。</param>
    public static Kind Classify(bool hasDestination, bool yielded, bool deliberateStop, bool moving, bool previewAllowed, float leewaySeconds)
    {
        if (!hasDestination || yielded || deliberateStop)
            return Kind.None;
        // 寫成 `<` 而不是 `!=`：NaN 也落到「不畫」
        if (!(leewaySeconds < float.MaxValue))
            return Kind.None;
        if (moving)
            return Kind.Moving;
        return previewAllowed ? Kind.Preview : Kind.None;
    }

    /// <summary>與自動移動模組同一條換色規則（嚴格小於）。</summary>
    public static bool IsUrgent(float leewaySeconds, float urgentLeewaySeconds) => leewaySeconds < urgentLeewaySeconds;
}
