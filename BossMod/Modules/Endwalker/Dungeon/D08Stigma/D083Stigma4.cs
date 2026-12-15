namespace BossMod.Endwalker.Dungeon.D08Stigma.D083Stigma4;

public enum OID : uint
{
    Boss = 0x3428, // R6.990, x1
    OmegaFrame = 0x342A, // R8.995, x0 (spawn during fight)
    HybridDragon = 0x342B, // R5.000, x0 (spawn during fight)
    ProtoRocketPunch = 0x3429, // R2.500, x0 (spawn during fight)
    Helper = 0x233C
}

public enum AID : uint
{
    AITakeover = 25641, // Boss->self, 5.0s cast, single-target
    AtomicRay = 25654, // Boss->self, 5.0s cast, range 50 circle //Raidwide

    ElectromagneticReleaseInVisual = 25649, // Boss->self, no cast, single-target
    ElectromagneticReleaseIn = 25650, // Helper->self, 10.0s cast, range 7-60 donut
    ElectromagneticReleaseOutVisual = 25651, // Boss->self, no cast, single-target
    ElectromagneticReleaseOut = 25652, // Helper->self, 10.0s cast, range 16 circle

    FireBreath = 25646, // HybridDragon->self, 7.0s cast, range 40 120-degree cone

    Mindhack = 25648, // Boss->self, 5.0s cast, range 50 circle //Raidwide and forced march
    MultiAITakeover = 27723, // Boss->self, 5.0s cast, single-target

    Plasmafodder = 25653, // Helper->player, no cast, single-target

    ProtoWaveCannon1 = 25642, // OmegaFrame->self, 7.0s cast, range 60 180-degree cone
    ProtoWaveCannon2 = 25643, // OmegaFrame->self, 7.0s cast, range 60 180-degree cone

    Rush = 25645, // ProtoRocketPunch->location, 5.0s cast, width 5 rect charge

    SelfDestructOmega = 25644, // OmegaFrame->self, 15.0s cast, range 60 circle
    SelfDestructDragon = 25647, // HybridDragon->self, 15.0s cast, range 60 circle

    Touchdown = 26873 // HybridDragon->self, 2.0s cast, range 7 circle
}

public enum SID : uint
{
    AboutFace = 1959, // Boss->player, extra=0x0
    ForwardMarch = 1958, // Boss->player, extra=0x0
    RightFace = 1961, // Boss->player, extra=0x0
    LeftFace = 1960 // Boss->player, extra=0x0
}

class MindhackRaidwide(BossModule module) : Components.RaidwideCast(module, (uint)AID.Mindhack);
// 方向狀態到期時依當下面向轉向、強制前進 2 秒（實測 10～12 碼）。電磁釋放在那之後才結算時，危險看的是落點：
// 先站到「有面向能走進安全處」的距離，到期前用面向限制轉向。
sealed class Mindhack(BossModule module) : Components.StatusDrivenForcedMarch(module, 2f, (uint)SID.ForwardMarch, (uint)SID.AboutFace, (uint)SID.LeftFace, (uint)SID.RightFace, activationLimit: 8f)
{
    private const float MinMarch = 10f, MaxMarch = 12f;
    private const float InSafe = 6.5f, OutSafe = 16.5f; // 落點離圓心：甜甜圈內徑 7、圓半徑 16，各留半個身位
    private const int Samples = 72;
    private static readonly Angle step = (360f / Samples).Degrees();
    private ElectromagneticReleaseIn? _in;
    private ElectromagneticReleaseOut? _out;

    public bool DefersRelease(Actor actor, DateTime releaseAt)
    {
        var s = State.GetValueOrDefault(actor.InstanceID);
        return s != null && s.PendingMoves.Count != 0 && s.PendingMoves[0].activation < releaseAt;
    }

    private static WPos? FirstAfter(Components.SimpleAOEs? comp, DateTime after)
    {
        if (comp == null)
            return null;
        var casters = CollectionsMarshal.AsSpan(comp.Casters);
        for (var i = 0; i < casters.Length; ++i)
            if (casters[i].Activation > after)
                return casters[i].Origin;
        return null;
    }

    private (WPos? donut, WPos? circle) ReleasesAfter(DateTime t)
    {
        _in ??= Module.FindComponent<ElectromagneticReleaseIn>();
        _out ??= Module.FindComponent<ElectromagneticReleaseOut>();
        return (FirstAfter(_in, t), FirstAfter(_out, t));
    }

    private bool LandingUnsafe(WPos pos, WPos? donut, WPos? circle)
        => !Module.InBounds(pos) || donut is { } d && !pos.InCircle(d, InSafe) || circle is { } c && pos.InCircle(c, OutSafe);

