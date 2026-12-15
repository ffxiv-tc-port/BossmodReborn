namespace BossMod.Endwalker.Raid.P6NHegemone;

// 本檔契約：AID 列舉＝模組認領（有元件處理，或純演出）；列舉以外的敵方讀條由 UnclaimedCastAOEs 照後備猜法畫。
// 沒有台服錄影：機制照上游；形狀已逐招對過台服 Action 表。場地＝(100,100) 半邊 20 正方形，台服靜態碰撞地板蓋得住。
public enum OID : uint
{
    Boss = 0x3A35, // R10.010, x1
    Helper = 0x233C, // R0.500, x25, Helper type
    Parasitos = 0x3A36, // R1.000, x8
    PolyQuadrant = 0x3AD9, // R1.000, x4, sits on a 2x2 quadrant centre, tethered for aetherial exchange
    ParasitosCaster = 0x3AEA, // R0.500, x8, casts reek havoc from an infected player's position
    ActorFEC1D = 0xFEC1D, // R0.500, x1, EventNpc type
    ActorFEC1E = 0xFEC1E, // R0.500, x1, EventNpc type
    Exit = 0x1E850B, // R0.500, x1, EventObj type
    Actor1E8536 = 0x1E8536, // R2.000, x1, EventObj type
}

public enum AID : uint
{
    AutoAttack = 30795, // Boss->player, no cast, single-target
    Teleport = 30796, // Boss->location, no cast, single-target
    AetherialExchange = 30797, // Boss->self, 3.0s cast, single-target, visual (next polyominoid has swap tethers)
    HemitheossDarkIV = 30798, // Boss->self, 5.0s cast, range 60 circle, raidwide
    Transmission = 30799, // Boss->self, 5.0s cast, single-target, visual (tethered players get glossomorph)
    AethericPolyominoid = 30803, // Boss->self, 4.0s cast, single-target, visual (quadrant markers appear)
    PolyominoidVisual = 30804, // Helper->self, no cast, single-target
    PolyominousDarkIV = 30805, // Helper->self, 1.0s cast, range 10 width 10 rect, cell explosion
    PolyominoidSigma = 30806, // Boss->self, 4.0s cast, single-target, visual (quadrant markers appear)
    ChorosIxouFrontBack = 30807, // Boss->self, 4.5+0.5s cast, single-target, visual
    ChorosIxouSides = 30808, // Boss->self, 4.5+0.5s cast, single-target, visual
    ChorosIxouFrontBackAOE = 30809, // Helper->self, 5.0s cast, range 40 90-degree cone
    ChorosIxouSidesAOE = 30810, // Helper->self, 5.0s cast, range 40 90-degree cone
    Synergy = 30811, // Boss->self, 4.3+0.7s cast, single-target, visual (double tankbuster)
    SynergyAOE1 = 30812, // Helper->player, 5.0s cast, range 5 circle, tankbuster
    SynergyAOE2 = 30813, // Helper->player, 5.0s cast, range 5 circle, tankbuster
    DarkAshes = 30814, // Boss->self, 4.0s cast, single-target, visual (spreads)
    DarkAshesAOE = 30815, // Helper->player, 8.0s cast, range 6 circle spread
    ReekHavoc = 31213, // ParasitosCaster->self, 3.4s cast, range 60 30-degree cone, from an infected player's facing
    StropheIxou = 31249, // Boss->self, 5.0s cast, single-target, visual (rotating front/back cones)
    StropheIxouRest = 31251, // Boss->self, no cast, single-target
    PathogenicCellsFirst = 31252, // Helper->self, 5.0s cast, range 40 45-degree cone, boss front
    ChelicVectorFirst = 31253, // Helper->self, 5.0s cast, range 40 45-degree cone, boss back
    PathogenicCellsRest = 31254, // Helper->self, no cast, range 40 45-degree cone
    ChelicVectorRest = 31255, // Helper->self, no cast, range 40 45-degree cone
}

public enum SID : uint
{
    Glossomorph = 3314, // none->player, extra=0x0, snake infection, becomes a stun and a forward cone when it runs out
    OutOfControl = 3316, // none->player, extra=0x0, stun
}

public enum IconID : uint
{
    DarkAshes = 101, // player
    StropheRotateCCW = 167, // Boss, cones turn -45 degrees per hit
    StropheRotateCW = 168, // Boss, cones turn +45 degrees per hit
    Synergy = 343, // player
    Transmission = 354, // player
}

public enum TetherID : uint
{
    PolyExchange = 207, // PolyQuadrant->PolyQuadrant
    Transmission = 208, // player->Boss
}

