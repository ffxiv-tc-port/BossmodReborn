namespace BossMod.Endwalker.Raid.P3NPhoinix;

// 本檔契約：AID 列舉＝模組認領（有元件處理，或沒有讀條／純演出）；列舉以外的敵方讀條（例：強襲滑空）由 UnclaimedCastAOEs 照後備猜法畫。
// 沒有台服錄影：機制照上游；形狀已逐招對過台服 Action 表。場地＝(100,100) 半徑 20 圓形，台服靜態碰撞地板蓋得住。
public enum OID : uint
{
    Boss = 0x353B, // R5.980, x1
    Helper = 0x233C, // R0.500, x45, Helper type
    Sparkfledged = 0x353C, // R1.500, x4
    Sunbird = 0x353E, // R1.800, x4
    SparkfledgedBig = 0x37FF, // R2.300, x4, Part type
    DarkenedFire = 0x3858, // R2.000, x4
    ActorFE36F = 0xFE36F, // R0.500, x1, EventNpc type
    ActorFE370 = 0xFE370, // R0.500, x1, EventNpc type
    Exit = 0x1E850B, // R0.500, x1, EventObj type
    Actor1EA1A1 = 0x1EA1A1, // R2.000, x1, EventObj type
}

public enum AID : uint
{
    AutoAttack = 872, // Boss->player, no cast, single-target
    ExperimentalFireplumeSingle = 26262, // Boss->self, 5.0s cast, single-target
    FireplumeSingle = 26263, // Helper->self, 6.0s cast, range 15 circle
    ExperimentalFireplumeMulti = 26264, // Boss->self, 5.0s cast, single-target
    FireplumeMulti = 26265, // Helper->self, 5.0s cast, range 10 circle
    ExperimentalCharplume = 26268, // Boss->self, 3.0s cast, single-target
    Charplume = 26269, // Helper->player, 5.0s cast, range 6 circle spread
    DevouringBrand = 26270, // Boss->self, 3.0s cast, single-target
    DevouringBrandFirst = 26271, // Helper->self, 3.0s cast, range 2 width 5 rect
    DevouringBrandRest = 26272, // Helper->self, no cast, range 4 width 5 rect
    DevouringBrandEnd = 26273, // Helper->self, no cast, range 40 width 10 cross
    BlazingRain = 26274, // Helper->self, no cast, range 60 circle
    FlamesOfUndeath = 26275, // Boss->self, no cast, range 60 circle
    JointPyre = 26277, // Sparkfledged->self, no cast, range 9 circle, hits other sparkfledged that are too close
    ForeCarve = 26279, // Sunbird->self, 4.0s cast, range 15 180-degree cone
    RearCarve = 26280, // Sunbird->self, 4.0s cast, range 15 180-degree cone
    DeadRebirth = 26281, // Boss->self, 10.0s cast, range 60 circle
    FledglingFlight = 26282, // Boss->self, 3.0s cast, single-target
    AshenEye = 26283, // Sparkfledged->self, 7.0s cast, range 60 90-degree cone
    Ability26284 = 26284, // Boss->self, no cast, single-target
    TrailOfCondemnation = 26285, // Boss->self, 3.5s cast, single-target
    TrailOfCondemnationAOE = 26287, // Helper->self, 4.5s cast, range 40 width 15 rect
    FlareOfCondemnation = 26288, // Helper->player, 5.0s cast, range 6 circle spread
    HeatOfCondemnation = 26290, // Boss->self, 5.0s cast, single-target
    HeatOfCondemnationAOE = 26291, // Helper->player, 6.0s cast, range 6 circle tankbuster
    RightCinderwing = 26292, // Boss->self, 5.0s cast, range 60 180-degree cone
    LeftCinderwing = 26293, // Boss->self, 5.0s cast, range 60 180-degree cone
    SearingBreeze = 26294, // Boss->self, 3.0s cast, single-target
    SearingBreezeAOE = 26295, // Helper->self, 3.0s cast, range 6 circle
    ScorchedExaltation = 26296, // Boss->self, 5.0s cast, range 60 circle
    AutoAttackSunbird = 27916, // Sunbird->player, no cast, single-target
    DevouringBrandCross = 28034, // Helper->self, 14.5s cast, range 40 width 10 cross
    AutoAttackSparkfledged = 28124, // SparkfledgedBig->player, no cast, single-target
    DarkenedFire = 28378, // Boss->self, 6.0s cast, single-target
    DarkenedBlaze = 28379, // DarkenedFire->self, 15.0s cast, range 60 circle
    BrightenedFire = 28380, // Boss->self, 5.0s cast, single-target
    BrightenedFireAOE = 28381, // Boss->players, no cast, range 7 circle, kills darkened fires it hits
    DeadRebirthEmpowered = 28382, // Boss->self, 10.0s cast, range 60 circle, replaces DeadRebirth after sparkfledged link up
}