    public override bool DestinationUnsafe(int slot, Actor actor, WPos pos)
    {
        var (donut, circle) = ReleasesAfter(WorldState.CurrentTime);
        return LandingUnsafe(pos, donut, circle);
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        var s = State.GetValueOrDefault(actor.InstanceID);
        if (s == null || s.PendingMoves.Count == 0)
            return;
        var move = s.PendingMoves[0];
        var (donut, circle) = ReleasesAfter(move.activation);
        // 站位範圍保證「朝圓心或背對圓心走」不論走 10 或 12 碼都落在安全處
        if (donut is { } d)
            hints.AddForbiddenZone(ShapeDistance.InvertedDonut(d, MaxMarch - InSafe + 0.5f, MinMarch + InSafe - 0.5f), move.activation);
        if (circle is { } c)
            hints.AddForbiddenZone(ShapeDistance.Circle(c, OutSafe - MinMarch + 0.5f), move.activation);

        var pos = actor.Position;
        Span<bool> bad = stackalloc bool[Samples];
        var start = -1;
        var any = false;
        for (var i = 0; i < Samples; ++i)
        {
            var dir = (i * step + move.dir).ToDirection();
            bad[i] = LandingUnsafe(pos + MinMarch * dir, donut, circle) || LandingUnsafe(pos + MaxMarch * dir, donut, circle);
            any |= bad[i];
            if (!bad[i] && start < 0)
                start = i;
        }
        if (!any || start < 0)
            return; // 每個面向都安全＝不必轉；每個面向都不安全＝轉向救不了，交給站位範圍
        var run = 0;
        for (var k = 1; k <= Samples; ++k)
        {
            var i = (start + k) % Samples;
            if (bad[i])
            {
                ++run;
                continue;
            }
            if (run != 0)
            {
                var first = start + k - run;
                hints.ForbiddenDirections.Add(((first + 0.5f * (run - 1)) * step, 0.5f * run * step, move.activation));
                run = 0;
            }
        }
    }
}

// 強制移動會在結算前開始的人，危險要看走完的落點（由 Mindhack 處理），這裡不再把他拉向現在的安全處。
class ElectromagneticRelease(BossModule module, uint aid, AOEShape shape) : Components.SimpleAOEs(module, aid, shape)
{
    private Mindhack? _march;

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        _march ??= Module.FindComponent<Mindhack>();
        if (Casters.Count != 0 && _march != null && _march.DefersRelease(actor, Casters[0].Activation))
            return;
        base.AddAIHints(slot, actor, assignment, hints);
    }
}

sealed class ElectromagneticReleaseIn(BossModule module) : ElectromagneticRelease(module, (uint)AID.ElectromagneticReleaseIn, new AOEShapeDonut(7f, 60f));
sealed class ElectromagneticReleaseOut(BossModule module) : ElectromagneticRelease(module, (uint)AID.ElectromagneticReleaseOut, new AOEShapeCircle(16f));

class FireBreath(BossModule module) : Components.SimpleAOEs(module, (uint)AID.FireBreath, new AOEShapeCone(40f, 60f.Degrees()));
class Touchdown(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Touchdown, 7f);

class ProtoWaveCannon(BossModule module) : Components.SimpleAOEGroups(module, [(uint)AID.ProtoWaveCannon1, (uint)AID.ProtoWaveCannon2], new AOEShapeCone(60f, 90f.Degrees()));
class Rush(BossModule module) : Components.ChargeAOEs(module, (uint)AID.Rush, 2.5f);

class SelfDestructOmega(BossModule module) : Components.RaidwideCast(module, (uint)AID.SelfDestructOmega);
class SelfDestructDragon(BossModule module) : Components.RaidwideCast(module, (uint)AID.SelfDestructDragon);
class AtomicRay(BossModule module) : Components.RaidwideCast(module, (uint)AID.AtomicRay);

class D083Stigma4States : StateMachineBuilder
{
    public D083Stigma4States(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<MindhackRaidwide>()
            .ActivateOnEnter<Mindhack>()
            .ActivateOnEnter<ElectromagneticReleaseIn>()
            .ActivateOnEnter<ElectromagneticReleaseOut>()
            .ActivateOnEnter<FireBreath>()
            .ActivateOnEnter<Touchdown>()
            .ActivateOnEnter<ProtoWaveCannon>()
            .ActivateOnEnter<Rush>()
            .ActivateOnEnter<SelfDestructOmega>()
            .ActivateOnEnter<SelfDestructDragon>()
            .ActivateOnEnter<AtomicRay>();
    }
}

[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "The Combat Reborn Team", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 784, NameID = 10404)]
public class D083Stigma4(WorldState ws, Actor primary) : BossModule(ws, primary, new(0, 2.5f), new ArenaBoundsSquare(20));
