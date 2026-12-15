namespace BossMod.Stormblood.Alliance.A12Hashmal;

sealed class A12HashmalStates : StateMachineBuilder
{
    public A12HashmalStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<Raidwides>()
            .ActivateOnEnter<Sanction>()
            .ActivateOnEnter<RockCutter>()
            .ActivateOnEnter<RockCutterHint>()
            .ActivateOnEnter<JaggedEdge>()
            .ActivateOnEnter<ControlTower>()
            .ActivateOnEnter<CommandTower>()
            .ActivateOnEnter<EarthShaker>()
            .ActivateOnEnter<Towerfall>()
            .ActivateOnEnter<TowerfallControl>()
            .ActivateOnEnter<Hammerfall>()
            .ActivateOnEnter<ExtremeEdge>()
            .ActivateOnEnter<FallingBoulder>()
            .ActivateOnEnter<FallingRock>()
            .ActivateOnEnter<TowerObstacles>()
            .ActivateOnEnter<Adds>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}