public enum SID : uint
{
    JointPyre = 2550, // Sparkfledged->Sparkfledged, extra=number of links
}

public enum IconID : uint
{
    Charplume = 139, // player
    HeatOfCondemnation = 218, // player
    BrightenedFire1 = 268, // player
    BrightenedFire2 = 269, // player
    BrightenedFire3 = 270, // player
    BrightenedFire4 = 271, // player
}

sealed class FireplumeSingle(BossModule module) : Components.SimpleAOEs(module, (uint)AID.FireplumeSingle, 15f);
sealed class FireplumeMulti : Components.SimpleAOEs
{
    public FireplumeMulti(BossModule module) : base(module, (uint)AID.FireplumeMulti, 10f, 6)
    {
        MaxDangerColor = 2;
    }
}
sealed class Charplume(BossModule module) : Components.SpreadFromCastTargets(module, (uint)AID.Charplume, 6f);
sealed class DevouringBrandFirst(BossModule module) : Components.SimpleAOEs(module, (uint)AID.DevouringBrandFirst, new AOEShapeRect(2f, 2.5f));

sealed class DevouringBrandCross(BossModule module) : Components.GenericAOEs(module)
{
    private static readonly AOEShapeCross cross = new(40f, 5f);
    private AOEInstance[] _aoe = [];
    private int _hits;

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => _aoe;

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.DevouringBrandCross)
        {
            _hits = 0;
            _aoe = [new(cross, spell.LocXZ, spell.Rotation, Module.CastFinishAt(spell))];
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (_aoe.Length != 0 && spell.Action.ID is (uint)AID.DevouringBrandCross or (uint)AID.DevouringBrandEnd)
        {
            ++NumCasts;
            if (++_hits >= 5)
            {
                _aoe = [];
            }
            else
            {
                _aoe[0].Activation = WorldState.FutureTime(1.1d);
            }
        }
    }
}
sealed class ForeCarve(BossModule module) : Components.SimpleAOEs(module, (uint)AID.ForeCarve, new AOEShapeCone(15f, 90f.Degrees()));
sealed class RearCarve(BossModule module) : Components.SimpleAOEs(module, (uint)AID.RearCarve, new AOEShapeCone(15f, 90f.Degrees()));
sealed class DeadRebirth(BossModule module) : Components.RaidwideCast(module, (uint)AID.DeadRebirth);
sealed class DeadRebirthEmpowered(BossModule module) : Components.RaidwideCast(module, (uint)AID.DeadRebirthEmpowered, "Raidwide (sparkfledged linked)");
sealed class AshenEye : Components.SimpleAOEs
{
    public AshenEye(BossModule module) : base(module, (uint)AID.AshenEye, new AOEShapeCone(60f, 45f.Degrees()), 2)
    {
        MaxDangerColor = 1;
    }
}
sealed class TrailOfCondemnation(BossModule module) : Components.SimpleAOEs(module, (uint)AID.TrailOfCondemnationAOE, new AOEShapeRect(40f, 7.5f));
sealed class FlareOfCondemnation(BossModule module) : Components.SpreadFromCastTargets(module, (uint)AID.FlareOfCondemnation, 6f);
// 一般難度是兩名坦克各自身上的圓形範圍（零式是連線）。
sealed class HeatOfCondemnation(BossModule module) : Components.BaitAwayCast(module, (uint)AID.HeatOfCondemnationAOE, 6f, tankbuster: true, damageType: AIHints.PredictedDamageType.Tankbuster);
sealed class RightCinderwing(BossModule module) : Components.SimpleAOEs(module, (uint)AID.RightCinderwing, new AOEShapeCone(60f, 90f.Degrees()));
sealed class LeftCinderwing(BossModule module) : Components.SimpleAOEs(module, (uint)AID.LeftCinderwing, new AOEShapeCone(60f, 90f.Degrees()));
sealed class SearingBreezeAOE(BossModule module) : Components.SimpleAOEs(module, (uint)AID.SearingBreezeAOE, 6f);
sealed class ScorchedExaltation(BossModule module) : Components.RaidwideCast(module, (uint)AID.ScorchedExaltation);
sealed class DarkenedBlaze(BossModule module) : Components.RaidwideCast(module, (uint)AID.DarkenedBlaze, "Raidwide (kill darkened fires with brightened fire)");

