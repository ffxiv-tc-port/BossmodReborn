namespace BossMod.RealmReborn.Alliance.A21Scylla;

class Topple(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Topple, new AOEShapeCircle(6.75f));
class SearingChain(BossModule module) : Components.SimpleAOEs(module, (uint)AID.SearingChain, new AOEShapeRect(61, 2));
class InfiniteAnguish(BossModule module) : Components.SimpleAOEs(module, (uint)AID.InfiniteAnguish, new AOEShapeDonut(6, 12));
class AncientFlare(BossModule module) : Components.RaidwideCast(module, (uint)AID.AncientFlare);
// 無讀條、朝主目標的正面扇形（5+R）
sealed class Firewalker(BossModule module) : Components.Cleave(module, (uint)AID.Firewalker, new AOEShapeCone(8.75f, 45f.Degrees()));
sealed class Staves(BossModule module) : Components.AddsPointless(module, (uint)OID.StaffOfEldering);

// 第三、第四次邪聖的間隔固定；其餘次數沒有可用的前兆
sealed class Unholy(BossModule module) : Components.RaidwideInstant(module, (uint)AID.Unholy)
{
    public override void Update()
    {
        if (Activation != default && WorldState.CurrentTime > Activation.AddSeconds(3d))
            Activation = default;
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        base.OnEventCast(caster, spell);
        if (spell.Action.ID == WatchedAction && NumCasts is 2 or 3)
            Activation = WorldState.FutureTime(NumCasts == 2 ? 18.2d : 15.4d);
    }
}

// 古代火光要站在水窪裡（水窪由凍住的人被火魂融化後留下，約十秒後乾掉）
sealed class Puddles(BossModule module) : BossComponent(module)
{
    private const float Radius = 5f;
    private readonly List<Actor> _puddles = module.Enemies((uint)OID.Puddle);
    private readonly List<WPos> _active = [];
    private DateTime _flare;

    public override void Update()
    {
        _active.Clear();
        if (_flare == default)
            return;
        var count = _puddles.Count;
        for (var i = 0; i < count; ++i)
        {
            var p = _puddles[i];
            if (p.EventState != 7)
                _active.Add(p.Position);
        }
    }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.AncientFlare)
            _flare = Module.CastFinishAt(spell);
    }

    public override void OnCastFinished(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.AncientFlare)
            _flare = default;
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (_active.Count != 0)
            hints.Add(Loc.T("Stand in a puddle!"), !_active.Any(p => actor.Position.InCircle(p, Radius)));
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        var count = _active.Count;
        if (count == 0)
            return;
        var zones = new Func<WPos, float>[count];
        for (var i = 0; i < count; ++i)
            zones[i] = ShapeDistance.InvertedCircle(_active[i], Radius);
        hints.AddForbiddenZone(ShapeDistance.Intersection(zones), _flare);
    }

    public override void DrawArenaBackground(int pcSlot, Actor pc)
    {
        var count = _active.Count;
        for (var i = 0; i < count; ++i)
            Arena.ZoneCircle(_active[i], Radius, Colors.SafeFromAOE);
    }
}

// 三種會追人的魂，各自只由被連線的本人處理：
// 震盪（紫）帶進外圈三個排放口之一；顫抖（冰）追到就凍住；燃燒（火）帶去炸被凍住的人解凍，沒人被凍就拉開。
sealed class Souls(BossModule module) : BossComponent(module)
{
    private const float DrainRadius = 2.5f;
    private const float FireRadius = 4f;
    private const float IceRadius = 3f;
    private const double ShudderDelay = 24.6d;
    private static readonly WPos[] _drains = [.. new[] { 0f, 120f, 240f }.Select(a => A21Scylla.ArenaCenter + 27.5f * a.Degrees().ToDirection())];

    private readonly record struct Soul(Actor Actor, uint Kind, Actor Target, DateTime Explosion);

    private readonly List<Soul> _souls = [];
    private readonly List<WPos> _frozen = [];

    public override void Update()
    {
        _souls.RemoveAll(s => s.Actor.IsDeadOrDestroyed);
        _frozen.Clear();
        if (_souls.Count == 0)
            return;
        var party = Raid.WithoutSlot();
        var len = party.Length;
        for (var i = 0; i < len; ++i)
        {
            if (IsFrozen(party[i]))
                _frozen.Add(party[i].Position);
        }
    }

    public override void OnTethered(Actor source, ActorTetherInfo tether)
    {
        if (tether.ID is not ((uint)TetherID.FireTether or (uint)TetherID.AetherTether or (uint)TetherID.IceTether) || WorldState.Actors.Find(tether.Target) is not { } target)
            return;
        var index = _souls.FindIndex(s => s.Actor == source);
        var explosion = index >= 0 ? _souls[index].Explosion : WorldState.FutureTime(ShudderDelay);
        if (index >= 0)
            _souls.RemoveAt(index);
        _souls.Add(new(source, tether.ID, target, explosion));
    }

