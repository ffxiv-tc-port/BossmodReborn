namespace BossMod.Stormblood.Alliance.A32Agrias;

class A32AgriasStates : StateMachineBuilder
{
    public A32AgriasStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<DivineLight>()
            .ActivateOnEnter<NorthswainsStrikeEphemeralKnight>()
            .ActivateOnEnter<CleansingFlameSpread>()
            .ActivateOnEnter<HallowedBolt>()
            .ActivateOnEnter<CleansingStrike>()
            .ActivateOnEnter<Adds>()
            .ActivateOnEnter<SwordTargets>()
            .ActivateOnEnter<BearerPillars>()
            .ActivateOnEnter<MortalBlow>()
            .ActivateOnEnter<HeavenlyJudgment>()
            .ActivateOnEnter<ThunderSlash>()
            .ActivateOnEnter<HolyShieldBlock>()
            .ActivateOnEnter<DivineRuination>();
    }
}