sealed class SunbirdSpread(BossModule module) : BossComponent(module)
{
    private const float LinkRange = 10.5f;
    private const float TargetSlack = 3f;

    private readonly List<Actor> _birds = module.Enemies((uint)OID.Sunbird);

    private bool TooClose(Actor bird)
    {
        for (var i = 0; i < _birds.Count; ++i)
        {
            var o = _birds[i];
            if (o != bird && o.Position.InCircle(bird.Position, LinkRange))
            {
                return true;
            }
        }
        return false;
    }

    private bool AnyLiveTooClose(ulong targetID = default)
    {
        for (var i = 0; i < _birds.Count; ++i)
        {
            var b = _birds[i];
            if (!b.IsDead && (targetID == default || b.TargetID == targetID) && TooClose(b))
            {
                return true;
            }
        }
        return false;
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (AnyLiveTooClose(actor.InstanceID))
        {
            hints.Add("Drag bird away from other birds!");
        }
        else if (AnyLiveTooClose())
        {
            hints.Add("Kill birds apart!", false);
        }
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        for (var i = 0; i < _birds.Count; ++i)
        {
            var bird = _birds[i];
            if (bird.IsDead || bird.TargetID != actor.InstanceID)
            {
                continue;
            }
            for (var j = 0; j < _birds.Count; ++j)
            {
                var other = _birds[j];
                if (other != bird && (other.IsDead || other.TargetID != actor.InstanceID))
                {
                    hints.AddForbiddenZone(ShapeDistance.Circle(other.Position, LinkRange + TargetSlack));
                }
            }
        }
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        for (var i = 0; i < _birds.Count; ++i)
        {
            var bird = _birds[i];
            Arena.AddCircle(bird.Position, LinkRange / 2f, TooClose(bird) ? Colors.Danger : Colors.Safe);
        }
        for (var i = 0; i < _birds.Count; ++i)
        {
            var b = _birds[i];
            if (!b.IsDead)
            {
                Arena.Actor(b, Colors.Enemy);
            }
        }
    }
}

sealed class BrightenedFire(BossModule module) : Components.CastCounter(module, (uint)AID.BrightenedFireAOE)
{
    private const float Radius = 7f;
    private readonly int[] _order = new int[PartyState.MaxPartySize];
    private readonly List<Actor> _fires = module.Enemies((uint)OID.DarkenedFire);

    private bool Pending(int slot) => _order[slot] > NumCasts;

    private int NumLiveFires()
    {
        var n = 0;
        for (var i = 0; i < _fires.Count; ++i)
        {
            if (!_fires[i].IsDead)
            {
                ++n;
            }
        }
        return n;
    }