    public override void OnUntethered(Actor source, ActorTetherInfo tether) => _souls.RemoveAll(s => s.Actor == source);

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        var nearFire = false;
        var count = _souls.Count;
        for (var i = 0; i < count; ++i)
        {
            var s = _souls[i];
            if (s.Target == actor)
                hints.Add(s.Kind switch
                {
                    (uint)TetherID.AetherTether => string.Format(Loc.T("Drag the purple soul into a drain spot! ({0:f0}s)"), Math.Max((s.Explosion - WorldState.CurrentTime).TotalSeconds, 0d)),
                    (uint)TetherID.IceTether => Loc.T("Kite the ice soul!"),
                    _ => _frozen.Count != 0 ? Loc.T("Bring the fire soul to a frozen player!") : Loc.T("Kite the fire soul away from the raid!")
                });
            else if (s.Kind == (uint)TetherID.FireTether && actor.Position.InCircle(s.Actor.Position, FireRadius))
                nearFire = true;
        }
        if (nearFire && !IsFrozen(actor))
            hints.Add(Loc.T("GTFO from fire soul!"));
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        DateTime shudder = default;
        var isFrozen = IsFrozen(actor);
        var count = _souls.Count;
        for (var i = 0; i < count; ++i)
        {
            var s = _souls[i];
            if (s.Kind == (uint)TetherID.AetherTether && (shudder == default || s.Explosion < shudder))
                shudder = s.Explosion;

            if (s.Target == actor)
            {
                if (s.Kind == (uint)TetherID.AetherTether)
                    hints.GoalZones.Add(hints.GoalSingleTarget(_drains.MinBy(d => (d - actor.Position).LengthSq()), DrainRadius, 5f));
                else if (s.Kind == (uint)TetherID.IceTether)
                    hints.AddForbiddenZone(ShapeDistance.Circle(s.Actor.Position, IceRadius));
                else if (_frozen.Count != 0)
                    hints.GoalZones.Add(hints.GoalSingleTarget(_frozen.MinBy(f => (f - actor.Position).LengthSq()), 1f, 5f));
            }
            else if (s.Kind == (uint)TetherID.FireTether && !isFrozen)
                hints.AddForbiddenZone(ShapeDistance.Circle(s.Actor.Position, FireRadius));
        }
        if (shudder != default && (shudder - WorldState.CurrentTime).TotalSeconds < 5d)
            hints.AddPredictedDamage(Raid.WithSlot().Mask(), shudder);
    }

    public override void DrawArenaBackground(int pcSlot, Actor pc)
    {
        var dragging = false;
        var count = _souls.Count;
        for (var i = 0; i < count; ++i)
        {
            var s = _souls[i];
            if (s.Kind == (uint)TetherID.FireTether && s.Target != pc)
                Arena.ZoneCircle(s.Actor.Position, FireRadius, Colors.AOE);
            else if (s.Kind == (uint)TetherID.AetherTether && s.Target == pc)
                dragging = true;
        }
        if (dragging)
        {
            for (var i = 0; i < _drains.Length; ++i)
                Arena.ZoneCircle(_drains[i], DrainRadius, Colors.SafeFromAOE);
        }
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        var count = _souls.Count;
        for (var i = 0; i < count; ++i)
        {
            var s = _souls[i];
            Arena.Actor(s.Actor, s.Kind == (uint)TetherID.FireTether ? Colors.Danger : Colors.Object, true);
            if (s.Target != pc)
                continue;
            Arena.AddLine(s.Actor.Position, pc.Position, Colors.Danger);
            if (s.Kind == (uint)TetherID.FireTether)
            {
                for (var j = 0; j < _frozen.Count; ++j)
                    Arena.AddCircle(_frozen[j], 1f, Colors.Safe);
            }
        }
    }

    private static bool IsFrozen(Actor actor) => actor.FindStatus((uint)SID.DeepFreeze) != null;
}

[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "The Combat Reborn Team, Nonu (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 102, NameID = 2809)]
public class A21Scylla(WorldState ws, Actor primary) : BossModule(ws, primary, _arena.Center, _arena)
{
    public static readonly WPos ArenaCenter = new(default, -192f);
    private static readonly ArenaBoundsComplex _arena = new([new PolygonCustom([new(-15f, -228f), new(16.5f, -227.5f), new(27.5f, -220f), new(35.5f, -208.5f),
        new(38f, -201f), new(39f, -193.5f), new(38.5f, -185.5f), new(36f, -177f), new(31.5f, -169f), new(25f, -162f), new(20f, -158.5f), new(15f, -156.5f),
        new(8.5f, -154f), new(-8.5f, -154f), new(-18f, -157.5f), new(-25f, -162f), new(-30f, -167f), new(-36f, -177f), new(-38.5f, -185.5f), new(-39f, -193.5f),
        new(-38f, -201f), new(-35.5f, -208.5f), new(-27.5f, -220f), new(-19.5f, -226f)])]);
}
