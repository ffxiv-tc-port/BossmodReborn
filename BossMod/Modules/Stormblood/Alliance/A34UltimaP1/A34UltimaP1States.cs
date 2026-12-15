namespace BossMod.Stormblood.Alliance.A34UltimaP1;

class A34UltimaP1States : StateMachineBuilder
{
    public A34UltimaP1States(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<HolyIVBait>()
            .ActivateOnEnter<HolyIVSpread>()
            .ActivateOnEnter<AuralightAOE>()
            .ActivateOnEnter<AuralightRect>()
            .ActivateOnEnter<GrandCross>()
            .ActivateOnEnter<TimeEruption>()
            .ActivateOnEnter<Eruption2>()
            .ActivateOnEnter<ControlTower2>()
            .ActivateOnEnter<Towerfall>()
            .ActivateOnEnter<ExtremeEdge1>()
            .ActivateOnEnter<ExtremeEdge2>()
            .ActivateOnEnter<CrushWeapon>()
            .ActivateOnEnter<Searchlight>()
            .ActivateOnEnter<HallowedBolt>()
            .ActivateOnEnter<Plummet>()
            .ActivateOnEnter<Hammerfall>()
            .ActivateOnEnter<PrevailingCurrent>()
            .ActivateOnEnter<UltimateIllusionArena>()
            .ActivateOnEnter<ArenaObstacles>()
            .ActivateOnEnter<DarkCannonade>()
            .ActivateOnEnter<ControlTower1>()
            .ActivateOnEnter<Adds>();
    }
}
