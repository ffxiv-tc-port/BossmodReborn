namespace BossMod.Stormblood.Alliance.A24Yiazmat;

class RakeTB(BossModule module) : Components.SingleTargetCast(module, (uint)AID.RakeTB);
class RakeSpread(BossModule module) : Components.SpreadFromCastTargets(module, (uint)AID.RakeSpread, 5f);
class RakeLoc1(BossModule module) : Components.SimpleAOEs(module, (uint)AID.RakeLoc1, 10f);
class StoneBreath(BossModule module) : Components.SimpleAOEs(module, (uint)AID.StoneBreath, new AOEShapeCone(70f, 60f.Degrees()));
class WhiteBreath(BossModule module) : Components.SimpleAOEs(module, (uint)AID.WhiteBreath, new AOEShapeDonut(8f, 60f));
class GustFront(BossModule module) : Components.SimpleAOEs(module, (uint)AID.GustFront, 8f);
class CycloneTornadoes(BossModule module) : Components.Voidzone(module, 4f, m => m.Enemies((uint)OID.Cyclone).Where(a => !a.IsDead && a.EventState != 7), 5f);
class Raidwides(BossModule module) : Components.RaidwideCasts(module, [(uint)AID.DustStorm2, (uint)AID.MagneticLysis, (uint)AID.Cyclone1, (uint)AID.SolarStorm1]);
class AncientAero(BossModule module) : Components.SimpleAOEs(module, (uint)AID.AncientAero, new AOEShapeRect(40.8f, 3f));
class Karma(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Karma, new AOEShapeCone(30f, 45f.Degrees()));
class UnholyDarkness(BossModule module) : Components.SimpleAOEs(module, (uint)AID.UnholyDarkness, 8f);
class Adds(BossModule module) : Components.AddsMulti(module, [(uint)OID.HeartOfTheDragon, (uint)OID.Archaeodemon, (uint)OID.WindAzer], 1);

class DeathStrike(BossModule module) : Components.StackWithIcon(module, (uint)IconID.DeathStrike, (uint)AID.DeathStrike1, 5f, 5.4d)
{
    public override void Update()
    {
        base.Update();
        var limit = WorldState.FutureTime(-3d);
        Stacks.RemoveAll(s => s.Activation < limit);
    }
}

// 利爪：第一發有讀條，之後沿首領面向每 7.5 米一發；頭上出現轉向標記時換方向繼續，最多十發。
sealed class RakeLine(BossModule module) : Components.Exaflare(module, 10f)
{
    private const float Step = 7.5f;
    private int _castsLeft;

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID != (uint)AID.RakeAOE)
            return;
        Lines.Clear();
        _castsLeft = 10;
        AddLine(spell.LocXZ, spell.Rotation, Module.CastFinishAt(spell));
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (Lines.Count == 0)
            return;
        var line = Lines[0];
        switch (spell.Action.ID)
        {
            case (uint)AID.RakeAOE:
                AdvanceLine(line, line.Next);
                break;
            case (uint)AID.RakeLoc2:
                line.Rotation = Module.PrimaryActor.Rotation;
                line.Advance = line.Rotation.ToDirection() * Step;
                AdvanceLine(line, spell.TargetXZ);
                break;
            default:
                return;
        }
        Lines.RemoveAll(l => l.ExplosionsLeft <= 0 || !l.Next.InCircle(Arena.Center, Arena.Bounds.Radius));
    }

    public override void OnEventIcon(Actor actor, uint iconID, ulong targetID)
    {
        Angle? turn = iconID switch
        {
            (uint)IconID.TurnLeft => 120f.Degrees(),
            (uint)IconID.TurnRight => -120f.Degrees(),
            _ => null
        };
        if (turn is not { } t || Lines.Count == 0)
            return;

        // 這一段的最後一發落在首領前方 10 米；轉身後第一發落在新方向 17.5 米處
        var last = Lines[^1];
        var steps = Math.Max(0, last.ExplosionsLeft - 1);
        var boss = last.Next + last.Advance * steps - last.Rotation.ToDirection() * 10f;
        var rotation = last.Rotation + t;
        AddLine(boss + rotation.ToDirection() * 17.5f, rotation, last.NextExplosion.AddSeconds(last.TimeToMove * steps + 2.2d));
    }

    private void AddLine(WPos start, Angle rotation, DateTime activation)
    {
        var dir = rotation.ToDirection();
        var inBounds = start.InCircle(Arena.Center, Arena.Bounds.Radius) ? (int)(Intersect.RayCircle(start - Arena.Center, dir, Arena.Bounds.Radius) / Step) + 1 : 0;
        var count = Math.Min(Math.Min(inBounds, 4), _castsLeft);
        if (count <= 0)
            return;
        _castsLeft -= count;
        Lines.Add(new(start, dir * Step, activation, 1.1d, count, 3, rotation));
    }

    public override void Update()
    {
        var limit = WorldState.FutureTime(-3d);
        Lines.RemoveAll(l => l.NextExplosion < limit);
    }
}

