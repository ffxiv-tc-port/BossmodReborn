namespace BossMod.RealmReborn.Alliance.A32FiveheadedDragon;

class A32FiveheadedDragonStates : StateMachineBuilder
{
    public A32FiveheadedDragonStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<AutoAttackCleave>()
            .ActivateOnEnter<WhiteBreath>()
            .ActivateOnEnter<BreathOfFire>()
            .ActivateOnEnter<BreathOfLight>()
            .ActivateOnEnter<BreathOfPoison>()
            .ActivateOnEnter<BreathOfIce>()
            .ActivateOnEnter<BreathOfThunder>()
            .ActivateOnEnter<Radiance>()
            .ActivateOnEnter<HeatWave>()
            .ActivateOnEnter<Discordance>()
            .ActivateOnEnter<Fermata>()
            .ActivateOnEnter<Heads>()
            .ActivateOnEnter<Prominence>()
            .ActivateOnEnter<Slimes>()
            .ActivateOnEnter<IceFloor>()
            .ActivateOnEnter<HeatWavePyretic>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}
