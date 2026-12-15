namespace BossMod.QuestBattle.Heavensward.ClassJobQuests.DRK;

[ZoneModuleInfo(BossModuleInfo.Maturity.Contributed, 272)]
internal class OurCompromise(WorldState ws) : QuestBattle(ws)
{
    // 共用一個實例：每個邊界實例只建一次尋路底圖，每幀 new 會每幀重建
    private static readonly ArenaBoundsCircle PathfindBounds = new(19.5f);

    public override void AddQuestAIHints(Actor player, AIHints hints)
    {
        hints.PathfindMapBounds = PathfindBounds;
        hints.PathfindMapCenter = new(-615.237f, -471.459f);

        hints.PrioritizeAll();

        foreach (var v in hints.PotentialTargets)
            if (v.Actor.OID == 0x1C80)
                hints.ActionsToExecute.Push(ActionID.MakeSpell(BossMod.DRK.AID.Souleater), v.Actor, ActionQueue.Priority.VeryHigh);
    }
}
