namespace BossMod.Stormblood.Alliance.A22Belias;

class Fire(BossModule module) : Components.SingleTargetCast(module, (uint)AID.Fire);
class FireIV(BossModule module) : Components.RaidwideCast(module, (uint)AID.FireIV);
class Eruption(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Eruption, 8f);
class CrimsonCyclone(BossModule module) : Components.ChargeAOEs(module, (uint)AID.CrimsonCyclone1, 10f, extraLengthFront: 10f);
class TimeEruption(BossModule module) : Components.SimpleAOEGroupsByTimewindow(module, [(uint)AID.TimeEruptionAOEFirst, (uint)AID.TimeEruptionAOESecond], new AOEShapeRect(20f, 10f), expectedNumCasters: 9);
class Adds(BossModule module) : Components.Adds(module, (uint)OID.Gigas, 1);

// 深紅旋風的折返衝鋒沒有讀條：地上箭頭先標出位置與方向（淡色、還不用躲），第一段衝完後約 3 秒輪到它。
sealed class CrimsonCycloneBounce(BossModule module) : Components.GenericAOEs(module)
{
    private static readonly AOEShapeRect _shape = new(75.1f, 10f);
    private readonly List<AOEInstance> _aoes = [];
    private readonly List<Actor> _arrows = module.Enemies((uint)OID.CycloneArrow);
    private readonly HashSet<ulong> _seen = [];

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    public override void Update()
    {
        for (var i = 0; i < _arrows.Count; ++i)
        {
            var a = _arrows[i];
            if (a.EventState == 7)
                _seen.Remove(a.InstanceID);
            else if (_seen.Add(a.InstanceID))
                _aoes.Add(new(_shape, a.Position.Quantized(), a.Rotation, WorldState.FutureTime(9.5d), risky: false, actorID: a.InstanceID));
        }
        var limit = WorldState.FutureTime(-5d);
        _aoes.RemoveAll(a => a.Activation < limit);
    }

    public override void OnActorDestroyed(Actor actor)
    {
        if (actor.OID == (uint)OID.CycloneArrow)
        {
            Remove(actor.InstanceID);
            _seen.Remove(actor.InstanceID);
        }
    }

    public override void OnActorEAnim(Actor actor, uint state)
    {
        if (actor.OID == (uint)OID.CycloneArrow && state == 0x00040008u)
            Remove(actor.InstanceID);
    }

    private void Remove(ulong id) => _aoes.RemoveAll(a => a.ActorID == id);

    public override void OnCastFinished(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.CrimsonCyclone1)
        {
            var activation = WorldState.FutureTime(3.1d);
            foreach (ref var aoe in CollectionsMarshal.AsSpan(_aoes))
            {
                aoe.Activation = activation;
                aoe.Color = Colors.Danger;
                aoe.Risky = true;
            }
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.CrimsonCyclone4)
        {
            ++NumCasts;
            var pos = caster.Position;
            _aoes.RemoveAll(a => a.Origin.AlmostEqual(pos, 3f));
        }
    }
}

// 時空炸彈：時鐘物件的狀態＝指針目前指的方向，讀條前約 13 秒就看得到；讀條開始後以讀條方向為準。
sealed class TimeBomb(BossModule module) : Components.GenericAOEs(module, (uint)AID.TimeBomb2)
{
    private static readonly AOEShapeCone _shape = new(60f, 45f.Degrees());
    private readonly List<AOEInstance> _aoes = [];

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    private int Find(WPos origin) => _aoes.FindIndex(a => a.Origin.AlmostEqual(origin, 2f));

    private void Set(WPos origin, Angle rotation, DateTime activation, uint color)
    {
        var i = Find(origin);
        if (i >= 0)
            _aoes.RemoveAt(i);
        _aoes.Add(new(_shape, origin.Quantized(), rotation, activation, color));
    }

    public override void OnActorEState(Actor actor, ushort state)
    {
        if (actor.OID != (uint)OID.ClockHand)
            return;

        var i = Find(actor.Position);
        if (state == 0x0008)
        {
            if (i >= 0)
                _aoes.Ref(i).Color = Colors.Danger; // 指針停住
            return;
        }

        Angle? offset = state switch
        {
            0x0810 => 90f.Degrees(),
            0x0820 => default(Angle),
            0x0840 => -90f.Degrees(),
            0x0880 => 180f.Degrees(),
            _ => null
        };
        if (offset is { } o)
            Set(actor.Position, actor.Rotation + o, i >= 0 ? _aoes[i].Activation : WorldState.FutureTime(13d), default);
    }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == WatchedAction)
            Set(spell.LocXZ, spell.Rotation, Module.CastFinishAt(spell), Colors.Danger);
    }

    public override void OnCastFinished(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == WatchedAction && Find(spell.LocXZ) is var i && i >= 0)
            _aoes.RemoveAt(i);
    }

    public override void Update()
    {
        var limit = WorldState.FutureTime(-3d);
        _aoes.RemoveAll(a => a.Activation < limit);
    }
}

