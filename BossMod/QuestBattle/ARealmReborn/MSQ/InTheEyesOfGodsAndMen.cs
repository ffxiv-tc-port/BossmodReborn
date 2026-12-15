namespace BossMod.QuestBattle.ARealmReborn.MSQ;

[ZoneModuleInfo(BossModuleInfo.Maturity.Contributed, 343)]
internal class InTheEyesOfGodsAndMen(WorldState ws) : QuestBattle(ws)
{
    // 共用一個實例：每個邊界實例只建一次尋路底圖，每幀 new 會每幀重建
    private static readonly ArenaBoundsCircle PathfindBounds = new(60f, 1f);

    public override List<QuestObjective> DefineObjectives(WorldState ws) => [
        new QuestObjective(ws).WithInteract(0x1E8D67)
    ];

    public override void AddQuestAIHints(Actor player, AIHints hints)
    {
        hints.PathfindMapBounds = PathfindBounds;
        hints.PathfindMapCenter = player.Position;

        foreach (var h in hints.PotentialTargets)
            h.Priority = h.Actor.OID switch
            {
                0x6C9 => -1,
                0x6C4 => 1,
                _ => 0
            };
    }
}
