namespace BossMod.Global.DeepDungeon;

// 本檔假設與契約：
// - 純判斷，不碰遊戲狀態與 Dalamud，離線可測（探針直接編譯本檔＋PomanderTiming.cs＋DeepDungeonPotionAdvisor.cs＋PomanderID.cs）。
// - 比例一律是最大 HP 的比例（0..1），時間單位秒；呼叫端（AutoClear，框架執行緒）把當幀狀態抄成值交進來。
// - 節流、重試上限、手動暫停、組隊、變身與禁止道具守衛都在呼叫端。

/// <summary>扣「最大 HP 固定比例」、減傷無效的招式。</summary>
public static class KnownPercentHits
{
    /// <summary>死者宮殿 180 層首領的黃道隕石：錄影 7 發都是最大 HP 的 80.0%，開強化防禦、策動與否都一樣。</summary>
    public const uint EclipticMeteor = 7166;

    /// <returns>0＝不知道（不做補血計畫）。</returns>
    public static float FractionOf(uint aid) => aid switch
    {
        EclipticMeteor => 0.80f,
        _ => 0f,
    };

    /// <summary>減傷對它無效：預測減傷（PredictiveMitigation）不為它開任何團減或自身減傷。</summary>
    public static bool SkipForMitigation(uint aid) => FractionOf(aid) > 0;
}

/// <summary>首領層魔陶器的當幀狀態。</summary>
/// <param name="BossHPRatio">首領目前 HP 比例；&lt;0＝找不到首領。</param>
/// <param name="NextHitIn">最早一筆傷害預告還有幾秒；沒有＝<see cref="float.MaxValue"/>。</param>
public readonly record struct BossFloorPomanderSituation(bool BossFloor, bool InCombat, float BossHPRatio, int MinBossHPPercent, float NextHitIn);

/// <summary>強化自身／強化防禦這類「效果在玩家身上」的魔陶器，本次嘗試（同一隻首領實體）的狀態。</summary>
/// <param name="StatusKnown">已驗證效果對應的狀態 ID（死者宮殿）；false＝只能靠「本次嘗試用過沒」防重複。</param>
/// <param name="SecondsSinceOurUse">本次嘗試我們送出後經過的秒數；沒送過＝<see cref="float.MaxValue"/>。</param>
public readonly record struct SelfBuffState(bool Enabled, bool StatusKnown, bool StatusOn, float SecondsSinceOurUse);

public static class BossFloorPomanderRules
{
    /// <summary>使用魔陶器有 2.1 秒動作鎖：大招前這麼多秒內不按，免得卡住喝藥。</summary>
    public const float QuietBeforeHitSeconds = 12f;

    /// <summary>狀態確認得到時，送出後這麼久還沒看到效果才再送一次（效果晚約 1 秒才到）。</summary>
    public const float StatusRetrySeconds = 30f;

    /// <summary>只在「最後一層 − <paramref name="lastFloors"/>」之後的首領層用；<paramref name="lastFloors"/> ≤0 或不知道最後一層（≤0）＝每個首領層。</summary>
    public static bool FloorQualifies(int floor, int dungeonLastFloor, int lastFloors)
        => lastFloors <= 0 || dungeonLastFloor <= 0 || floor > dungeonLastFloor - lastFloors;

    /// <summary><see cref="FloorQualifies"/> 成立的第一層；每層都成立回 1。</summary>
    public static int FirstQualifyingFloor(int dungeonLastFloor, int lastFloors)
        => lastFloors <= 0 || dungeonLastFloor <= 0 ? 1 : Math.Max(1, dungeonLastFloor - lastFloors + 1);

    /// <summary>戰鬥外一律可以；戰鬥中要找得到首領、首領 HP 不低於門檻（爆發段不按）、近期沒有大招。</summary>
    public static bool WindowOk(in BossFloorPomanderSituation s)
        => s.BossFloor && (!s.InCombat || s.BossHPRatio >= 0 && s.BossHPRatio * 100f >= s.MinBossHPPercent && s.NextHitIn > QuietBeforeHitSeconds);

    public static bool SelfBuffWanted(in SelfBuffState b, in PomanderSlotView slot)
    {
        if (!b.Enabled || slot.Id == PomanderID.None || slot.Count == 0 || !slot.Usable || slot.Active || b.StatusOn)
            return false;
        if (b.SecondsSinceOurUse == float.MaxValue)
            return true;
        // 效果看不到的種類（天之御柱、正統優雷卡未驗）每次嘗試最多一個，免得每 3 秒用掉一個
        return b.StatusKnown && b.SecondsSinceOurUse >= StatusRetrySeconds;
    }

    /// <summary>順序：復生（重打的本錢）→ 強化自身（縮短戰鬥）→ 強化防禦。沒有就回 <see cref="PomanderID.None"/>。</summary>
    public static PomanderID Pick(in BossFloorPomanderSituation s, bool raisingEnabled, in PomanderSlotView raising,
        in SelfBuffState strength, in PomanderSlotView strengthSlot, in SelfBuffState steel, in PomanderSlotView steelSlot)
    {
        if (!WindowOk(s))
            return PomanderID.None;
        if (raisingEnabled && TacticalPomanderRules.RaisingWanted(raising))
            return raising.Id;
        if (SelfBuffWanted(strength, strengthSlot))
            return strengthSlot.Id;
        if (SelfBuffWanted(steel, steelSlot))
            return steelSlot.Id;
        return PomanderID.None;
    }
}

