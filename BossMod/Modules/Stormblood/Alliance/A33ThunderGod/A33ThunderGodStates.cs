namespace BossMod.Stormblood.Alliance.A33ThunderGod;

class A33ThunderGodStates : StateMachineBuilder
{
    public A33ThunderGodStates(BossModule module) : base(module)
    {
        // 打完時首領停在 1 點 HP 且不可選取，十幾秒後才消失、不會有死亡事件
        TrivialPhase()
            .ActivateOnEnter<HallowedBolt>()
            .ActivateOnEnter<CrushWeapon>()
            .ActivateOnEnter<Duskblade>()
            .ActivateOnEnter<HolySword>()
            .ActivateOnEnter<ColosseumArena>()
            .ActivateOnEnter<BalanceAsunder>()
            .ActivateOnEnter<HallowedBoltStack>()
            .ActivateOnEnter<Shadowblade>()
            .ActivateOnEnter<ShadowbladePuddles>()
            .ActivateOnEnter<EphemeralDivineRuination>()
            .ActivateOnEnter<CleansingStrike>()
            .ActivateOnEnter<CrushHelm>()
            .ActivateOnEnter<CrushAccessory>()
            .ActivateOnEnter<CrushArmor>()
            .ActivateOnEnter<Burst>()
            .ActivateOnEnter<Adds>()
            .Raw.Update = () => module.PrimaryActor.IsDeadOrDestroyed || module.PrimaryActor.HPMP.CurHP <= 1u && !module.PrimaryActor.IsTargetable;
    }
}
