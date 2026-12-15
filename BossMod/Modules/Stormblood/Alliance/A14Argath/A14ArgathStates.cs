namespace BossMod.Stormblood.Alliance.A14Argath;

sealed class A14ArgathStates : StateMachineBuilder
{
    public A14ArgathStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<Raidwides>()
            .ActivateOnEnter<CripplingBlow>()
            .ActivateOnEnter<CrushWeapon>()
            .ActivateOnEnter<Soulfix>()
            .ActivateOnEnter<Heartless>()
            .ActivateOnEnter<Unrelenting>()
            .ActivateOnEnter<SelfDetonate>()
            .ActivateOnEnter<ColdbloodIn>()
            .ActivateOnEnter<ColdbloodOut>()
            .ActivateOnEnter<GnawingDread>()
            .ActivateOnEnter<JudgmentBlade>()
            .ActivateOnEnter<Trepidation>()
            .ActivateOnEnter<ShadeTethers>()
            .ActivateOnEnter<Adds>()
            .ActivateOnEnter<CommandState>()
            .ActivateOnEnter<CommandFlee>()
            .ActivateOnEnter<CommandTurn>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}