sealed class HemitheossDarkIV(BossModule module) : Components.RaidwideCast(module, (uint)AID.HemitheossDarkIV);
sealed class ChorosIxou(BossModule module) : Components.SimpleAOEGroups(module, [(uint)AID.ChorosIxouFrontBackAOE, (uint)AID.ChorosIxouSidesAOE], new AOEShapeCone(40f, 45f.Degrees()));
sealed class ReekHavoc(BossModule module) : Components.SimpleAOEs(module, (uint)AID.ReekHavoc, new AOEShapeCone(60f, 15f.Degrees()));
sealed class SynergyAOE1(BossModule module) : Components.BaitAwayCast(module, (uint)AID.SynergyAOE1, 5f, tankbuster: true);
sealed class SynergyAOE2(BossModule module) : Components.BaitAwayCast(module, (uint)AID.SynergyAOE2, 5f, tankbuster: true);
sealed class DarkAshes(BossModule module) : Components.SpreadFromCastTargets(module, (uint)AID.DarkAshesAOE, 6f);

sealed class Polyominoid(BossModule module) : Components.GenericAOEs(module, (uint)AID.PolyominousDarkIV)
{
    private enum Marker { None, Plus, Cross, Full }

    private readonly Marker[] _markers = new Marker[4];
    private readonly List<(Actor from, Actor to)> _tethers = [];
    private DateTime _activation;
    // 地圖效果沒對上（一個方格都沒預測到）時，退回沒有這個元件時的畫法：照台服 Action 表的形狀畫實際讀條。
    private readonly List<AOEInstance> _castFallback = [];

    private static readonly AOEShapeRect _shape = new(5f, 5f, 5f);
    private static readonly AOEShapeRect _castShape = new(10f, 5f);

    private readonly List<AOEInstance> _aoesBuffer = [];
    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor)
    {
        _aoesBuffer.Clear();
        var markers = (Marker[])_markers.Clone();
        foreach (var (from, to) in _tethers)
        {
            var q1 = QuadrantIndex(from.Position);
            var q2 = QuadrantIndex(to.Position);
            (markers[q1], markers[q2]) = (markers[q2], markers[q1]);
        }

        for (var q = 0; q < 4; ++q)
        {
            var x0 = (q & 1) * 2;
            var z0 = (q >> 1) * 2;
            foreach (var (dx, dz) in Cells(markers[q]))
            {
                _aoesBuffer.Add(new(_shape, Arena.Center + new WDir(-15f + 10f * (x0 + dx), -15f + 10f * (z0 + dz)), default, _activation));
            }
        }
        _aoesBuffer.AddRange(_castFallback);
        return CollectionsMarshal.AsSpan(_aoesBuffer);
    }

    public override void OnEventEnvControl(byte index, uint state)
    {
        if (index is < 1 or > 4)
        {
            return;
        }
        var marker = state switch
        {
            0x00020001u or 0x00100001u => Marker.Plus,
            0x00400020u or 0x00800020u => Marker.Cross,
            0x02000100u or 0x04000100u => Marker.Full,
            _ => Marker.None
        };
        if (marker == Marker.None)
        {
            return;
        }
        _markers[index - 1] = marker;
        if (state is 0x00020001u or 0x00400020u or 0x02000100u)
        {
            _activation = WorldState.FutureTime(8.1d);
        }
    }

    public override void OnTethered(Actor source, ActorTetherInfo tether)
    {
        if (tether.ID == (uint)TetherID.PolyExchange && WorldState.Actors.Find(tether.Target) is Actor target)
        {
            _tethers.Add((source, target));
        }
    }

    public override void OnUntethered(Actor source, ActorTetherInfo tether)
    {
        if (tether.ID == (uint)TetherID.PolyExchange)
        {
            _tethers.RemoveAll(t => t.from == source);
        }
    }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == WatchedAction)
        {
            _activation = Module.CastFinishAt(spell);
            if (Array.TrueForAll(_markers, static m => m == Marker.None))
            {
                _castFallback.Add(new(_castShape, spell.LocXZ, spell.Rotation, _activation, actorID: caster.InstanceID));
            }
        }
    }

    public override void OnCastFinished(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == WatchedAction)
        {
            _castFallback.RemoveAll(a => a.ActorID == caster.InstanceID);
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == WatchedAction)
        {
            ++NumCasts;
            Array.Fill(_markers, Marker.None);
            _tethers.Clear();
        }
    }

    private int QuadrantIndex(WPos pos) => (pos.Z > Arena.Center.Z ? 2 : 0) + (pos.X > Arena.Center.X ? 1 : 0);

    private static (int, int)[] Cells(Marker marker) => marker switch
    {
        Marker.Plus => [(0, 0), (1, 1)],
        Marker.Cross => [(1, 0), (0, 1)],
        Marker.Full => [(0, 0), (1, 0), (0, 1), (1, 1)],
        _ => []
    };
}

sealed class Transmission(BossModule module) : Components.GenericAOEs(module)
{
    private readonly DateTime[] _expire = new DateTime[PartyState.MaxPartySize];
    private BitMask _infected;
    private BitMask _stunned;

    private static readonly AOEShapeCone _shape = new(60f, 15f.Degrees());

