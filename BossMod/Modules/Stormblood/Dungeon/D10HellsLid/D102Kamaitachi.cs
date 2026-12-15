namespace BossMod.Stormblood.Dungeon.D10HellsLid.D102Kamaitachi;

public enum OID : uint
{
    Boss = 0x20BD, // R=4.200
    TsumujiKaze = 0x20BE, // R=1.200
    Northerly = 0x20F1, // R=0.600
    Gale = 0x20F2, // R=1.000
    Helper = 0x18D6 // R=0.500
}

public enum AID : uint
{
    AutoAttack = 870, // Boss->player, no cast, single-target
    WhippingWhittret = 10182, // Boss->player, no cast, single-target
    ThePatientBlade = 10183, // Boss->self, 5.0s cast, range 40+R 180.000-degree cone
    CirclingWinds = 10184, // Boss->self, 5.0s cast, range 10-20 donut
    RollingWinds = 10185, // Boss->self, 5.0s cast, range 80+R width 10 rect
    WhisperInTheWind = 10186, // Boss->self, 3.0s cast, single-target
    ReapersGale = 10187, // Boss->self, 5.0s cast, range 40+R circle
    LateHarvest = 10188, // Boss->location, no cast, width 10 rect charge
    Windage = 10189, // Northerly->self, no cast, range 4 circle
    TheStormsGrip = 10190, // Helper->player, no cast, single-target
    ReapersGaleVisual = 10599, // Helper->self, 5.0s cast, range 45+R circle
    Tornado = 9342 // TsumujiKaze->location, 5.0s cast, range 6 circle
}

public enum TetherID : uint
{
    LateHarvest = 72 // Gale->Gale
}

sealed class ThePatientBlade(BossModule module) : Components.SimpleAOEs(module, (uint)AID.ThePatientBlade, new AOEShapeCone(44.2f, 90f.Degrees()));
sealed class CirclingWinds(BossModule module) : Components.SimpleAOEs(module, (uint)AID.CirclingWinds, new AOEShapeDonut(10f, 20f));
sealed class RollingWinds(BossModule module) : Components.SimpleAOEs(module, (uint)AID.RollingWinds, new AOEShapeRect(84.2f, 5f));
sealed class ReapersGale(BossModule module) : Components.RaidwideCast(module, (uint)AID.ReapersGale);
// 距離衰減，33 碼外仍會受傷：畫 20 碼當成要離開的近距離範圍。
sealed class ReapersGaleProximity(BossModule module) : Components.ProximityAOEs(module, (uint)AID.ReapersGaleVisual, 20f);
sealed class Tornado(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Tornado, 6f);

sealed class TheStormsGrip(BossModule module) : Components.Voidzone(module, 2f, AliveSources)
{
    private static List<Actor> AliveSources(BossModule module)
    {
        var enemies = module.Enemies((uint)OID.Gale);
        var count = enemies.Count;
        var res = new List<Actor>(count);
        for (var i = 0; i < count; ++i)
        {
            var e = enemies[i];
            if (!e.IsDeadOrDestroyed)
            {
                res.Add(e);
            }
        }
        return res;
    }
}

// 野鐮：大鐮風（Gale）之間的連線＝接下來三段衝鋒的路線，起點是沒有被連進來的那一隻（王所在處）。
// 連線出現後約 6.05 秒衝第一段、之後每 0.61 秒一段；每段衝完移除。
sealed class LateHarvest(BossModule module) : Components.GenericAOEs(module)
{
    private const float HalfWidth = 5f;
    private readonly Dictionary<ulong, ulong> _edges = [];
    private readonly List<AOEInstance> _aoes = new(3);
    private DateTime _tetheredAt;
    private bool _frozen;

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    public override void OnTethered(Actor source, ActorTetherInfo tether)
    {
        if (tether.ID != (uint)TetherID.LateHarvest)
            return;
        if (_frozen || (WorldState.CurrentTime - _tetheredAt).TotalSeconds > 1d)
        {
            _edges.Clear();
            _aoes.Clear();
            _frozen = false;
            _tetheredAt = WorldState.CurrentTime;
        }
        _edges[source.InstanceID] = tether.Target;
    }

