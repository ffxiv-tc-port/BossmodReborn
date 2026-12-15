namespace BossMod.QuestBattle.Heavensward.ClassJobQuests.MCH;

[ZoneModuleInfo(BossModuleInfo.Maturity.Contributed, 424)]
internal class SecuringTheLocks(WorldState ws) : QuestBattle(ws)
{
    private static readonly WPos Center = new(231.29f, 124.36f);
    // 共用一個實例：每個邊界實例只建一次尋路底圖，每幀 new 會每幀重建
    private static readonly ArenaBoundsCircle PathfindBounds = new(120f, 2f);

    public override void AddQuestAIHints(Actor player, AIHints hints)
    {
        hints.PathfindMapCenter = Center;
        hints.PathfindMapBounds = PathfindBounds;

        if (player.TargetID == 0)
        {
            var closest = hints.PotentialTargets.MinBy(p => p.Actor.DistanceToHitbox(player));
            if (closest != null)
                hints.GoalZones.Add(hints.GoalSingleTarget(closest.Actor, 25));
            else
                hints.GoalZones.Add(hints.GoalSingleTarget(Center, 5));
        }
    }
}

