namespace BossMod.RealmReborn.Dungeon.D21HalataliHard.D213MumuepoTheBeholden;

public enum OID : uint
{
    Boss = 0xAA4, // R0.5
    Narasimha = 0xACC // R3.0
}

public enum AID : uint
{
    AutoAttack = 870, // Narasimha->player, no cast, single-target
    Fire = 966, // Boss->player, 1.0s cast, single-target
    Standstill = 2127, // Boss->self, 4.0s cast, binds players in place before Thal's Fury
    ThalsFury = 2128, // Boss->location, 12.0s cast, range 18 circle
    Fireball = 2130, // Narasimha->location, 2.5s cast, range 6 circle
    HeatBreath = 2131, // Narasimha->self, 2.0s cast, range 60+R 90-degree cone
    TailSmash = 2132, // Narasimha->self, 2.0s cast, range 12+R 90-degree cone
    DeadlyHold = 2133, // Narasimha->player, no cast, single-target
    WildCharge = 2134, // Narasimha->player, no cast, single-target
    FireII = 2175 // Boss->location, 2.5s cast, range 5 circle
}

public enum SID : uint
{
    AbsoluteBind = 434 // Boss->player
}

sealed class ThalsFury(BossModule module) : Components.SimpleAOEs(module, (uint)AID.ThalsFury, 18f);
sealed class Fireball(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Fireball, 6f);
sealed class HeatBreath(BossModule module) : Components.SimpleAOEs(module, (uint)AID.HeatBreath, new AOEShapeCone(63f, 45f.Degrees()));
sealed class TailSmash(BossModule module) : Components.SimpleAOEs(module, (uint)AID.TailSmash, new AOEShapeCone(15f, 45f.Degrees()));
sealed class FireII(BossModule module) : Components.SimpleAOEs(module, (uint)AID.FireII, 5f);

sealed class Standstill(BossModule module) : Components.CastHint(module, (uint)AID.Standstill, "Free bound players with the nail (Thal's Scepter)!")
{
    private BitMask _bound;

    public override void OnStatusGain(Actor actor, ActorStatus status)
    {
        if (status.ID == (uint)SID.AbsoluteBind && Raid.FindSlot(actor.InstanceID) is var slot && slot >= 0)
            _bound.Set(slot);
    }

    public override void OnStatusLose(Actor actor, ActorStatus status)
    {
        if (status.ID == (uint)SID.AbsoluteBind && Raid.FindSlot(actor.InstanceID) is var slot && slot >= 0)
            _bound.Clear(slot);
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (_bound.Any() && !_bound[slot])
            hints.Add(Loc.T("Free bound players with the nail (Thal's Scepter)!"));
    }
}

sealed class D213MumuepoTheBeholdenStates : StateMachineBuilder
{
    public D213MumuepoTheBeholdenStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<Standstill>()
            .ActivateOnEnter<ThalsFury>()
            .ActivateOnEnter<Fireball>()
            .ActivateOnEnter<HeatBreath>()
            .ActivateOnEnter<TailSmash>()
            .ActivateOnEnter<FireII>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>()
            .Raw.Update = () => module.PrimaryActor.IsDeadOrDestroyed && module.Enemies((uint)OID.Narasimha).TrueForAll(e => e.IsDeadOrDestroyed);
    }
}

// 沒有錄影：場地＝碰撞地板裡放得下的最大圓（比房間小，保守側）。兩隻都倒下才算打完（先後順序不固定）。
[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "The Combat Reborn Team (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 21, NameID = 2602)]
public sealed class D213MumuepoTheBeholden(WorldState ws, Actor primary) : BossModule(ws, primary, new(-257f, 18.5f), new ArenaBoundsCircle(23f))
{
    protected override void DrawEnemies(int pcSlot, Actor pc)
    {
        Arena.Actor(PrimaryActor);
        Arena.Actors(Enemies((uint)OID.Narasimha));
    }
}
