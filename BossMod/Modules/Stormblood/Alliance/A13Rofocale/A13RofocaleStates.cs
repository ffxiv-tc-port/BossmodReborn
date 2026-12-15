namespace BossMod.Stormblood.Alliance.A13Rofocale;

sealed class A13RofocaleStates : StateMachineBuilder
{
    public A13RofocaleStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<CrushHelm>()
            .ActivateOnEnter<Chariot>()
            .ActivateOnEnter<ChariotBait>()
            .ActivateOnEnter<ChariotRush>()
            .ActivateOnEnter<CryOfVictory>()
            .ActivateOnEnter<CrushWeapon>()
            .ActivateOnEnter<TrampleHint>()
            .ActivateOnEnter<Maverick>()
            .ActivateOnEnter<EmbracePlace>()
            .ActivateOnEnter<EmbraceTraps>()
            .ActivateOnEnter<DarkGeas>()
            .ActivateOnEnter<HeavenlySubjugation>()
            .ActivateOnEnter<PompAndCircumstance>()
            .ActivateOnEnter<Karma>()
            .ActivateOnEnter<UnholyDarkness>()
            .ActivateOnEnter<Adds>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}
