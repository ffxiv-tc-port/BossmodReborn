namespace BossMod.Shadowbringers.Alliance.A13Engels;

class A13MarxEngelsStates : StateMachineBuilder
{
    public A13MarxEngelsStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<DemolishStructureArenaChange>()
            .ActivateOnEnter<SaturationBombingArenaChange>()
            .ActivateOnEnter<PrecisionGuidedMissile2>()
            .ActivateOnEnter<DiffuseLaser>()
            .ActivateOnEnter<LaserSight>()
            .ActivateOnEnter<IncendiaryBombingSpread>()
            .ActivateOnEnter<IncendiaryBombingFire>()
            .ActivateOnEnter<EnergyDispersal>()
            .ActivateOnEnter<Adds>()
            .ActivateOnEnter<Hands>()
            .ActivateOnEnter<GuidedMissile>()
            .ActivateOnEnter<BossVisualAOEs>()
            .ActivateOnEnter<ArmLaser>()
            .ActivateOnEnter<MarxThrust>()
            .ActivateOnEnter<WideAngleDiffuseLaser>()
            .ActivateOnEnter<MarxCrush>()
            .ActivateOnEnter<CrushingWheel>()
            .ActivateOnEnter<RadiateHeat>()
            .ActivateOnEnter<SurfaceMissile2>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}
