namespace BossMod.Stormblood.Dungeon.D14SaintMociannesArboretumHard.D142Lakhamu;

public enum OID : uint
{
    Boss = 0x2429, // R=2.000
    SiltGolem = 0x242A, // R=2.200
    Helper = 0x233C // R=0.500
}

public enum AID : uint
{
    AutoAttack = 872, // Boss->player, no cast, single-target
    StoneII = 12586, // Boss->player, 3.5s cast, single-target
    EmptyGaze = 12587, // Boss->self, 3.5s cast, range 65 circle
    Tectonics = 12588, // Boss->self, 3.5s cast, range 70 circle
    EarthquakeVisual = 12589, // Boss->self, 3.0s cast, single-target
    EarthquakeOut = 12590, // Helper->self, 3.0s cast, range 10+R circle
    EarthquakeIn = 12591, // Helper->self, 2.5s cast, range 20+R circle
    EarthShakerVisual = 12592, // Boss->self, 4.0s cast, single-target
    EarthShaker = 12593, // Helper->self, no cast, range 75+R ?-degree cone
    LandslipVisual = 12594, // Boss->self, 10.0s cast, single-target
    Landslip1 = 12595, // Helper->self, 10.0s cast, range 45 width 10 rect
    Rockslide = 12596, // SiltGolem->self, 8.0s cast, range 45 width 10 rect
    Landslip2 = 12607 // Helper->self, 10.0s cast, range 45 width 13 rect
}

public enum IconID : uint
{
    EarthShaker = 40 // player->self
}

sealed class StoneII(BossModule module) : Components.SingleTargetCast(module, (uint)AID.StoneII);
sealed class EmptyGaze(BossModule module) : Components.CastGaze(module, (uint)AID.EmptyGaze);
sealed class Tectonics(BossModule module) : Components.RaidwideCast(module, (uint)AID.Tectonics);
sealed class EarthquakeOut(BossModule module) : Components.SimpleAOEs(module, (uint)AID.EarthquakeOut, 10.5f);
sealed class EarthquakeIn(BossModule module) : Components.SimpleAOEs(module, (uint)AID.EarthquakeIn, new AOEShapeDonut(10f, 20.5f));
sealed class EarthShaker(BossModule module) : Components.BaitAwayIcon(module, new AOEShapeCone(75.5f, 15f.Degrees()), (uint)IconID.EarthShaker, (uint)AID.EarthShaker, 4.1d)
{
    // 沒收到判定時不讓點名一直留著。
    public override void Update()
    {
        base.Update();
        for (var i = CurrentBaits.Count - 1; i >= 0; --i)
        {
            if (WorldState.CurrentTime > CurrentBaits[i].Activation.AddSeconds(3d))
            {
                CurrentBaits.RemoveAt(i);
            }
        }
    }
}

sealed class Rockslide(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Rockslide, new AOEShapeRect(45f, 5f))
{
    private Landslip? _kb;

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor)
    {
        Risky = (_kb ??= Module.FindComponent<Landslip>())?.KBs.Count == 0;
        return base.ActiveAOEs(slot, actor);
    }
}

// 輸送帶推 20 碼：畫出推完仍在場內、又不會落在土石崩落裡的站位。
sealed class LandslipSafeZone(BossModule module) : Components.GenericAOEs(module)
{
    private readonly List<(WPos origin, Angle rot, float halfWidth, DateTime activation, ulong actorID)> _belts = new(4);
    private readonly List<(WPos origin, Angle rot, ulong actorID)> _rockslides = new(4);
    private AOEInstance[] _aoe = [];

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => _aoe;

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        switch (spell.Action.ID)
        {
            case (uint)AID.Landslip1:
                _belts.Add((spell.LocXZ, spell.Rotation, 5f, Module.CastFinishAt(spell), caster.InstanceID));
                Rebuild();
                break;
            case (uint)AID.Landslip2:
                _belts.Add((spell.LocXZ, spell.Rotation, 6.5f, Module.CastFinishAt(spell), caster.InstanceID));
                Rebuild();
                break;
            case (uint)AID.Rockslide:
                _rockslides.Add((spell.LocXZ, spell.Rotation, caster.InstanceID));
                Rebuild();
                break;
        }
    }

    public override void OnCastFinished(Actor caster, ActorCastInfo spell)
    {
        switch (spell.Action.ID)
        {
            case (uint)AID.Landslip1:
            case (uint)AID.Landslip2:
                _belts.RemoveAll(b => b.actorID == caster.InstanceID);
                Rebuild();
                break;
            case (uint)AID.Rockslide:
                _rockslides.RemoveAll(r => r.actorID == caster.InstanceID);
                Rebuild();
                break;
        }
    }

    private void Rebuild()
    {
        if (_belts.Count == 0)
        {
            _aoe = [];
            return;
        }

        var center = Arena.Center;
        var clipper = new PolygonClipper();
        var arenaOp = new PolygonClipper.Operand(new Square(center, 19.5f, 45f.Degrees()).Contour(center));
        RelSimplifiedComplexPolygon combined = new();
        List<Shape> key = []; // 繪圖快取以形狀清單為鍵，內容要跟著輸送帶與土石崩落變

        for (var i = 0; i < _belts.Count; ++i)
        {
            var (origin, rot, hw, _, _) = _belts[i];
            var dir = rot.ToDirection();
            var belt = new Rectangle(origin + 22.5f * dir, hw, 22.5f, rot);
            key.Add(belt);
            var beltOp = new PolygonClipper.Operand(belt.Contour(center));
            var shiftedArenaOp = new PolygonClipper.Operand(new Square(center - 20f * dir, 19.5f, 45f.Degrees()).Contour(center));
            var valid = clipper.Intersect(beltOp, arenaOp);
            valid = clipper.Intersect(new(valid), shiftedArenaOp);

            if (_rockslides.Count != 0)
            {
                PolygonClipper.Operand rsOp = new();
                for (var j = 0; j < _rockslides.Count; ++j)
                {
                    var (rsOrigin, rsRot, _) = _rockslides[j];
                    var rsDir = rsRot.ToDirection();
                    var rock = new Rectangle(rsOrigin + 22.5f * rsDir - 20f * dir, 5f, 22.5f, rsRot);
                    key.Add(rock);
                    rsOp.AddContour(rock.Contour(center));
                }
                valid = clipper.Difference(new(valid), rsOp);
            }

            if (valid.Parts.Count != 0)
            {
                combined = combined.Parts.Count == 0 ? valid : clipper.Union(new(combined), new(valid));
            }
        }

        if (combined.Parts.Count == 0)
        {
            _aoe = [];
            return;
        }

        _aoe = [new(new AOEShapeCustom(key, InvertForbiddenZone: true) { Polygon = combined }, center, default, _belts[0].activation, Colors.SafeFromAOE)];
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (_aoe.Length != 0 && !_aoe[0].Check(actor.Position))
        {
            hints.Add(Loc.T("Move to safe spot for knockback!"));
        }
    }
}

