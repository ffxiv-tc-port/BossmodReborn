namespace BossMod.Stormblood.Alliance.A22Belias;

class A22BeliasStates : StateMachineBuilder
{
    public A22BeliasStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<TimeEruption>()
            .ActivateOnEnter<TimeBomb>()
            .ActivateOnEnter<Eruption>()
            .ActivateOnEnter<FireIV>()
            .ActivateOnEnter<PullApart>()
            .ActivateOnEnter<GigasTethers>()
            .ActivateOnEnter<Adds>()
            .ActivateOnEnter<Fire>()
            .ActivateOnEnter<CrimsonCyclone>()
            .ActivateOnEnter<CrimsonCycloneBounce>()
            .ActivateOnEnter<EruptionBait>()
            .ActivateOnEnter<TheHandOfTime>()
            .ActivateOnEnter<Hellfire>();
    }
}
