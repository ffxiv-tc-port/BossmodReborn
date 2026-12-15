namespace BossMod.RealmReborn.Dungeon.D20BrayfloxHard.D202MagitekVangobGIII;

public enum OID : uint
{
    Boss = 0xAE9, // R3.5
    IlluminatiGlider = 0xAEA, // R0.7
    IlluminatiSoldier = 0xAEB, // R0.7
    Helper = 0x1B2 // R0.5
}

public enum AID : uint
{
    AutoAttack = 872, // Boss->player, no cast, single-target
    AutoAttackAdd = 870, // IlluminatiGlider->player, no cast, single-target
    Career = 1918, // Boss->player, no cast, single-target
    BombToss = 1921, // IlluminatiGlider->location, 3.0s cast, range 6 circle
    NeedleBurst = 1924, // Boss->self, no cast, range 50 circle
    BarrelToss = 1926, // IlluminatiSoldier->location, no cast, range 1 circle
    CeruleumExplosion = 1927, // Helper->self, no cast, range 8 circle
    GliderRam = 1929, // IlluminatiGlider->self, no cast, range 2 circle
    CermetDrill = 1939, // Boss->self, no cast, range 6+R width 5 rect
    DrillCannons = 1940, // Boss->self, 2.0s cast, range 30+R width 5 rect
    Oversurge = 2177 // Boss->self, 5.0s cast, range 1+R circle
}

public enum IconID : uint
{
    Career = 1 // player->self
}

sealed class DrillCannons(BossModule module) : Components.SimpleAOEs(module, (uint)AID.DrillCannons, new AOEShapeRect(33.5f, 2.5f));
sealed class Oversurge(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Oversurge, 4.5f);
sealed class CermetDrill(BossModule module) : Components.Cleave(module, (uint)AID.CermetDrill, new AOEShapeRect(9.5f, 2.5f));
sealed class BombToss(BossModule module) : Components.SimpleAOEs(module, (uint)AID.BombToss, 6f);
sealed class IlluminatiGlider(BossModule module) : Components.Adds(module, (uint)OID.IlluminatiGlider, 1);

// 鑽頭砲之後接全體傷害；中間插了放電驚潮就不會來。
sealed class NeedleBurst(BossModule module) : Components.RaidwideInstant(module, (uint)AID.NeedleBurst, 4.4d)
{
    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        base.OnEventCast(caster, spell);
        if (spell.Action.ID == (uint)AID.DrillCannons)
            Activation = WorldState.FutureTime(Delay);
    }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.Oversurge)
            Activation = default;
    }

    public override void Update()
    {
        if (Activation != default && WorldState.CurrentTime > Activation.AddSeconds(1d))
            Activation = default;
    }
}

// 技能表是單體（沒有範圍）⇒ 只預告被點名的人會受傷，不畫衝撞路線。
sealed class Career(BossModule module) : Components.SingleTargetInstant(module, (uint)AID.Career, 6.5d, "Charge at the marked player")
{
    public override void OnEventIcon(Actor actor, uint iconID, ulong targetID)
    {
        if (iconID == (uint)IconID.Career)
            Targets.Add((Raid.FindSlot(actor.InstanceID), WorldState.FutureTime(Delay), actor.InstanceID));
    }

    public override void Update()
    {
        if (Targets.Count != 0)
            Targets.RemoveAll(t => t.activation.AddSeconds(2d) < WorldState.CurrentTime);
    }
}

// 丟在地上的大桶，放電驚潮結束時一起爆炸。
sealed class CeruleumExplosion(BossModule module) : Components.GenericAOEs(module, (uint)AID.CeruleumExplosion)
{
    private static readonly AOEShapeCircle _shape = new(8f);
    private readonly List<WPos> _barrels = [];
    private readonly List<AOEInstance> _aoes = [];

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID != (uint)AID.Oversurge)
            return;
        _aoes.Clear();
        var activation = Module.CastFinishAt(spell, 0.9d);
        var count = _barrels.Count;
        for (var i = 0; i < count; ++i)
            _aoes.Add(new(_shape, _barrels[i], default, activation));
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        switch (spell.Action.ID)
        {
            case (uint)AID.BarrelToss:
                _barrels.Add(spell.TargetXZ);
                break;
            case (uint)AID.CeruleumExplosion:
                ++NumCasts;
                _barrels.Clear();
                _aoes.Clear();
                break;
        }
    }

    public override void Update()
    {
        if (_aoes.Count != 0 && _aoes.Ref(0).Activation.AddSeconds(2d) < WorldState.CurrentTime)
        {
            _barrels.Clear();
            _aoes.Clear();
        }
    }
}

sealed class D202MagitekVangobGIIIStates : StateMachineBuilder
{
    public D202MagitekVangobGIIIStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<DrillCannons>()
            .ActivateOnEnter<Oversurge>()
            .ActivateOnEnter<CermetDrill>()
            .ActivateOnEnter<NeedleBurst>()
            .ActivateOnEnter<BombToss>()
            .ActivateOnEnter<Career>()
            .ActivateOnEnter<CeruleumExplosion>()
            .ActivateOnEnter<IlluminatiGlider>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}

// 沒有錄影：場地＝碰撞地板裡放得下的最大圓（比房間小，保守側）。
[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "LTS (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 20, NameID = 2549)]
public sealed class D202MagitekVangobGIII(WorldState ws, Actor primary) : BossModule(ws, primary, new(-8f, -162f), new ArenaBoundsCircle(19f));