    private int NumHit(WPos pos)
    {
        var n = 0;
        for (var i = 0; i < _fires.Count; ++i)
        {
            var f = _fires[i];
            if (!f.IsDead && f.Position.InCircle(pos, Radius + f.HitboxRadius))
            {
                ++n;
            }
        }
        return n;
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (Pending(slot))
        {
            var hit = NumHit(actor.Position);
            if (hit == 0)
            {
                hints.Add(string.Format(Loc.T("Fire #{0}: get darkened fires into your circle!"), _order[slot]));
            }
            else if (hit == 1 && NumLiveFires() > 1)
            {
                hints.Add(string.Format(Loc.T("Fire #{0}: stand between two darkened fires!"), _order[slot]), false);
            }
        }
        var party = Raid.WithSlot();
        for (var i = 0; i < party.Length; ++i)
        {
            var (s, p) = party[i];
            if (p != actor && Pending(s) && actor.Position.InCircle(p.Position, Radius))
            {
                hints.Add("GTFO from brightened fire!");
                break;
            }
        }
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (Pending(slot))
        {
            hints.GoalZones.Add(pos => NumHit(pos)); // the more darkened fires in the circle, the better
        }
        var party = Raid.WithSlot();
        for (var i = 0; i < party.Length; ++i)
        {
            var (s, p) = party[i];
            if (p != actor && Pending(s))
            {
                hints.AddForbiddenZone(ShapeDistance.Circle(p.Position, Radius));
            }
        }
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        if (NumCasts >= 4 || Array.FindIndex(_order, static o => o > 0) < 0)
        {
            return;
        }
        for (var i = 0; i < _fires.Count; ++i)
        {
            if (!_fires[i].IsDead)
            {
                Arena.Actor(_fires[i], Colors.Enemy);
            }
        }
        if (Pending(pcSlot))
        {
            Arena.AddCircle(pc.Position, Radius, NumHit(pc.Position) > 0 ? Colors.Safe : Colors.Danger);
        }
        var party = Raid.WithSlot();
        for (var i = 0; i < party.Length; ++i)
        {
            var (s, p) = party[i];
            if (p != pc && Pending(s))
            {
                Arena.AddCircle(p.Position, Radius, Colors.Danger);
            }
        }
    }

    public override void OnEventIcon(Actor actor, uint iconID, ulong targetID)
    {
        if (iconID is >= (uint)IconID.BrightenedFire1 and <= (uint)IconID.BrightenedFire4 && Raid.FindSlot(actor.InstanceID) is var slot && slot >= 0)
        {
            _order[slot] = (int)iconID - (int)IconID.BrightenedFire1 + 1;
        }
    }
}

sealed class P3NPhoinixStates : StateMachineBuilder
{
    public P3NPhoinixStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<FireplumeSingle>()
            .ActivateOnEnter<FireplumeMulti>()
            .ActivateOnEnter<Charplume>()
            .ActivateOnEnter<DevouringBrandFirst>()
            .ActivateOnEnter<DevouringBrandCross>()
            .ActivateOnEnter<ForeCarve>()
            .ActivateOnEnter<RearCarve>()
            .ActivateOnEnter<DeadRebirth>()
            .ActivateOnEnter<DeadRebirthEmpowered>()
            .ActivateOnEnter<AshenEye>()
            .ActivateOnEnter<TrailOfCondemnation>()
            .ActivateOnEnter<FlareOfCondemnation>()
            .ActivateOnEnter<HeatOfCondemnation>()
            .ActivateOnEnter<RightCinderwing>()
            .ActivateOnEnter<LeftCinderwing>()
            .ActivateOnEnter<SearingBreezeAOE>()
            .ActivateOnEnter<ScorchedExaltation>()
            .ActivateOnEnter<DarkenedBlaze>()
            .ActivateOnEnter<SunbirdSpread>()
            .ActivateOnEnter<BrightenedFire>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}

[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "Nonu (ported from upstream and modified by LTS), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 806, NameID = 10720)]
public sealed class P3NPhoinix(WorldState ws, Actor primary) : BossModule(ws, primary, new(100f, 100f), new ArenaBoundsCircle(20f));