    // 連線還在時大鐮風仍在微調位置 ⇒ 每幀照當下位置重建；連線消失（衝鋒前約 1 秒）就凍結。
    public override void OnUntethered(Actor source, ActorTetherInfo tether)
    {
        if (tether.ID == (uint)TetherID.LateHarvest && _edges.Count != 0)
            _frozen = true;
    }

    public override void Update()
    {
        if (_edges.Count == 0)
            return;
        if ((WorldState.CurrentTime - _tetheredAt).TotalSeconds > 12d)
        {
            _edges.Clear();
            _aoes.Clear();
            return;
        }
        if (!_frozen)
            Rebuild();
    }

    private void Rebuild()
    {
        _aoes.Clear();
        ulong start = 0;
        foreach (var src in _edges.Keys)
        {
            if (!_edges.ContainsValue(src))
            {
                start = src;
                break;
            }
        }
        var cur = start;
        for (var i = 0; i < _edges.Count && _edges.TryGetValue(cur, out var next); ++i)
        {
            if (WorldState.Actors.Find(cur) is not Actor a || WorldState.Actors.Find(next) is not Actor b)
                break;
            var dir = b.Position - a.Position;
            _aoes.Add(new(new AOEShapeRect(dir.Length(), HalfWidth), a.Position, Angle.FromDirection(dir), _tetheredAt.AddSeconds(6.05d + 0.61d * i)));
            cur = next;
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.LateHarvest && _aoes.Count != 0)
        {
            _aoes.RemoveAt(0);
            if (_aoes.Count == 0)
                _edges.Clear();
        }
    }
}

// 玉風：出現後約 37 秒自爆（只量到一輪，近似）。只在自爆前 8 秒列進危險區，免得整段都把場中央封掉。
sealed class WindOrbBurst(BossModule module) : Components.GenericAOEs(module)
{
    private static readonly AOEShapeCircle circle = new(4.6f);
    private readonly List<(Actor Orb, DateTime Burst)> _orbs = new(5);
    private readonly List<AOEInstance> _aoes = new(5);

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    public override void OnActorCreated(Actor actor)
    {
        if (actor.OID == (uint)OID.Northerly)
            _orbs.Add((actor, WorldState.FutureTime(37d)));
    }

    public override void OnActorDestroyed(Actor actor)
    {
        if (actor.OID == (uint)OID.Northerly)
            Remove(actor);
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.Windage)
            Remove(caster);
    }

    private void Remove(Actor orb)
    {
        for (var i = _orbs.Count - 1; i >= 0; --i)
            if (_orbs[i].Orb == orb)
                _orbs.RemoveAt(i);
    }

    public override void Update()
    {
        _aoes.Clear();
        var now = WorldState.CurrentTime;
        var count = _orbs.Count;
        for (var i = 0; i < count; ++i)
        {
            var (orb, burst) = _orbs[i];
            if ((burst - now).TotalSeconds <= 8d)
                _aoes.Add(new(circle, orb.Position, default, burst));
        }
    }
}

sealed class D102KamaitachiStates : StateMachineBuilder
{
    public D102KamaitachiStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<ThePatientBlade>()
            .ActivateOnEnter<CirclingWinds>()
            .ActivateOnEnter<RollingWinds>()
            .ActivateOnEnter<ReapersGale>()
            .ActivateOnEnter<ReapersGaleProximity>()
            .ActivateOnEnter<Tornado>()
            .ActivateOnEnter<WindOrbBurst>()
            .ActivateOnEnter<TheStormsGrip>()
            .ActivateOnEnter<LateHarvest>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}

[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "The Combat Reborn Team (LTS), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 284, NameID = 6995)]
public sealed class D102Kamaitachi(WorldState ws, Actor primary) : BossModule(ws, primary, ArenaBounds.Center, ArenaBounds)
{
    public static readonly ArenaBoundsComplex ArenaBounds = new(
        [new Polygon(new(59f, -120f), 19.5f, 64)],
        [new Rectangle(new(59f, -139.13f), 10f, 1f), new Rectangle(new(59f, -101.07f), 10f, 1f)]);

    // 滅團後首領留在原地脫離戰鬥：重建模組，不帶著上一輪的標記。
    public override bool CheckReset() => !PrimaryActor.InCombat;

    protected override void DrawEnemies(int pcSlot, Actor pc)
    {
        Arena.Actor(PrimaryActor);
        Arena.Actors(Enemies((uint)OID.TsumujiKaze));
    }
}
