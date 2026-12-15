namespace BossMod.Stormblood.Alliance.A24Yiazmat;

class A24YiazmatStates : StateMachineBuilder
{
    public A24YiazmatStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<RakeTB>()
            .ActivateOnEnter<RakeSpread>()
            .ActivateOnEnter<RakeLoc1>()
            .ActivateOnEnter<RakeLine>()
            .ActivateOnEnter<StoneBreath>()
            .ActivateOnEnter<WhiteBreath>()
            .ActivateOnEnter<GustFront>()
            .ActivateOnEnter<CycloneTornadoes>()
            .ActivateOnEnter<Raidwides>()
            .ActivateOnEnter<MagneticLysisPolarity>()
            .ActivateOnEnter<DeathStrike>()
            .ActivateOnEnter<AncientAero>()
            .ActivateOnEnter<WindAzerTether>()
            .ActivateOnEnter<Karma>()
            .ActivateOnEnter<UnholyDarkness>()
            .ActivateOnEnter<Adds>()
            .ActivateOnEnter<PullApart>();
    }
}