// 磁場崩壞：地上的磁場分成兩半，站在和自己同極性的那一半會被彈飛 ⇒ 站到另一半。
sealed class MagneticLysisPolarity(BossModule module) : Components.GenericAOEs(module, default, "Go to the opposite polarity half!")
{
    private static readonly AOEShapeCone _shape = new(30f, 90f.Degrees());
    private readonly List<Actor> _fields = module.Enemies((uint)OID.Actor1ea961);
    private readonly HashSet<ulong> _ended = [];
    private readonly AOEInstance[] _aoe = new AOEInstance[1];

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor)
    {
        var negative = actor.FindStatus((uint)SID.MagneticLysis1) != null;
        if (!negative && actor.FindStatus((uint)SID.MagneticLysis2) == null)
            return [];
        for (var i = 0; i < _fields.Count; ++i)
        {
            var f = _fields[i];
            if (f.IsDestroyed || f.EventState == 7 || _ended.Contains(f.InstanceID))
                continue;
            _aoe[0] = new(_shape, Module.Center, negative ? f.Rotation : f.Rotation + 180f.Degrees(), WorldState.FutureTime(1d));
            return _aoe;
        }
        return [];
    }

    public override void OnActorEAnim(Actor actor, uint state)
    {
        if (actor.OID == (uint)OID.Actor1ea961 && state == 0x00040008u)
            _ended.Add(actor.InstanceID);
    }

    public override void OnActorDestroyed(Actor actor)
    {
        if (actor.OID == (uint)OID.Actor1ea961)
            _ended.Remove(actor.InstanceID);
    }
}

// 風球追著被連線的人跑；引到哪裡由玩家決定，只提示不給 AI 目的地。
sealed class WindAzerTether(BossModule module) : BossComponent(module)
{
    private readonly List<Actor> _adds = module.Enemies((uint)OID.WindAzer);

    private static bool Chasing(Actor add) => !add.IsDeadOrDestroyed && add.Tether.ID == (uint)TetherID.Tether4;

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (_adds.Exists(a => Chasing(a) && a.Tether.Target == actor.InstanceID))
            hints.Add(Loc.T("Bait tethered add away from raid!"), false);
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        for (var i = 0; i < _adds.Count; ++i)
            if (Chasing(_adds[i]) && WorldState.Actors.Find(_adds[i].Tether.Target) is { } target)
                Arena.AddLine(_adds[i].Position, target.Position, Colors.Danger);
    }
}

// Archaeodemons standing close together tether and gain Vulnerability Down. Only a tank holding exactly one of them moves,
// and only while that one has the buff: away from the ones tethered to it and from the nearest other one.
sealed class PullApart(BossModule module) : BossComponent(module)
{
    private readonly List<Actor> _adds = module.Enemies((uint)OID.Archaeodemon);

    public override void AddGlobalHints(GlobalHints hints)
    {
        for (var i = 0; i < _adds.Count; ++i)
        {
            var a = _adds[i];
            if (!a.IsDead && a.FindStatus((uint)SID.VulnerabilityDown) != null)
            {
                hints.Add(string.Format(Loc.T("Tanks: pull {0} away from the other adds (damage reduction while close)!"), a.Name));
                return;
            }
        }
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (actor.Role != Role.Tank)
            return;
        Actor? mine = null;
        for (var i = 0; i < _adds.Count; ++i)
        {
            var a = _adds[i];
            if (!a.IsDead && a.TargetID == actor.InstanceID)
            {
                if (mine != null)
                    return; // holding two adds: moving cannot separate them
                mine = a;
            }
        }
        if (mine == null || mine.FindStatus((uint)SID.VulnerabilityDown) == null)
            return;
        Actor? nearest = null;
        var nearestSq = float.MaxValue;
        for (var i = 0; i < _adds.Count; ++i)
        {
            var a = _adds[i];
            if (a.IsDead || a.InstanceID == mine.InstanceID)
                continue;
            if (a.Tether.Target == mine.InstanceID || mine.Tether.Target == a.InstanceID)
                AvoidFrom(a, actor, hints);
            var dSq = (a.Position - mine.Position).LengthSq();
            if (dSq < nearestSq)
            {
                nearestSq = dSq;
                nearest = a;
            }
        }
        if (nearest != null)
            AvoidFrom(nearest, actor, hints);
    }

    private static void AvoidFrom(Actor other, Actor actor, AIHints hints)
        => hints.AddForbiddenZone(ShapeDistance.Circle(other.Position, (other.Position - actor.Position).Length() + 2f), DateTime.MaxValue);
}

[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "The Combat Reborn Team (LTS)", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 550, NameID = 7070)]
public class A24Yiazmat(WorldState ws, Actor primary) : BossModule(ws, primary, new(800, -400), new ArenaBoundsCircle(30));
