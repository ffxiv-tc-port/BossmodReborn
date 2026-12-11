namespace BossMod.Heavensward.DeepDungeon.PalaceOfTheDead.DD180Dendainsonne;

// 純判斷、無相依：探針直接編譯本檔。
/// <summary>過 15% 前的停手窗：AI 不打首領，等爆發技能與藥水都好了再一口氣推過 15%。</summary>
/// <remarks>
/// 上限 16.5%＝停手前最後一發單發（狙擊彈約 2.3k）＋還在飛的普攻與砲塔合計約 0.6～1.1%；
/// 原本 15.8% 太窄，三次嘗試 16%→15% 都只花 0～3 秒，停手從沒生效。
/// </remarks>
public static class DD180BurstHold
{
    public const float Low = 0.15f;
    public const float High = 0.165f;

    public static bool Holds(float bossHPRatio) => bossHPRatio is > Low and < High;
}
