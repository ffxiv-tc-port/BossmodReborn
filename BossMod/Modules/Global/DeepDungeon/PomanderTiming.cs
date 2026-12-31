namespace BossMod.Global.DeepDungeon;

// 本檔假設與契約：
// - 純判斷，不碰遊戲狀態與 Dalamud，離線可測；呼叫端（AutoClear，框架執行緒）負責把當幀狀態抄成值型別交進來。
// - 只決定「現在該不該用哪一個」，節流、重試上限、手動暫停、組隊判斷都在呼叫端。

/// <summary>魔陶器「拿滿 3 個時用一個」的時機分類。<see cref="None"/>＝不提供自動使用。</summary>
public enum PomanderTiming : byte
{
    None,
    /// <summary>非 BOSS 層、進層後的時段內。</summary>
    FloorStart,
    /// <summary>BOSS 層、進層後的時段內。</summary>
    BossFloorStart,
    /// <summary>自動前往傳送裝置已經開始走（效果作用在下一層；下一層是 BOSS 層時不用）。</summary>
    ApproachPassage,
    /// <summary>戰鬥外、本層還沒接過戰。</summary>
    BeforeFirstPull,
}

/// <summary>判斷當下的樓層狀態；全部是呼叫端當幀抄好的值。</summary>
public readonly record struct PomanderTimingSituation(
    bool BossFloor,
    bool InEntryWindow,
    bool WalkingToPassage,
    bool InCombat,
    bool EngagedThisFloor,
    bool HarmfulEnchantment,
    bool BeneficialEnchantment,
    bool ItemPenalty,
    bool NextFloorIsBoss = false);

/// <summary>一個魔陶器槽位的當幀內容。</summary>
public readonly record struct PomanderSlotView(PomanderID Id, byte Count, bool Usable, bool Active);

public static class PomanderTimingRules
{
    public const int FullStack = 3;

    // 形態變化、蠍尾獅化、基路伯化、改變敵人是保命或改變樓層的按鈕，刻意不給時機（＝永遠不自動）。
    public static PomanderTiming TimingOf(PomanderID p) => p switch
    {
        PomanderID.Lust => PomanderTiming.BossFloorStart,
        PomanderID.Safety or PomanderID.Sight or PomanderID.Intuition or PomanderID.Serenity
            or PomanderID.ProtoSafety or PomanderID.ProtoSight or PomanderID.ProtoIntuition or PomanderID.ProtoSerenity => PomanderTiming.FloorStart,
        PomanderID.Affluence or PomanderID.Flight or PomanderID.ProtoAffluence or PomanderID.ProtoFlight => PomanderTiming.ApproachPassage,
        PomanderID.Strength or PomanderID.Steel or PomanderID.Fortune
            or PomanderID.ProtoStrength or PomanderID.ProtoSteel or PomanderID.ProtoFortune
            or PomanderID.Frailty or PomanderID.Petrification or PomanderID.ProtoLethargy or PomanderID.ProtoStorms => PomanderTiming.BeforeFirstPull,
        _ => PomanderTiming.None,
    };

    public static bool IsSerenity(PomanderID p) => p is PomanderID.Serenity or PomanderID.ProtoSerenity;

    // 運氣上升只影響擊敗一般敵人掉的寶箱；清層類（弱化、石化、緩速、大漩渦）是為一般層的小怪用的：BOSS 層都不用。
    private static bool NotForBossFloor(PomanderID p) => p is PomanderID.Fortune or PomanderID.ProtoFortune
        || PomanderProgressionRules.IsFloorClear(p);

    /// <summary>樓層「魔法效果」在玩家身上的狀態（Status 1088～1097、1549），與 DeepDungeonFloorEffectUI 的順序一一對應。</summary>
    public static bool IsHarmfulEnchantment(uint statusId) => statusId is 1088 or 1089 or 1090 or 1092 or 1094 or 1095 or 1097 or 1549;

    /// <summary>加速、最大 HP 與 MP 提升：魔法效果解除會連這兩個一起消掉。</summary>
    public static bool IsBeneficialEnchantment(uint statusId) => statusId is 1091 or 1093;

    public static bool TimingMet(PomanderID p, in PomanderTimingSituation s) => TimingOf(p) switch
    {
        PomanderTiming.BossFloorStart => s.BossFloor && s.InEntryWindow,
        PomanderTiming.FloorStart => !s.BossFloor && s.InEntryWindow
            && (!IsSerenity(p) || s.HarmfulEnchantment && !s.BeneficialEnchantment),
        PomanderTiming.ApproachPassage => !s.BossFloor && !s.NextFloorIsBoss && s.WalkingToPassage,
        PomanderTiming.BeforeFirstPull => !s.InCombat && !s.EngagedThisFloor && !(s.BossFloor && NotForBossFloor(p)),
        _ => false,
    };

    /// <summary>
    /// 依槽位順序找第一個「已滿 3 個、使用者有勾、遊戲說可用、效果沒在生效、時機對」的魔陶器。
    /// </summary>
    /// <param name="enabled">索引＝<see cref="PomanderID"/>；越界視為沒勾。</param>
    /// <returns>沒有就回 <see cref="PomanderID.None"/>。</returns>
    /// <remarks>禁止使用道具時只剩魔法效果解除可用（它正是用來解這個的）。</remarks>
    public static PomanderID Pick(in PomanderTimingSituation s, ReadOnlySpan<PomanderSlotView> slots, ReadOnlySpan<bool> enabled)
    {
        foreach (ref readonly var slot in slots)
        {
            var p = slot.Id;
            if (p == PomanderID.None || slot.Count < FullStack || !slot.Usable || slot.Active)
                continue;
            if ((uint)p >= (uint)enabled.Length || !enabled[(int)p])
                continue;
            if (s.ItemPenalty && !IsSerenity(p))
                continue;
            if (TimingMet(p, s))
                return p;
        }
        return PomanderID.None;
    }
}

