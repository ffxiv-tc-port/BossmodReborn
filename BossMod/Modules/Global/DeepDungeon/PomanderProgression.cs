namespace BossMod.Global.DeepDungeon;

// 本檔假設與契約：
// - 「深層推進策略」的純判斷，不碰遊戲狀態與 Dalamud，離線可測；呼叫端（AutoClear，框架執行緒）把當幀狀態抄成值交進來。
// - 與「拿滿 3 個時依時機用一個」並存：那條沒挑到東西時才問這裡，這裡只會讓魔陶器更早用，不會擋下那條。
// - 門檻是我方自訂的起始值（全部可在設定調），不是遊戲資料。

/// <summary>離終點還多遠。</summary>
public enum ProgressionStage : byte
{
    /// <summary>離終點還遠（或已經超過使用者設的終點）：本策略不提早用任何東西。</summary>
    Early,
    /// <summary>終點前「後段層數」以內。</summary>
    Late,
    /// <summary>終點前「最後階段層數」以內。</summary>
    Final,
}

/// <summary>本層的魔法效果壓力。</summary>
public enum FloorPressure : byte
{
    None,
    /// <summary>削弱類魔法效果或妖霧，其中一種。</summary>
    Single,
    /// <summary>削弱類與妖霧同時有，或禁止使用道具。</summary>
    Severe,
}

/// <summary>深層推進的可調門檻。</summary>
/// <param name="IntuitionCeiling">感知寶藏：存量撐得到本組剩下每個有怪層就用（預設關）。</param>
public readonly record struct ProgressionThresholds(int FinalFloors, int LateFloors, int LateMinStock, bool IntuitionCeiling = false);

/// <summary>本層、本次判斷用的推進狀態；全部是呼叫端算好的值。</summary>
/// <param name="NormalFloorsLeft">本層起到終點（含）不是首領層的層數。</param>
/// <param name="NormalFloorsAfter">下一層起到終點（含）不是首領層的層數。</param>
/// <param name="NextFloorIsBoss">下一層是首領層，或下一層已超過終點。</param>
/// <param name="NormalFloorsLeftInSet">本層起到本組（十層一組）首領層前、且不超過終點的有怪層數。</param>
public readonly record struct ProgressionSituation(ProgressionStage Stage, FloorPressure Pressure, int NormalFloorsLeft, int NormalFloorsAfter, bool NextFloorIsBoss, int NormalFloorsLeftInSet = 0);

public static class PomanderProgressionRules
{
    public const int PotdLastFloor = 200;
    public const int HohLastFloor = 100;
    public const int EoLastFloor = 100;
    public const int PtLastFloor = 99;

    /// <summary>與 DeepDungeonState.IsBossFloor 同一條規則（朝聖者之路另有第 99 層）。</summary>
    public static bool IsBossFloor(int floor, bool pilgrims) => floor % 10 == 0 || pilgrims && floor == 99;

    /// <summary><paramref name="configured"/> ≤0 用深層迷宮本身的最後一層。</summary>
    public static int EndFloor(int configured, int dungeonLastFloor) => configured > 0 ? configured : dungeonLastFloor;

    /// <summary>含本層剩幾層到終點；超過終點回 0。</summary>
    public static int FloorsLeft(int floor, int endFloor) => floor <= 0 || floor > endFloor ? 0 : endFloor - floor + 1;

    public static ProgressionStage StageOf(int floor, int endFloor, in ProgressionThresholds t)
    {
        var left = FloorsLeft(floor, endFloor);
        if (left <= 0)
            return ProgressionStage.Early;
        if (left <= Math.Max(1, t.FinalFloors))
            return ProgressionStage.Final;
        return left <= Math.Max(t.FinalFloors, t.LateFloors) ? ProgressionStage.Late : ProgressionStage.Early;
    }

    /// <summary>[from, to] 之間不是首領層的層數；from&gt;to 回 0。</summary>
    public static int NormalFloorsBetween(int from, int to, bool pilgrims)
    {
        var n = 0;
        for (var f = Math.Max(1, from); f <= to; ++f)
            if (!IsBossFloor(f, pilgrims))
                ++n;
        return n;
    }

    /// <summary>削弱類＝失明、最大 HP 減少、傷害降低、能力封印、HP 自然恢復無效（台服 Status 表）。</summary>
    public static bool IsWeakeningEnchantment(uint statusId) => statusId is 1088 or 1089 or 1090 or 1092 or 1097;

    public static FloorPressure PressureOf(bool weakening, bool fog, bool itemBan)
        => itemBan || weakening && fog ? FloorPressure.Severe
        : weakening || fog ? FloorPressure.Single
        : FloorPressure.None;

