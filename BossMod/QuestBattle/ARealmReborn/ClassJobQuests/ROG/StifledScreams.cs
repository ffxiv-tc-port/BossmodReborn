namespace BossMod.QuestBattle.ARealmReborn.ClassJobQuests.ROG;

[ZoneModuleInfo(BossModuleInfo.Maturity.Contributed, 382)]
internal class StifledScreams(WorldState ws) : QuestBattle(ws)
{
    public override List<QuestObjective> DefineObjectives(WorldState ws) => [
        new QuestObjective(ws)
            .PauseForCombat(true)
            .WithConnection(new Vector3(306.04f, -36.06f, 318.09f))
            .WithConnection(new Vector3(323.55f, -35.95f, 314.95f))
            .WithInteract(0x1E9753)
            .CompleteOnCreated(0x1E9755),

        new QuestObjective(ws)
            .PauseForCombat(true)
            .WithConnection(new Vector3(323.16f, -31.90f, 268.45f))
            .WithInteract(0x1E9755)
            .CompleteOnCreated(0x1E9757),

        new QuestObjective(ws)
            .PauseForCombat(true)
            .WithConnection(new Vector3(328.5f, -25f, 251.88f))
            .WithInteract(0x1E9757)
            .CompleteOnDestroyed(0x1E9757),

        new QuestObjective(ws)
            .WithInteract(0x1E9758)
            .CompleteOnDestroyed(0x1E9758),

        new QuestObjective(ws)
            .Hints((player, hints) => hints.PrioritizeTargetsByOID(0xD47))
    ];

    public override void AddQuestAIHints(Actor player, AIHints hints)
    {
        if (!player.InCombat)
        {
            if (player.FindStatus(BossMod.NIN.SID.Hidden) == null)
                hints.ActionsToExecute.Push(ActionID.MakeSpell(BossMod.NIN.AID.Hide), player, ActionQueue.Priority.VeryLow);
            hints.ActionsToExecute.Push(ActionDefinitions.IDSprint, player, ActionQueue.Priority.VeryLow);
        }

        // 刻意不搬上游「目標被牆擋住視線就走過去」那段：它靠 Actor.Visibility（上游新增的視線追蹤），我方基底沒有
    }
}

