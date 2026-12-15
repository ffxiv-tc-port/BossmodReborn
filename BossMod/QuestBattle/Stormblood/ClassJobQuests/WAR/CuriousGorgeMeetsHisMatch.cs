namespace BossMod.QuestBattle.Stormblood.ClassJobQuests.WAR;

[ZoneModuleInfo(BossModuleInfo.Maturity.Contributed, 260)]
internal class CuriousGorgeMeetsHisMatch(WorldState ws) : QuestBattle(ws)
{
    // 共用一個實例：每個邊界實例只建一次尋路底圖，每幀 new 會每幀重建
    private static readonly ArenaBoundsSquare PathfindBounds = new(15.5f);

    public override List<QuestObjective> DefineObjectives(WorldState ws) => [
        new QuestObjective(ws).Hints((player, hints) => {
            hints.PathfindMapCenter = new(145, -15);
            hints.PathfindMapBounds = PathfindBounds;
        })
    ];
}