/// <summary>戰況魔陶器（被圍時用形態變化、復生保持生效）的純判斷；節流、重試、手動暫停、變身與禁止道具守衛都在呼叫端。</summary>
public static class TacticalPomanderRules
{
    /// <summary>形態變化的作用範圍：Action 6269 的 EffectRange 20、以自身為中心的圓（台服 EXD）。</summary>
    public const float WitchingRange = 20f;

    public static PomanderID WitchingFor(bool eurekaOrthos) => eurekaOrthos ? PomanderID.ProtoWitching : PomanderID.Witching;
    public static PomanderID RaisingFor(bool eurekaOrthos) => eurekaOrthos ? PomanderID.ProtoRaising : PomanderID.Raising;

    /// <summary>敵人的判定圈有沒有碰到以玩家為中心的形態變化範圍。</summary>
    public static bool InWitchingRange(float distanceToEnemyCenter, float enemyHitboxRadius) => distanceToEnemyCenter - enemyHitboxRadius <= WitchingRange;

    /// <summary>非 BOSS 層、交戰中、盯上玩家的敵人 ≥ <paramref name="minEnemies"/>、HP 低於 <paramref name="hpPercent"/>%（≤0＝不看血量）、手上有可用的形態變化。</summary>
    public static bool WitchingWanted(bool bossFloor, bool inCombat, int enemiesOnPlayer, int minEnemies, uint curHP, uint maxHP, int hpPercent, in PomanderSlotView witching)
        => !bossFloor && inCombat && minEnemies > 0 && enemiesOnPlayer >= minEnemies
            && (hpPercent <= 0 || maxHP > 0 && (long)curHP * 100 < (long)maxHP * hpPercent)
            && witching.Count > 0 && witching.Usable && !witching.Active;

    /// <summary>大漩渦（只有正統優雷卡）：非 BOSS 層、交戰中、仇恨列表裡的敵人 ≥ <paramref name="minEnemies"/>、有可用的存量。</summary>
    /// <remarks>效果作用於整層的敵人，所以不看距離。</remarks>
    public static bool StormsWanted(bool bossFloor, bool inCombat, int enemiesOnPlayer, int minEnemies, in PomanderSlotView storms)
        => !bossFloor && inCombat && minEnemies > 0 && enemiesOnPlayer >= minEnemies && storms.Count > 0 && storms.Usable && !storms.Active;

    /// <summary>有存量、遊戲說可用、身上還沒生效（生效後會保留到觸發，所以早用不浪費）。</summary>
    public static bool RaisingWanted(in PomanderSlotView raising) => raising.Count > 0 && raising.Usable && !raising.Active;
}

/// <summary>魔石／亞靈複製體「在特定時機用一個」的判斷（溢出騰位置那條在 AutoClear 本體）。</summary>
/// <remarks>槽位內容＝型別編號：天之御柱 1..4＝伊弗利特／泰坦／迦樓羅／奧汀；正統優雷卡 1..3＝烏內／多加／洋蔥騎士；0＝空。</remarks>
public static class MagiciteStageRules
{
    public const byte HohOdin = 4;
    public const byte EoUnei = 1, EoDoga = 2, EoOnion = 3;

    // 首領層召喚順序：烏內（補血）→ 洋蔥騎士 → 多加
    private static readonly byte[] BossDemicloneOrder = [EoUnei, EoOnion, EoDoga];

    public static int HeldCount(ReadOnlySpan<byte> magicite)
    {
        var n = 0;
        foreach (var k in magicite)
            if (k != 0)
                ++n;
        return n;
    }

    /// <summary>天之御柱最後階段的一般層：通道還沒開、本層還沒用過任何一顆。</summary>
    public static bool HohFloorClearWanted(bool finalStage, bool bossFloor, bool passageOpen, bool usedThisFloor)
        => finalStage && !bossFloor && !passageOpen && !usedThisFloor;

    /// <summary>第一個伊弗利特／泰坦／迦樓羅的槽位；奧汀不在這裡用（留給首領）。沒有回 null。</summary>
    public static int? PickHohFloorClear(ReadOnlySpan<byte> magicite)
    {
        for (var i = 0; i < magicite.Length; ++i)
            if (magicite[i] is >= 1 and < HohOdin)
                return i;
        return null;
    }

    /// <summary>正統優雷卡首領層、戰鬥中、首領還活著、本層還沒用過、場上沒有我方的複製體、身上沒有「禁止亞靈複製體」。</summary>
    /// <remarks>每層最多一個：刻意不在複製體消失後補叫，免得一場首領戰吃光三格。</remarks>
    public static bool BossDemicloneWanted(bool bossFloor, bool inCombat, bool bossAlive, bool usedThisFloor, bool friendlyPresent, bool forbidden)
        => bossFloor && inCombat && bossAlive && !usedThisFloor && !friendlyPresent && !forbidden;

    public static int? PickBossDemiclone(ReadOnlySpan<byte> magicite)
    {
        foreach (var want in BossDemicloneOrder)
            for (var i = 0; i < magicite.Length; ++i)
                if (magicite[i] == want)
                    return i;
        return null;
    }
}
