namespace BossMod.RealmReborn.Alliance.A22Glasya;

class A22GlasyaStates : StateMachineBuilder
{
    public A22GlasyaStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<Aura>()
            .ActivateOnEnter<VileUtterance>()
            .ActivateOnEnter<AstralPunch>()
            .ActivateOnEnter<BloodMoon>()
            .ActivateOnEnter<ClockworkWrights>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}
