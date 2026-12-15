using BossMod.RealmReborn.Alliance;

namespace BossMod.Shadowbringers.Alliance.A13Engels;

// 換場：讀條結束時要站在北牆前的發光台上，被彈到第二個場地。玩家真的到了第二場才換小地圖，彈射途中安全台照留。
class DemolishStructureArenaChange(BossModule module) : Components.GenericAOEs(module)
{
    private static readonly AOEShapeRect square = new(2.5f, 2.5f, 2.5f, InvertForbiddenZone: true);
    private const float SecondArenaEdge = 755f;
    private AOEInstance? _aoe;
    private bool _launching;
    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => Utils.ZeroOrOne(ref _aoe);

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if ((AID)spell.Action.ID == AID.DemolishStructure2 && Arena.Center == A13MarxEngels.StartingArenaCenter)
            _aoe = new(square, A13MarxEngels.TransitionSpot, activation: Module.CastFinishAt(spell), color: Colors.SafeFromAOE);
    }

    public override void OnEventEnvControl(byte index, uint state)
    {
        if (state == 0x00020001 && index == 0x0B && Arena.Center == A13MarxEngels.StartingArenaCenter)
            _launching = true;
    }

    public override void Update()
    {
        if (!_launching)
            return;
        var boss = Module.PrimaryActor;
        if (Raid.Player() is { } pc && pc.Position.Z >= SecondArenaEdge || boss.IsTargetable && boss.Position.Z >= SecondArenaEdge)
        {
            Arena.Center = A13MarxEngels.SecondArenaCenter;
            Arena.Bounds = A13MarxEngels.StartingBounds;
            _aoe = null;
            _launching = false;
        }
    }
}

// 擴散燃燒飛彈後南半場起火，只剩北半場；馬克思夾擊後再被雙手夾成中央 30×30，到場地狀態解除為止。
sealed class SaturationBombingArenaChange(BossModule module) : BossComponent(module)
{
    private static readonly ArenaBoundsRect half = new(30f, 15f);
    private static readonly ArenaBoundsSquare crushed = new(15f);

    private bool Shrunk => Arena.Bounds == half || Arena.Bounds == crushed;

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        switch (spell.Action.ID)
        {
            case (uint)AID.IncendiarySaturationBombing2 when !Shrunk:
                Arena.Center += new WDir(default, -15f);
                Arena.Bounds = half;
                break;
            case (uint)AID.MarxCrush when Arena.Bounds == half:
                Arena.Bounds = crushed;
                break;
        }
    }

    public override void OnEventEnvControl(byte index, uint state)
    {
        if (index == 0x0C && state == 0x00080004 && Shrunk)
        {
            Arena.Center += new WDir(default, 15f);
            Arena.Bounds = A13MarxEngels.StartingBounds;
        }
    }
}

// 馬克思打擊／擴散燃燒飛彈：首領先讀 5.7 秒（燃燒飛彈 2.7 秒）的視覺讀條，結束後 Helper 才讀 0.2～1.3 秒的真判定。
// 從視覺讀條開始就照首領位置與面向畫出對應的判定（位置、時差都是相對首領量的）；Helper 讀條開始後改用它的實際位置與時刻。
// 同一個視覺讀條帶兩段判定時，只把先到的一段交給 AI、後一段只預告。
sealed class BossVisualAOEs(BossModule module) : Components.GenericAOEs(module)
{
    private static readonly AOEShapeRect half = new(60f, 15f), front = new(30f, 30f), back = new(35f, 30f), side = new(60f, 10f), saturation = new(30f, 30f);

    private readonly record struct Part(uint AID, AOEShape Shape, WDir Offset, float RotDeg, double Delay);

    private static Part[]? PartsFor(uint visual) => visual switch
    {
        (uint)AID.MarxSmashVisual1 => [new((uint)AID.MarxSmash1, half, new(15f, default), default, 1.9d)],
        (uint)AID.MarxSmashVisual2 => [new((uint)AID.MarxSmash2, half, new(-15f, default), default, 1.9d)],
        (uint)AID.MarxSmashVisual3 => [new((uint)AID.MarxSmash4, front, default, default, 1.85d), new((uint)AID.MarxSmash3, half, default, default, 6.65d)],
        (uint)AID.MarxSmashVisual5 => [new((uint)AID.MarxSmash5, back, new(default, 25f), default, 1.85d),
            new((uint)AID.MarxSmash6, side, new(-15f, 60f), 180f, 6.65d), new((uint)AID.MarxSmash7, side, new(15f, 60f), 180f, 6.65d)],
        (uint)AID.IncendiarySaturationBombing1 => [new((uint)AID.IncendiarySaturationBombing2, saturation, new(default, 30f), default, 6.3d)],
        _ => null
    };

