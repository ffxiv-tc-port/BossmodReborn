namespace BossMod.Shadowbringers.Alliance.A12Hobbes;

sealed class A12HobbesStates : StateMachineBuilder
{
    public A12HobbesStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<LaserResistanceTest>()
            .ActivateOnEnter<LaserResistanceTestRepeat>()
            .ActivateOnEnter<RingLaser>()
            .ActivateOnEnter<ShockingDischarge>()
            .ActivateOnEnter<VariableCombatTestCircle>()
            .ActivateOnEnter<VariableCombatTestDonut>()
            .ActivateOnEnter<Impact>()
            .ActivateOnEnter<VariableCombatTestCone>()
            .ActivateOnEnter<Collapse>()
            .ActivateOnEnter<FireResistanceTest>()
            .ActivateOnEnter<ElectromagneticPulse>()
            .ActivateOnEnter<OilWell>()
            .ActivateOnEnter<UnwillingCargo>()
            .ActivateOnEnter<UnwillingCargoRing>()
            .ActivateOnEnter<ConvenientSelfDestruction>()
            .ActivateOnEnter<ShortRangeMissile>()
            .ActivateOnEnter<LaserLineStack>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}