    /// <summary>本組（十層一組）的最後一層＝首領層。</summary>
    public static int SetLastFloor(int floor) => floor <= 0 ? 0 : ((floor - 1) / 10 + 1) * 10;

    /// <summary>每層用一個也撐得到終點。</summary>
    public static bool StockLasts(int stock, int floorsNeeding) => stock > 0 && stock >= floorsNeeding;

    public static bool IsFloorClear(PomanderID p) => p is PomanderID.Frailty or PomanderID.Petrification or PomanderID.ProtoLethargy or PomanderID.ProtoStorms;
    private static bool IsFlight(PomanderID p) => p is PomanderID.Flight or PomanderID.ProtoFlight;
    private static bool IsIntuition(PomanderID p) => p is PomanderID.Intuition or PomanderID.ProtoIntuition;
    private static bool IsSelfBuff(PomanderID p) => p is PomanderID.Strength or PomanderID.Steel or PomanderID.ProtoStrength or PomanderID.ProtoSteel;

    /// <summary>不看時機，只看「推進狀態下值不值得現在用一個」。</summary>
    public static bool Wants(PomanderID p, int stock, in ProgressionSituation s, in ProgressionThresholds t)
    {
        if (stock <= 0)
            return false;
        var lateMin = Math.Max(1, t.LateMinStock);
        if (PomanderTimingRules.IsSerenity(p))
            return s.Pressure == FloorPressure.Severe
                || s.Pressure == FloorPressure.Single && (stock >= lateMin || StockLasts(stock, s.NormalFloorsLeft));
        if (IsFloorClear(p))
            return StockLasts(stock, s.NormalFloorsLeft) || s.Stage switch
            {
                ProgressionStage.Final => s.Pressure != FloorPressure.None,
                ProgressionStage.Late => s.Pressure == FloorPressure.Severe || stock >= lateMin,
                _ => false,
            };
        if (IsFlight(p))
            return !s.NextFloorIsBoss && s.NormalFloorsAfter > 0 && (StockLasts(stock, s.NormalFloorsAfter) || s.Stage switch
            {
                ProgressionStage.Final => true,
                ProgressionStage.Late => stock >= lateMin,
                _ => false,
            });
        if (IsSelfBuff(p))
            return s.Stage != ProgressionStage.Early;
        if (IsIntuition(p))
            return t.IntuitionCeiling && StockLasts(stock, s.NormalFloorsLeftInSet);
        return false;
    }

    /// <summary>
    /// 依槽位順序找第一個「使用者有勾、遊戲說可用、效果沒在生效、時機對、推進狀態下值得用」的魔陶器；不要求滿 3 個。
    /// </summary>
    /// <remarks>共同閘門與 <see cref="PomanderTimingRules.Pick"/> 相同（禁止使用道具時只剩魔法效果解除）。</remarks>
    public static PomanderID Pick(in PomanderTimingSituation timing, in ProgressionSituation s, in ProgressionThresholds t, ReadOnlySpan<PomanderSlotView> slots, ReadOnlySpan<bool> enabled)
    {
        foreach (ref readonly var slot in slots)
        {
            var p = slot.Id;
            if (p == PomanderID.None || slot.Count == 0 || !slot.Usable || slot.Active)
                continue;
            if ((uint)p >= (uint)enabled.Length || !enabled[(int)p])
                continue;
            if (timing.ItemPenalty && !PomanderTimingRules.IsSerenity(p))
                continue;
            if (PomanderTimingRules.TimingMet(p, timing) && Wants(p, slot.Count, s, t))
                return p;
        }
        return PomanderID.None;
    }
}

/// <summary>「不主動開高風險怪」的純判斷。威脅程度沿用 MonsterDex 的編號：1 容易、2 注意、3 危險、4 極度危險、-1 不知道。</summary>
public static class ThreatAvoidRules
{
    public const int Unknown = -1;

    /// <summary>不是因為威脅程度、而是在內建不主動開打名單裡（MonsterDex 沒有 5 這一級）。</summary>
    public const int Listed = 5;

    /// <summary>不知道、已經在打你、門檻不合理（&lt;2）一律不避開。</summary>
    public static bool ShouldSkip(int threat, int minLevel, bool alreadyEngaged)
        => !alreadyEngaged && threat >= 1 && minLevel >= 2 && threat >= minLevel;

    public static string Name(int threat) => threat switch
    {
        1 => "容易",
        2 => "注意",
        3 => "危險",
        4 => "極度危險",
        Listed => "不主動開打名單",
        _ => "不知道",
    };
}