// 噴發連放三次，每次打被點名者當時的位置 ⇒ 點名者離開隊伍並持續移動。
sealed class EruptionBait(BossModule module) : Components.BaitAwayIcon(module, 8f, (uint)IconID.Eruption, activationDelay: 3.1d)
{
    public override void OnEventIcon(Actor actor, uint iconID, ulong targetID)
    {
        if (iconID == IID)
            CurrentBaits.Add(new(Module.PrimaryActor, WorldState.Actors.Find(targetID) ?? actor, Shape, WorldState.FutureTime(ActivationDelay), maxCasts: 3));
    }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        base.OnCastStarted(caster, spell);
        if (spell.Action.ID != (uint)AID.Eruption)
            return;
        var best = -1;
        var bestDistSq = 64f;
        for (var i = 0; i < CurrentBaits.Count; ++i)
        {
            var distSq = (CurrentBaits[i].Target.Position - spell.LocXZ).LengthSq();
            if (distSq < bestDistSq)
            {
                bestDistSq = distSq;
                best = i;
            }
        }
        if (best < 0)
            return;
        ref var bait = ref CurrentBaits.Ref(best);
        if (--bait.MaxCasts <= 0)
            CurrentBaits.RemoveAt(best);
        else
            bait.Activation = WorldState.FutureTime(2.5d);
    }

    public override void Update()
    {
        base.Update();
        var limit = WorldState.FutureTime(-7d);
        for (var i = CurrentBaits.Count - 1; i >= 0; --i)
            if (CurrentBaits[i].Activation < limit)
                CurrentBaits.RemoveAt(i);
    }
}

// 異界時針：被連線的人把線拉長到 16 米以上，其他人不要碰線。
sealed class TheHandOfTime(BossModule module) : BossComponent(module)
{
    private const float StretchDistance = 16f, TetherHalfWidth = 2f;
    private readonly List<(Actor Source, Actor Target, bool Active, DateTime Activation)> _tethers = [];

    public override void OnTethered(Actor source, ActorTetherInfo tether)
    {
        if (source.OID == (uint)OID.TimeNail && tether.ID is (uint)TetherID.NailPending or (uint)TetherID.NailActive && WorldState.Actors.Find(tether.Target) is { } target)
        {
            var active = tether.ID == (uint)TetherID.NailActive;
            _tethers.RemoveAll(t => t.Source == source);
            _tethers.Add((source, target, active, active ? WorldState.CurrentTime : WorldState.FutureTime(5.9d)));
        }
    }

    public override void OnUntethered(Actor source, ActorTetherInfo tether)
    {
        if (tether.ID is (uint)TetherID.NailPending or (uint)TetherID.NailActive)
        {
            var active = tether.ID == (uint)TetherID.NailActive;
            _tethers.RemoveAll(t => t.Source == source && t.Active == active);
        }
    }

    public override void Update() => _tethers.RemoveAll(t => t.Source.IsDeadOrDestroyed || t.Target.IsDeadOrDestroyed);

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        var touching = false;
        foreach (var (source, target, active, _) in _tethers)
        {
            if (target == actor)
                hints.Add(Loc.T("Stretch tether!"), actor.Position.InCircle(source.Position, StretchDistance));
            else if (active && actor.Position.InRect(source.Position, target.Position - source.Position, TetherHalfWidth))
                touching = true;
        }
        if (touching)
            hints.Add(Loc.T("GTFO from other tethers!"));
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        foreach (var (source, target, active, activation) in _tethers)
        {
            if (target == actor)
                hints.AddForbiddenZone(ShapeDistance.Circle(source.Position, StretchDistance), activation);
            else if (active)
                hints.AddForbiddenZone(ShapeDistance.Rect(source.Position, target.Position, TetherHalfWidth));
        }
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        foreach (var (source, target, active, _) in _tethers)
        {
            Arena.AddLine(source.Position, target.Position, active ? Colors.Danger : Colors.Safe);
            if (target == pc)
                Arena.AddCircle(source.Position, StretchDistance, Colors.Danger);
        }
    }
}

// 地獄火焰沒有讀條：魔人兵階段結束、王重新可選取後約 5 秒。
sealed class Hellfire(BossModule module) : Components.RaidwideInstant(module, (uint)AID.Hellfire, 5.1d)
{
    private bool _gigasSpawned;

    public override void OnActorCreated(Actor actor)
    {
        if (actor.OID == (uint)OID.Gigas)
            _gigasSpawned = true;
    }

    public override void OnActorTargetable(Actor actor)
    {
        if (_gigasSpawned && actor == Module.PrimaryActor)
        {
            Activation = WorldState.FutureTime(Delay);
            _gigasSpawned = false;
        }
    }

    public override void Update()
    {
        if (Activation != default && WorldState.CurrentTime > Activation.AddSeconds(3d))
            Activation = default;
    }
}

sealed class GigasTethers(BossModule module) : BossComponent(module)
{
    private readonly List<Actor> _adds = module.Enemies((uint)OID.Gigas);

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        for (var i = 0; i < _adds.Count; ++i)
        {
            var a = _adds[i];
            if (!a.IsDead && a.Tether.ID == (uint)TetherID.GigasPair && WorldState.Actors.Find(a.Tether.Target) is { } other)
                Arena.AddLine(a.Position, other.Position, Colors.Danger);
        }
    }
}

// Gigas standing close together tether and gain Vulnerability Down. Only a tank holding exactly one of them moves,
// and only while that one has the buff: away from the ones tethered to it and from the nearest other one.
sealed class PullApart(BossModule module) : BossComponent(module)
{
    private readonly List<Actor> _adds = module.Enemies((uint)OID.Gigas);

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

[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "The Combat Reborn Team", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 550, NameID = 7223)]
public class A22Belias(WorldState ws, Actor primary) : BossModule(ws, primary, new(-200f, -541f), new ArenaBoundsSquare(30f));