    private readonly List<AOEInstance> _aoesBuffer = [];
    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor)
    {
        _aoesBuffer.Clear();
        var affected = _infected | _stunned;
        foreach (var (i, p) in Raid.WithSlot(true))
        {
            if (affected[i] && i != slot && (_stunned[i] || (_expire[i] - WorldState.CurrentTime).TotalSeconds < 3d))
            {
                _aoesBuffer.Add(new(_shape, p.Position, p.Rotation, _expire[i].AddSeconds(4.9d)));
            }
        }
        return CollectionsMarshal.AsSpan(_aoesBuffer);
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        base.AddHints(slot, actor, hints);
        if (_infected[slot])
        {
            var anyInCone = false;
            foreach (var p in Raid.WithoutSlot())
            {
                if (p != actor && _shape.Check(p.Position, actor.Position, actor.Rotation))
                {
                    anyInCone = true;
                    break;
                }
            }
            hints.Add("Face away from raid!", anyInCone);
        }
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        base.AddAIHints(slot, actor, assignment, hints);
        if (_infected[slot])
        {
            foreach (var p in Raid.WithoutSlot())
            {
                if (p != actor)
                {
                    hints.ForbiddenDirections.Add((Angle.FromDirection(p.Position - actor.Position), 15f.Degrees(), _expire[slot]));
                }
            }
        }
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        if (_infected[pcSlot] || _stunned[pcSlot])
        {
            _shape.Outline(Arena, pc.Position, pc.Rotation);
        }
    }

    public override void OnStatusGain(Actor actor, ActorStatus status)
    {
        if (Raid.FindSlot(actor.InstanceID) is var slot && slot < 0)
        {
            return;
        }
        switch (status.ID)
        {
            case (uint)SID.Glossomorph:
                _infected.Set(slot);
                _expire[slot] = status.ExpireAt;
                break;
            case (uint)SID.OutOfControl:
                _infected.Clear(slot);
                _stunned.Set(slot);
                break;
        }
    }

    public override void OnStatusLose(Actor actor, ActorStatus status)
    {
        if (status.ID is (uint)SID.Glossomorph or (uint)SID.OutOfControl && Raid.FindSlot(actor.InstanceID) is var slot && slot >= 0)
        {
            if (status.ID == (uint)SID.Glossomorph)
            {
                _infected.Clear(slot);
            }
            else
            {
                _stunned.Clear(slot);
            }
        }
    }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.ReekHavoc)
        {
            _stunned.Reset();
        }
    }
}

sealed class StropheIxou(BossModule module) : Components.GenericRotatingAOE(module)
{
    private Angle _increment;

    private static readonly AOEShapeCone _shape = new(40f, 22.5f.Degrees());

    public override void OnEventIcon(Actor actor, uint iconID, ulong targetID)
    {
        _increment = iconID switch
        {
            (uint)IconID.StropheRotateCCW => -45f.Degrees(),
            (uint)IconID.StropheRotateCW => 45f.Degrees(),
            _ => _increment
        };
        var sequences = CollectionsMarshal.AsSpan(Sequences);
        for (var i = 0; i < sequences.Length; ++i)
        {
            ref var s = ref sequences[i];
            if (s.Increment == default)
            {
                s.Increment = _increment;
            }
        }
    }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID is (uint)AID.PathogenicCellsFirst or (uint)AID.ChelicVectorFirst)
        {
            Sequences.Add(new(_shape, spell.LocXZ, spell.Rotation, _increment, Module.CastFinishAt(spell), 1.6d, 8));
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        var rot = spell.Action.ID switch
        {
            (uint)AID.PathogenicCellsFirst or (uint)AID.PathogenicCellsRest => spell.Rotation,
            (uint)AID.ChelicVectorFirst or (uint)AID.ChelicVectorRest => spell.Rotation + 180f.Degrees(),
            _ => (Angle?)null
        };
        if (rot == null || Sequences.Count == 0)
        {
            return;
        }

        var index = 0;
        var best = float.MaxValue;
        for (var i = 0; i < Sequences.Count; ++i)
        {
            var d = MathF.Abs((Sequences[i].Rotation - rot.Value).Normalized().Rad);
            if (d < best)
            {
                best = d;
                index = i;
            }
        }
        ref var s = ref Sequences.Ref(index);
        if (s.Increment == default && s.NumRemainingCasts < 8)
        {
            s.Increment = (rot.Value - s.Rotation + s.Increment).Normalized();
        }
        s.Rotation = rot.Value;
        AdvanceSequence(index, WorldState.CurrentTime);
        _increment = default;
    }
}

sealed class P6NHegemoneStates : StateMachineBuilder
{
    public P6NHegemoneStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<HemitheossDarkIV>()
            .ActivateOnEnter<Polyominoid>()
            .ActivateOnEnter<ChorosIxou>()
            .ActivateOnEnter<Transmission>()
            .ActivateOnEnter<ReekHavoc>()
            .ActivateOnEnter<StropheIxou>()
            .ActivateOnEnter<SynergyAOE1>()
            .ActivateOnEnter<SynergyAOE2>()
            .ActivateOnEnter<DarkAshes>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}

[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "Nonu (ported from upstream and modified by LTS), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 880, NameID = 11381)]
public sealed class P6NHegemone(WorldState ws, Actor primary) : BossModule(ws, primary, new(100f, 100f), new ArenaBoundsSquare(20f));
