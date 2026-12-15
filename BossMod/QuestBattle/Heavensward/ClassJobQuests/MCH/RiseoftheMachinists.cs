namespace BossMod.QuestBattle.Heavensward.ClassJobQuests.MCH;

[ZoneModuleInfo(BossModuleInfo.Maturity.Contributed, 426)]
internal class RiseOfTheMachinists(WorldState ws) : QuestBattle(ws)
{
    private static readonly Vector3 Center = new(-650.33f, 97.38f, -452.71f);
    // 共用一個實例：每個邊界實例只建一次尋路底圖，每幀 new 會每幀重建
    private static readonly ArenaBoundsCircle PathfindBounds = new(120f, 2f);

    public override List<QuestObjective> DefineObjectives(WorldState ws) => [
        new QuestObjective(ws)
            .With(obj => {
                Actor? tedal = null;
                obj.OnActorCreated += (act) => {
                    if (act.OID == 0x1158)
                        tedal ??= act;
                };

                obj.AddAIHints += (player, hints) => {
                    foreach(var h in hints.PotentialTargets)
                        if (h.Actor.TargetID == tedal?.InstanceID)
                            h.Priority = 5;
                };
            })
        ];

    public override void AddQuestAIHints(Actor player, AIHints hints)
    {
        hints.PathfindMapCenter = new(Center.X, Center.Z);
        hints.PathfindMapBounds = PathfindBounds;
    }
}

