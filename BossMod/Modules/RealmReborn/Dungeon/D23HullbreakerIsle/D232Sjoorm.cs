namespace BossMod.RealmReborn.Dungeon.D23HullbreakerIsle.D232Sjoorm;

public enum OID : uint
{
    Boss = 0xBB2, // R3.0
    Nykk = 0xBB3, // R1.0
    Helper = 0x1B2, // R0.5
    Whirlpool = 0x1E94A1 // R0.5
}

public enum AID : uint
{
    AutoAttack = 870, // Boss->player, no cast, single-target
    Upwell = 2228, // Boss->self, 2.0s cast, range 40+R width 4 rect
    Spittle = 2229, // Boss->self, no cast, single-target
    SpittleSplatter = 2230, // Helper->location, 3.0s cast, range 8 circle
    Riptide = 2231, // Nykk->player, no cast, single-target
    WateryGrave = 2232, // Nykk->player, no cast, single-target
    WateryGraveBurst = 2233, // Nykk->self, no cast, range 50+R circle
    Waterwhirl = 2234, // Helper->location, no cast, range 4 circle
    SurfaceBreach = 2235, // Boss->self, no cast, range 8+R circle
    Whirlpool = 2236 // Whirlpool->self, no cast, range 65 circle, pulls everyone who is not in a bubble to the middle
}

public enum SID : uint
{
    WateryGrave = 486 // Nykk->player
}

sealed class Upwell(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Upwell, new AOEShapeRect(43f, 2f));
sealed class SpittleSplatter(BossModule module) : Components.SimpleAOEs(module, (uint)AID.SpittleSplatter, 8f);

// 關在水牢裡的人不會被大漩渦打到、也不會被吸走。
sealed class Whirlpool(BossModule module) : Components.GenericKnockback(module, (uint)AID.Whirlpool)
{
    private readonly Knockback[] _pull = new Knockback[1];
    private Actor? _whirlpool;
    private DateTime _activation;

    private bool InBubble(Actor actor) => actor.FindStatus((uint)SID.WateryGrave) is { } grave && grave.ExpireAt >= _activation;

    public override ReadOnlySpan<Knockback> ActiveKnockbacks(int slot, Actor actor)
    {
        if (_whirlpool == null || InBubble(actor))
            return [];
        _pull[0] = new(_whirlpool.Position, 30f, _activation, kind: Kind.TowardsOrigin, minDistance: 0.5f + actor.HitboxRadius, ignoreImmunes: true);
        return _pull;
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (_whirlpool != null && !InBubble(actor))
            hints.Add(Loc.T("Enter a Watery Grave bubble to avoid Whirlpool!"));
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (_whirlpool == null)
            return;
        BitMask affected = default;
        foreach (var (partySlot, player) in Raid.WithSlot(false, true, true))
            if (!InBubble(player))
                affected.Set(partySlot);
        if (affected.Any())
            hints.AddPredictedDamage(affected, _activation);
    }

    public override void OnActorEState(Actor actor, ushort state)
    {
        if (actor.OID == (uint)OID.Whirlpool && state == 0)
        {
            _whirlpool = actor;
            _activation = WorldState.FutureTime(5.1d);
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        base.OnEventCast(caster, spell);
        if (spell.Action.ID == WatchedAction)
            _whirlpool = null;
    }

    public override void Update()
    {
        if (_whirlpool is { } whirlpool && (whirlpool.IsDestroyed || _activation.AddSeconds(1d) < WorldState.CurrentTime))
            _whirlpool = null;
    }
}

// 水柱沿直線等距前進共 6 格，最後一格是首領竄出（大噴發）；前兩格決定方向後就預告剩下的。
sealed class Waterwhirl(BossModule module) : Components.GenericAOEs(module)
{
    private static readonly AOEShapeCircle _whirl = new(4f), _breach = new(11f);
    private readonly List<AOEInstance> _aoes = [];
    private WPos _prev;
    private DateTime _prevTime;
    private int _step;

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        switch (spell.Action.ID)
        {
            case (uint)AID.Waterwhirl:
                var pos = spell.TargetXZ;
                if (WorldState.CurrentTime > _prevTime.AddSeconds(1.5d))
                    _step = 0;
                if (++_step == 2)
                {
                    var dir = pos - _prev;
                    _aoes.Clear();
                    for (var i = 1; i <= 4; ++i)
                        _aoes.Add(new(_whirl, pos + i * dir, default, WorldState.FutureTime(0.5d * i)));
                    _aoes.Add(new(_breach, pos + 5f * dir, default, WorldState.FutureTime(3.3d)));
                }
                else if (_step > 2 && _aoes.Count > 1)
                {
                    _aoes.RemoveAt(0);
                }
                _prev = pos;
                _prevTime = WorldState.CurrentTime;
                break;
            case (uint)AID.Whirlpool:
                _aoes.Clear();
                _aoes.Add(new(_breach, caster.Position, default, WorldState.FutureTime(3.2d)));
                break;
            case (uint)AID.SurfaceBreach:
                _aoes.Clear();
                _step = 0;
                break;
        }
    }

    public override void Update()
    {
        if (_aoes.Count != 0)
            _aoes.RemoveAll(a => a.Activation.AddSeconds(1.5d) < WorldState.CurrentTime);
    }
}

sealed class D232SjoormStates : StateMachineBuilder
{
    public D232SjoormStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<Upwell>()
            .ActivateOnEnter<SpittleSplatter>()
            .ActivateOnEnter<Whirlpool>()
            .ActivateOnEnter<Waterwhirl>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}

// 沒有錄影：場地＝碰撞地板裡放得下的最大圓（比房間小，保守側）。
[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "LTS (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 23, NameID = 2903)]
public sealed class D232Sjoorm(WorldState ws, Actor primary) : BossModule(ws, primary, new(-80.5f, -124f), new ArenaBoundsCircle(18f))
{
    protected override void DrawEnemies(int pcSlot, Actor pc)
    {
        Arena.Actor(PrimaryActor);
        Arena.Actors(Enemies((uint)OID.Nykk), Colors.Object, true);
    }
}
