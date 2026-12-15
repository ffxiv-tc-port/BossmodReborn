namespace BossMod.Stormblood.Alliance.A35UltimaP2;

class A35UltimaP2States : StateMachineBuilder
{
    public A35UltimaP2States(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<Redemption>()
            .ActivateOnEnter<Auralight1>()
            .ActivateOnEnter<Auralight2>()
            .ActivateOnEnter<Bombardment>()
            .ActivateOnEnter<Embrace2>()
            .ActivateOnEnter<EmbraceTrap>()
            .ActivateOnEnter<RayOfLight>()
            .ActivateOnEnter<GrandCross>()
            .ActivateOnEnter<Holy>()
            .ActivateOnEnter<HolyIVBait>()
            .ActivateOnEnter<HolyIVSpread>()
            .ActivateOnEnter<Plummet>()
            .ActivateOnEnter<Cataclysm>()
            .ActivateOnEnter<FlareIV>()
            .ActivateOnEnter<Shockwave>()
            .ActivateOnEnter<CataclysmMaze>()
            .ActivateOnEnter<DamageFloor>()
            .ActivateOnEnter<BossHitbox>()
            .ActivateOnEnter<BombardmentDominions>()
            .ActivateOnEnter<DemiVirgoTowers>()
            .ActivateOnEnter<DemiVirgoTether>();
    }
}
