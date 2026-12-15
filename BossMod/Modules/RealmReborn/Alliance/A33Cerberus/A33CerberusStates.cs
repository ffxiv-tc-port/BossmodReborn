namespace BossMod.RealmReborn.Alliance.A33Cerberus;

class A33CerberusStates : StateMachineBuilder
{
    public A33CerberusStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<PredatorClaws>()
            .ActivateOnEnter<TailBlow>()
            .ActivateOnEnter<Slabber>()
            .ActivateOnEnter<Mini>()
            .ActivateOnEnter<SulphurousBreath1>()
            .ActivateOnEnter<SulphurousBreath2>()
            .ActivateOnEnter<LightningBolt2>()
            .ActivateOnEnter<HoundOutOfHell>()
            .ActivateOnEnter<Ululation>()
            .ActivateOnEnter<LightningBolt1>()
            .ActivateOnEnter<SlabberVoidzone>()
            .ActivateOnEnter<HexEye>()
            .ActivateOnEnter<BellyArena>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}