sealed class Landslip(BossModule module) : Components.GenericKnockback(module, stopAtWall: false)
{
    public readonly List<Knockback> KBs = new(4);
    private static readonly AOEShapeRect _rect1 = new(45f, 5f);
    private static readonly AOEShapeRect _rect2 = new(45f, 6.5f);
    private Rockslide? _rockslide;

    public override ReadOnlySpan<Knockback> ActiveKnockbacks(int slot, Actor actor) => CollectionsMarshal.AsSpan(KBs);

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.Landslip1)
        {
            KBs.Add(new(spell.LocXZ, 20f, Module.CastFinishAt(spell), _rect1, spell.Rotation, Kind.DirForward, actorID: caster.InstanceID, ignoreImmunes: true));
        }
        else if (spell.Action.ID == (uint)AID.Landslip2)
        {
            KBs.Add(new(spell.LocXZ, 20f, Module.CastFinishAt(spell), _rect2, spell.Rotation, Kind.DirForward, actorID: caster.InstanceID, ignoreImmunes: true));
        }
    }

    public override void OnCastFinished(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID is (uint)AID.Landslip1 or (uint)AID.Landslip2)
        {
            var id = caster.InstanceID;
            for (var i = 0; i < KBs.Count; ++i)
            {
                if (KBs[i].ActorID == id)
                {
                    KBs.RemoveAt(i);
                    return;
                }
            }
        }
    }

    public override bool DestinationUnsafe(int slot, Actor actor, WPos pos)
    {
        if (!Arena.InBounds(pos))
        {
            return true;
        }

        _rockslide ??= Module.FindComponent<Rockslide>();
        if (_rockslide != null)
        {
            var casters = CollectionsMarshal.AsSpan(_rockslide.Casters);
            for (var i = 0; i < casters.Length; ++i)
            {
                if (casters[i].Check(pos))
                {
                    return true;
                }
            }
        }
        return false;
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints) { }
}

sealed class D142LakhamuStates : StateMachineBuilder
{
    public D142LakhamuStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<StoneII>()
            .ActivateOnEnter<EmptyGaze>()
            .ActivateOnEnter<Tectonics>()
            .ActivateOnEnter<EarthquakeOut>()
            .ActivateOnEnter<EarthquakeIn>()
            .ActivateOnEnter<EarthShaker>()
            .ActivateOnEnter<Rockslide>()
            .ActivateOnEnter<LandslipSafeZone>()
            .ActivateOnEnter<Landslip>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}

[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "The Combat Reborn Team (LTS), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 584, NameID = 7660)]
public sealed class D142Lakhamu(WorldState ws, Actor primary) : BossModule(ws, primary, new(86.51f, -84.29f), new ArenaBoundsSquare(19.5f, 45f.Degrees()))
{
    // 滅團後首領留在原地脫離戰鬥：重建模組，不帶著上一輪的標記。
    public override bool CheckReset() => !PrimaryActor.InCombat;

    protected override void DrawEnemies(int pcSlot, Actor pc)
    {
        Arena.Actor(PrimaryActor);
        Arena.Actors(Enemies((uint)OID.SiltGolem), Colors.Object);
    }
}
