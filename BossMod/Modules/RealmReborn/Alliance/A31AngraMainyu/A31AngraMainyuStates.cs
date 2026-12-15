namespace BossMod.RealmReborn.Alliance.A31AngraMainyu;

class A31AngraMainyuStates : StateMachineBuilder
{
    public A31AngraMainyuStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<DoubleVision>()
            .ActivateOnEnter<MortalGaze>()
            .ActivateOnEnter<Stare>()
            .ActivateOnEnter<Level100Flare>()
            .ActivateOnEnter<Level150Death>()
            .ActivateOnEnter<EyesOnMe>()
            .ActivateOnEnter<Brands>()
            .ActivateOnEnter<Roulette>()
            .ActivateOnEnter<DoomPads>()
            .ActivateOnEnter<Paralyze>()
            .ActivateOnEnter<Adds>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}