/// <summary>大招前補血的輸入；全部是呼叫端當幀算好的值。</summary>
public struct TopUpInput
{
    /// <summary>這一下扣最大 HP 的比例（<see cref="KnownPercentHits.FractionOf"/>）。</summary>
    public double Fraction;
    public double SecondsToHit;
    public double Margin;
    /// <summary>目前實際 HP（不含待生效）。</summary>
    public double CurrentHP;
    /// <summary>全部待生效傷害（≥0）；與 <see cref="DeferrableDamage"/> 同 <see cref="DeepDungeonPotionAdvisor.Snapshot"/> 的定義。</summary>
    public double PendingDamage;
    public double DeferrableDamage;
    public bool InCombat;
    public bool HotActive;
    public int HotTicksLeft;
    /// <summary>秘藥：同意、冷卻好、有貨、可用（沒變身、沒禁止道具）。</summary>
    public bool RegenAllowed;
    /// <summary>治療劑：冷卻好、有貨、可用。</summary>
    public bool HealAllowed;
    public double HealAmount;
}

public struct TopUpPlan
{
    public double Need;
    /// <summary>不再喝任何東西，到判定時的 HP。</summary>
    public double Projected;
    /// <summary>把現在能喝的都算進去（含正在等傷害打到才喝的治療劑）。</summary>
    public double Best;
    public bool DrinkRegen;
    public bool DrinkHeal;
    /// <summary>需要治療劑，但上一下的傷害還沒真的打到：等它打到再喝，免得溢補。</summary>
    public bool HealWaits;
    /// <summary>藥水全喝也到不了 <see cref="Need"/>。</summary>
    public bool Short;
}

public static class BigHitTopUp
{
    /// <summary>只規劃這麼多秒內的大招：再遠的，中間的自然回復與秘藥預估誤差太大。</summary>
    public const double LookaheadSeconds = 15.0;
    /// <summary>治療劑溢補容許量：超過就不喝（除非不喝會死）。</summary>
    public const double HealOverflowTolerance = 0.05;

    /// <summary>新喝的秘藥在 <paramref name="seconds"/> 內會跳幾次（第一跳約 1.5 秒後、之後每 3 秒）。</summary>
    public static int FreshHotTicksWithin(double seconds)
        => seconds < 1.5 ? 0 : Math.Min(DeepDungeonPotionAdvisor.HotTicksTotal, (int)Math.Floor((seconds - 1.5) / DeepDungeonPotionAdvisor.HotTickInterval) + 1);

    /// <summary>身上那份秘藥在 <paramref name="seconds"/> 內保守會跳幾次（下一跳時間不明，當作剛跳完）。</summary>
    public static int RunningHotTicksWithin(double seconds, int ticksLeft)
        => seconds <= 0 ? 0 : Math.Min(ticksLeft, (int)Math.Floor(seconds / DeepDungeonPotionAdvisor.HotTickInterval));

    /// <summary>不喝任何東西時，判定那一刻的 HP；只算待生效傷害、自然回復、身上秘藥（不算普攻等其他傷害，邊際就是留給它們的）。</summary>
    public static double ProjectWithoutPotions(in TopUpInput i)
    {
        var t = Math.Max(0, i.SecondsToHit);
        var natural = (i.InCombat ? DeepDungeonPotionAdvisor.RegenPerSecInCombat : DeepDungeonPotionAdvisor.RegenPerSecOutOfCombat) * t;
        var hot = i.HotActive ? RunningHotTicksWithin(t, i.HotTicksLeft) * DeepDungeonPotionAdvisor.HotTickFraction : 0;
        return Math.Min(1.0, i.CurrentHP - i.PendingDamage + natural + hot);
    }

    public static bool InRange(in TopUpInput i) => i.Fraction > 0 && i.SecondsToHit >= 0 && i.SecondsToHit <= LookaheadSeconds;

    /// <summary>不看藥水狀態也知道「不必補」的快速判斷：給呼叫端決定要不要去翻背包。</summary>
    public static bool BelowNeed(in TopUpInput i) => InRange(i) && ProjectWithoutPotions(i) < i.Fraction + i.Margin;

    public static TopUpPlan Plan(in TopUpInput i)
    {
        var plan = new TopUpPlan { Need = i.Fraction + i.Margin };
        if (!InRange(i))
        {
            plan.Projected = plan.Best = 1;
            return plan;
        }
        var baseHP = ProjectWithoutPotions(i);
        plan.Projected = plan.Best = baseHP;
        if (baseHP >= plan.Need)
            return plan;

        // 秘藥身上還有就不重喝：重喝只重算持續時間，不會跳得比較快
        var afterRegen = baseHP;
        if (i.RegenAllowed && !i.HotActive)
        {
            plan.DrinkRegen = true;
            afterRegen = Math.Min(1.0, baseHP + FreshHotTicksWithin(i.SecondsToHit) * DeepDungeonPotionAdvisor.HotTickFraction);
        }
        plan.Best = afterRegen;
        if (afterRegen >= plan.Need || !i.HealAllowed)
        {
            plan.Short = plan.Best < plan.Need;
            return plan;
        }

        plan.Best = Math.Min(1.0, afterRegen + i.HealAmount);
        // 上一下打得到但打不死、HP 還沒掉：先喝＝藥先生效、傷害後到，幾乎全溢補
        var pendingSurvivable = i.DeferrableDamage > 0 && i.CurrentHP - i.PendingDamage > 0;
        var wouldDie = afterRegen <= i.Fraction;
        var fits = i.CurrentHP + i.HealAmount <= 1.0 + HealOverflowTolerance;
        if (pendingSurvivable)
            plan.HealWaits = true;
        else if (fits || wouldDie)
            plan.DrinkHeal = true;
        plan.Short = plan.Best < plan.Need;
        return plan;
    }
}
