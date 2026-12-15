namespace BossMod.RealmReborn.Alliance.A24Xande;

class KnucklePress(BossModule module) : Components.SimpleAOEs(module, (uint)AID.KnucklePress, 10);
class BurningRave1(BossModule module) : Components.SimpleAOEs(module, (uint)AID.BurningRave1, 8);
class BurningRave2(BossModule module) : Components.SimpleAOEs(module, (uint)AID.BurningRave2, 8);

// 沒有讀條：以太地雷一出現就接著放
sealed class AncientQuake(BossModule module) : Components.RaidwideInstant(module, (uint)AID.AncientQuake, 1.7d)
{
    public override void Update()
    {
        if (Activation != default && WorldState.CurrentTime > Activation.AddSeconds(3d))
            Activation = default;
    }

    public override void OnActorCreated(Actor actor)
    {
        if (actor.OID == (uint)OID.AetherialMine && Activation == default)
            Activation = WorldState.FutureTime(Delay);
    }
}
class AncientQuaga(BossModule module) : Components.RaidwideCast(module, (uint)AID.AncientQuaga);
class AuraCannon(BossModule module) : Components.SimpleAOEs(module, (uint)AID.AuraCannon, new AOEShapeRect(64f, 5f));

// 三個分攤標記疊在一起、24 人全部站進去；落點會留下浮空圈，是古代大地槌的安全區。
// 刻意不用 Components.StackWithIcon：它叫三個被點的人互相避開，和實際打法相反。
sealed class Imperium(BossModule module) : BossComponent(module)
{
    private const float StackRadius = 6f;
    private const float PadRadius = 5f;
    private readonly List<Actor> _targets = [];
    private readonly List<WPos> _pads = [];
    private DateTime _stackAt;
    private DateTime _quagaAt;

    public override void Update()
    {
        if (_targets.Count != 0 && WorldState.CurrentTime > _stackAt.AddSeconds(3d))
            _targets.Clear();
    }

    public override void OnEventIcon(Actor actor, uint iconID, ulong targetID)
    {
        if (iconID != (uint)IconID.Stackmarker)
            return;
        _pads.Clear();
        _targets.Add(actor);
        _stackAt = WorldState.FutureTime(7.1d);
    }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.AncientQuaga)
            _quagaAt = Module.CastFinishAt(spell);
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.Imperium)
        {
            _targets.Clear();
            _pads.Add(spell.TargetXZ);
        }
        else if (spell.Action.ID == (uint)AID.AncientQuaga)
        {
            _quagaAt = default;
            _pads.Clear();
        }
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (_targets.Count != 0)
            hints.Add(Loc.T("Stack!"), !InAnyStack(actor));
        else if (_pads.Count != 0)
            hints.Add(Loc.T("Stand on a levitation pad!"), !_pads.Any(p => actor.Position.InCircle(p, PadRadius)));
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (_targets.Count != 0)
        {
            // 被點的人不動，由其他人靠過去
            if (!_targets.Contains(actor))
                hints.AddForbiddenZone(ShapeDistance.Intersection(_targets.Select(t => ShapeDistance.InvertedCircle(t.Position, StackRadius - 1f)).ToArray()), _stackAt);
            hints.AddPredictedDamage(Raid.WithSlot().Mask(), _stackAt, AIHints.PredictedDamageType.Shared);
        }
        else if (_pads.Count != 0)
        {
            var activation = _quagaAt != default ? _quagaAt : WorldState.FutureTime(5d);
            hints.AddForbiddenZone(ShapeDistance.Intersection(_pads.Select(p => ShapeDistance.InvertedCircle(p, PadRadius)).ToArray()), activation);
        }
    }

    public override void DrawArenaBackground(int pcSlot, Actor pc)
    {
        if (_targets.Count != 0)
            return;
        var count = _pads.Count;
        for (var i = 0; i < count; ++i)
            Arena.ZoneCircle(_pads[i], PadRadius, Colors.SafeFromAOE);
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        var count = _targets.Count;
        for (var i = 0; i < count; ++i)
            Arena.AddCircle(_targets[i].Position, StackRadius, Colors.Safe, 2f);
    }

    private bool InAnyStack(Actor actor)
    {
        var count = _targets.Count;
        for (var i = 0; i < count; ++i)
        {
            if (_targets[i] != actor && actor.Position.InCircle(_targets[i].Position, StackRadius))
                return true;
        }
        return count == 1 && _targets[0] == actor;
    }
}

// 以太地雷每一顆都要有人踩，沒人踩的那顆會打全體
sealed class AetherialMines(BossModule module) : AllianceTowers(module)
{
    public override void OnActorCreated(Actor actor)
    {
        if (actor.OID == (uint)OID.AetherialMine)
            Towers.Add(new(actor.Position, 3f, 1, WorldState.FutureTime(9.8d)));
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID is (uint)AID.AetherochemicalExplosion or (uint)AID.AetherochemicalReaction)
            Towers.RemoveAll(t => t.Position.AlmostEqual(caster.Position, 1f));
    }
}

sealed class Circles(BossModule module) : Components.AddsMulti(module, [(uint)OID.StarfallCircle, (uint)OID.StonefallCircle], 2);

[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "The Combat Reborn Team, Nonu (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 102, NameID = 2824)]
public class A24Xande(WorldState ws, Actor primary) : BossModule(ws, primary, new(-400, -200), new ArenaBoundsCircle(30f));