    private static AOEShape? ShapeFor(uint aid) => aid switch
    {
        (uint)AID.MarxSmash1 or (uint)AID.MarxSmash2 or (uint)AID.MarxSmash3 => half,
        (uint)AID.MarxSmash4 => front,
        (uint)AID.MarxSmash5 => back,
        (uint)AID.MarxSmash6 or (uint)AID.MarxSmash7 => side,
        (uint)AID.IncendiarySaturationBombing2 => saturation,
        _ => null
    };

    private readonly List<(uint AID, AOEInstance AOE)> _pending = new(4);
    private readonly List<AOEInstance> _aoes = new(4);

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        var id = spell.Action.ID;
        if (PartsFor(id) is { } parts)
        {
            var finish = Module.CastFinishAt(spell);
            var origin = caster.Position;
            var rot = caster.Rotation;
            for (var i = 0; i < parts.Length; ++i)
            {
                ref readonly var p = ref parts[i];
                _pending.Add((p.AID, new(p.Shape, origin + p.Offset.Rotate(rot), rot + p.RotDeg.Degrees(), finish.AddSeconds(p.Delay))));
            }
        }
        else if (ShapeFor(id) is { } shape)
        {
            var aoe = new AOEInstance(shape, spell.LocXZ, spell.Rotation, Module.CastFinishAt(spell));
            var idx = _pending.FindIndex(e => e.AID == id);
            if (idx >= 0)
                _pending[idx] = (id, aoe);
            else
                _pending.Add((id, aoe));
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        var id = spell.Action.ID;
        if (ShapeFor(id) == null)
            return;
        var idx = _pending.FindIndex(e => e.AID == id);
        if (idx >= 0)
            _pending.RemoveAt(idx);
    }

    public override void Update()
    {
        _aoes.Clear();
        var now = WorldState.CurrentTime;
        for (var i = _pending.Count - 1; i >= 0; --i)
            if ((now - _pending[i].AOE.Activation).TotalSeconds > 1.5d)
                _pending.RemoveAt(i); // 判定沒來（首領被打斷、換場）就收回
        var count = _pending.Count;
        if (count == 0)
            return;
        var first = DateTime.MaxValue;
        for (var i = 0; i < count; ++i)
            if (_pending[i].AOE.Activation < first)
                first = _pending[i].AOE.Activation;
        var hasLater = false;
        for (var i = 0; i < count; ++i)
            hasLater |= (_pending[i].AOE.Activation - first).TotalSeconds > 1d;
        for (var i = 0; i < count; ++i)
        {
            var aoe = _pending[i].AOE;
            var imminent = (aoe.Activation - first).TotalSeconds <= 1d;
            aoe.Risky = imminent;
            aoe.Color = imminent && hasLater ? Colors.Danger : default;
            _aoes.Add(aoe);
        }
    }
}
sealed class ArmLaser(BossModule module) : Components.SimpleAOEs(module, (uint)AID.ArmLaser, new AOEShapeCone(30f, 45f.Degrees()));
sealed class MarxThrust(BossModule module) : Components.SimpleAOEs(module, (uint)AID.MarxThrust2, new AOEShapeRect(30f, 10f));

// 廣擴散雷射：首領瞬發 18240 約 2.1 秒後 Helper 放全場的 18241（兩者都沒有讀條）。
sealed class WideAngleDiffuseLaser(BossModule module) : Components.RaidwideInstant(module, (uint)AID.WideAngleDiffuseLaser2, 2.1d)
{
    protected override uint PredictedSourceAction => WatchedAction;

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.WideAngleDiffuseLaser1)
            Activation = WorldState.FutureTime(Delay);
        else
            base.OnEventCast(caster, spell);
    }
}

class MarxCrush(BossModule module) : Components.SimpleAOEs(module, (uint)AID.MarxCrush, new AOEShapeRect(15, 15));

// 換場後才有：馬克思左右手讀 11.7 秒的碾輪夾擊（各自往內 20 碼、寬 30），讀條期間要打倒雙手。
sealed class CrushingWheel(BossModule module) : Components.SimpleAOEs(module, (uint)AID.CrushingWheel2, new AOEShapeRect(20f, 15f));

// 換場後才有：馬克思夾擊判定後約 1.9 秒起，兩個 Helper 同時放全場的放熱攻擊，每 7 秒一次、共 3 次，都沒有讀條。
sealed class RadiateHeat(BossModule module) : Components.RaidwideInstant(module, (uint)AID.RadiateHeat, 7d)
{
    private const double FirstDelay = 1.9d;
    private const int Waves = 3;
    private int _waves;
    private DateTime _lastWave;

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.MarxCrush)
        {
            _waves = 0;
            Activation = WorldState.FutureTime(FirstDelay);
        }
        else if (spell.Action.ID == WatchedAction && (WorldState.CurrentTime - _lastWave).TotalSeconds > 1d) // 兩個 Helper 同一刻各放一次，只算一波
        {
            _lastWave = WorldState.CurrentTime;
            ++NumCasts;
            Activation = ++_waves < Waves ? WorldState.FutureTime(Delay) : default;
        }
    }

    // 雙手提早被打倒時第 3 波不會來：預告過期就收掉，不留著過去的時間。
    public override void Update()
    {
        if (Activation != default && (WorldState.CurrentTime - Activation).TotalSeconds > 1.5d)
            Activation = default;
    }
}

