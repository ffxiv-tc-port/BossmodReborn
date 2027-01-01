namespace BossMod.Global.DeepDungeon;

// 本檔假設與契約：
// - 「剩餘時間不夠時花魔陶器趕路」的純判斷，不碰遊戲狀態，離線可測；節流、重試、手動暫停、組隊與變身判斷在呼叫端。
// - 不知道剩餘時間（NaN）＝不吃緊，什麼都不用。
// - 每層秒數是 DeepDungeonHelper 的估值，不是遊戲資料。

/// <summary>判斷當下的樓層狀態；全部是呼叫端當幀抄好的值。</summary>
public readonly record struct TimeBudgetSituation(
    bool BossFloor,
    bool NextFloorIsBoss,
    bool PassageActive,
    bool WalkingToPassage,
    bool ItemPenalty,
    bool FloorClearUsed,
    bool TransformUsed);

public static class TimeBudgetRules
{
    public const float NormalFloorSeconds = 150f;
    public const float BossFloorSeconds = 240f;
    /// <summary>朝聖者之路第 100 層只有結算，沒有首領。</summary>
    public const float SettlementSeconds = 45f;
    private const float MaxPlausibleSeconds = 7200f;

    /// <summary>進場後數秒內欄位是 0；不在合理範圍一律當作不知道（NaN）。</summary>
    public static float SecondsLeftOrUnknown(float raw) => float.IsFinite(raw) && raw is >= 1f and <= MaxPlausibleSeconds ? raw : float.NaN;

    /// <summary>本層到本組（十層一組）最後一層，含本層，預估需要的秒數。</summary>
    public static float BudgetSeconds(int floor, bool pilgrims)
    {
        var sum = 0f;
        if (floor <= 0)
            return sum;
        for (var f = floor; f <= PomanderProgressionRules.SetLastFloor(floor); ++f)
            sum += pilgrims && f == 100 ? SettlementSeconds
                : PomanderProgressionRules.IsBossFloor(f, pilgrims) ? BossFloorSeconds
                : NormalFloorSeconds;
        return sum;
    }

    public static bool IsTight(float secondsLeft, float budget) => secondsLeft <= budget;

    // 緩速只讓敵人變慢、不會讓這層更快清完，不算趕路
    public static bool IsFloorClear(PomanderID p) => p is PomanderID.Petrification or PomanderID.Frailty or PomanderID.ProtoStorms;
    public static bool IsTransform(PomanderID p) => p is PomanderID.Rage or PomanderID.ProtoDread;
    private static bool IsFlight(PomanderID p) => p is PomanderID.Flight or PomanderID.ProtoFlight;

    // 省時間多的先用
    private static ReadOnlySpan<PomanderID> Order => [
        PomanderID.ProtoStorms, PomanderID.Petrification, PomanderID.Frailty,
        PomanderID.Rage, PomanderID.ProtoDread,
        PomanderID.Strength, PomanderID.ProtoStrength,
        PomanderID.Sight, PomanderID.ProtoSight,
        PomanderID.Flight, PomanderID.ProtoFlight,
    ];

    /// <summary>時間吃緊時現在該用哪一個；首領層與禁止使用道具時不用。清層類與變身類每層各最多一個。</summary>
    /// <param name="enabled">索引＝<see cref="PomanderID"/>；越界視為沒勾。</param>
    public static PomanderID Pick(in TimeBudgetSituation s, ReadOnlySpan<PomanderSlotView> slots, ReadOnlySpan<bool> enabled)
    {
        if (s.BossFloor || s.ItemPenalty)
            return PomanderID.None;
        foreach (var p in Order)
        {
            if ((uint)p >= (uint)enabled.Length || !enabled[(int)p])
                continue;
            // 減少敵人作用在下一層；其餘作用在本層，傳送裝置開了就不必再花
            if (IsFlight(p) ? !s.WalkingToPassage || s.NextFloorIsBoss : s.PassageActive)
                continue;
            if (s.FloorClearUsed && IsFloorClear(p) || s.TransformUsed && IsTransform(p))
                continue;
            foreach (ref readonly var slot in slots)
                if (slot.Id == p && slot.Count > 0 && slot.Usable && !slot.Active)
                    return p;
        }
        return PomanderID.None;
    }
}
