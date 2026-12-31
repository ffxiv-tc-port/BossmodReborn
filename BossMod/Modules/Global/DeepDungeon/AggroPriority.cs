namespace BossMod.Global.DeepDungeon;

// 本檔假設與契約：
// - 「仇恨中的優先序」純判斷，不碰遊戲狀態，離線可測；候選只會是呼叫端已濾好的「自己仇恨列表裡、射程內」的敵人。
// - 只有類別嚴格高於目前目標才換；剩餘 HP 只在多個較高類別候選之間比，本身不構成換目標的理由（避免打到一半跳來跳去）。

public static class AggroPriorityRules
{
    /// <summary>近戰／坦克的射程（量到雙方判定圈）；其餘職業 25。</summary>
    public const float MeleeRange = 3f;
    public const float RangedRange = 25f;

    /// <summary>候選比目前目標更該先打。</summary>
    public static bool Outranks(MobAggroPriority candidate, MobAggroPriority current) => candidate > current;

    /// <summary>候選之間：類別高者先，同類別剩餘 HP 低者先，再平手取 id 小者（穩定）。</summary>
    public static bool Better(MobAggroPriority rank, uint hp, ulong id, MobAggroPriority bestRank, uint bestHp, ulong bestId)
        => rank != bestRank ? rank > bestRank : hp != bestHp ? hp < bestHp : id < bestId;
}