class PrecisionGuidedMissile2(BossModule module) : Components.BaitAwayCast(module, (uint)AID.PrecisionGuidedMissile2, 6f, tankbuster: true);

// 雷射照射：讀條那一下之後同一道線再連續打 4 下（沒有讀條），打完才能站回去。
sealed class LaserSight(BossModule module) : Components.GenericAOEs(module, (uint)AID.LaserSight1)
{
    private static readonly AOEShapeRect rect = new(100f, 10f);
    private const int Hits = 5;
    private AOEInstance? _aoe;

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => Utils.ZeroOrOne(ref _aoe);

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == WatchedAction)
        {
            NumCasts = 0;
            _aoe = new(rect, spell.LocXZ, spell.Rotation, Module.CastFinishAt(spell));
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (_aoe != null && spell.Action.ID is (uint)AID.LaserSight1 or (uint)AID.LaserSight2)
        {
            if (++NumCasts >= Hits)
                _aoe = null;
            else
                _aoe = _aoe!.Value with { Activation = WorldState.FutureTime(1d) };
        }
    }

    public override void Update()
    {
        if (_aoe != null && WorldState.CurrentTime > _aoe.Value.Activation.AddSeconds(3d))
            _aoe = null;
    }
}

// 燃燒飛彈：被點名的人約 5 秒後腳下定位、落彈，落點燒約 14 秒。
sealed class IncendiaryBombingSpread(BossModule module) : Components.SpreadFromIcon(module, (uint)IconID.Spreadmarker, (uint)AID.IncendiaryBombing2, 8f, 5.2d)
{
    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.IncendiaryBombing2)
            Spreads.Clear();
    }
}

sealed class IncendiaryBombingFire(BossModule module) : Components.VoidzoneAtCastTarget(module, 8f, (uint)AID.IncendiaryBombing2, GetVoidzones, 0.5d)
{
    private static IEnumerable<Actor> GetVoidzones(BossModule module) => module.Enemies((uint)OID.IncendiaryBomb).Where(z => z.EventState != 7);
}

// 能量擴散：地上的圈沒人踩就全場爆炸。哪一隊踩哪一座由玩家決定。
sealed class EnergyDispersal(BossModule module) : AllianceTowers(module)
{
    public override void OnActorCreated(Actor actor)
    {
        if (actor.OID == (uint)OID.EnergyDispersalTower)
            Towers.Add(new(actor.Position, 4f, 1, WorldState.FutureTime(12.1d)));
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.EnergyDispersal)
        {
            var pos = caster.Position;
            Towers.RemoveAll(t => t.Position.AlmostEqual(pos, 1f));
        }
        else if (spell.Action.ID == (uint)AID.EnergyBlast)
        {
            Towers.Clear();
        }
    }
}

sealed class Adds(BossModule module) : Components.AddsMulti(module, [(uint)OID.SmallBiped, (uint)OID.ReverseJointedGoliath]);
sealed class Hands(BossModule module) : Components.AddsMulti(module, [(uint)OID.MarxR, (uint)OID.MarxL], 2);

class DiffuseLaser(BossModule module) : Components.RaidwideCast(module, (uint)AID.DiffuseLaser);
class SurfaceMissile2(BossModule module) : Components.SimpleAOEs(module, (uint)AID.SurfaceMissile2, 6);

// 追蹤飛彈：第一場每人追 3 下、第二場 4 下（不含讀條那一下），每下往目標移動 6.5 碼。
sealed class GuidedMissile(BossModule module) : Components.StandardChasingAOEs(module, 6f, (uint)AID.GuidedMissile2, (uint)AID.GuidedMissile3, 6.5f, 1.1f, 4, true)
{
    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        MaxCasts = Arena.Center.Z > A13MarxEngels.TransitionSpot.Z ? 5 : 4;
        base.OnCastStarted(caster, spell);
    }

    public override void Update()
    {
        base.Update();
        // 下數比預期少時不留著最後一圈
        Chasers.RemoveAll(c => c.NextActivation.AddSeconds(1.5d) < WorldState.CurrentTime);
        if (Chasers.Count == 0)
            ExcludedTargets = default;
    }
}

[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "The Combat Reborn Team, ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 700, NameID = 9147)]
public class A13MarxEngels(WorldState ws, Actor primary) : BossModule(ws, primary, StartingArenaCenter, StartingBounds)
{
    public static readonly WPos TransitionSpot = new(900, 696.5f);
    public static readonly WPos StartingArenaCenter = new(900, 670);
    public static readonly WPos SecondArenaCenter = new(900, 785);
    public static readonly ArenaBoundsSquare StartingBounds = new(30);
}
