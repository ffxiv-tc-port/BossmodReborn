namespace BossMod.RealmReborn.Alliance.A31AngraMainyu;

class DoubleVision(BossModule module) : Components.RaidwideCast(module, (uint)AID.DoubleVision);
// 判定的是 helper 與王同時開始、晚約 1.4 秒結束的 MortalGaze2（落點＝王的位置）；綁王的讀條會讓背對提示提早消失。
class MortalGaze(BossModule module) : Components.CastGaze(module, (uint)AID.MortalGaze2);
// 怪光線沒有讀條，判定方向＝王當下的面向＝朝王的目標。
class Stare(BossModule module) : Components.Cleave(module, (uint)AID.Stare, new AOEShapeRect(63.2f, 4f));
// 王的讀條本身打不到人；真正的判定是讀條結束後 helper 以頭上標記者為圓心放的 12 碼圓。
// 圈內人數是 2 的倍數（100級火光）或 3 的倍數（150級致死一擊）就打圈內所有人，其餘人數沒事 ⇒ 標記者自己一人最穩。
class Level100Flare(BossModule module) : Components.SpreadFromIcon(module, (uint)IconID.Level100Flare, (uint)AID.Level100Flare2, 12f, 4.8d);
class Level150Death(BossModule module) : Components.SpreadFromIcon(module, (uint)IconID.Level150Death, (uint)AID.Level150Death2, 12f, 4.7d);
class EyesOnMe(BossModule module) : Components.RaidwideCast(module, (uint)AID.EyesOnMe);
sealed class Paralyze(BossModule module) : Components.CastInterruptHint(module, (uint)AID.Paralyze, showNameInHint: true);
sealed class Adds(BossModule module) : Components.AddsMulti(module, [(uint)OID.FinalHourglass, (uint)OID.GrimReaper, (uint)OID.AngraMainyusDaewa], 1);

// 雙重視線讀完約 1 秒後，悲嘆視線打首領前半場、憤怒視線打後半場；身上有同名烙印的人被同一種打到＝致命。
sealed class Brands(BossModule module) : Components.GenericAOEs(module)
{
    private const double GazeDelay = 1d;
    private static readonly AOEShapeCone _half = new(60f, 90f.Degrees());
    private WPos _origin;
    private Angle _rotation;
    private DateTime _activation;

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor)
    {
        if (_activation == default)
            return [];
        if (actor.FindStatus((uint)SID.BrandOfTheSullen) != null)
            return new AOEInstance[1] { new(_half, _origin, _rotation, _activation) };
        if (actor.FindStatus((uint)SID.BrandOfTheIreful) != null)
            return new AOEInstance[1] { new(_half, _origin, _rotation + 180f.Degrees(), _activation) };
        return [];
    }

    public override void Update()
    {
        if (_activation != default && WorldState.CurrentTime > _activation.AddSeconds(2d))
            _activation = default;
    }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.DoubleVision)
        {
            _origin = caster.Position;
            _rotation = spell.Rotation;
            _activation = Module.CastFinishAt(spell, GazeDelay);
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID is (uint)AID.SullenGaze or (uint)AID.IrefulGaze)
            _activation = default;
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        var aoes = ActiveAOEs(slot, actor);
        if (aoes.Length == 0)
            return;
        var sullen = actor.FindStatus((uint)SID.BrandOfTheSullen) != null;
        hints.Add(sullen ? Loc.T("Stand behind the boss!") : Loc.T("Stand in front of the boss!"), aoes[0].Check(actor.Position));
    }
}

// 沙漏在場時四支指針每秒輪流亮；沙漏打完指針停住，約 6.4 秒後死神秒殺停住那一格（90 度扇形）。
sealed class Roulette(BossModule module) : Components.GenericAOEs(module, (uint)AID.Death)
{
    private const double StoppedAfter = 1.3d; // 亮超過輪替間隔＝已停住
    private const double ResolveAfter = 6.4d;
    private static readonly AOEShapeCone _quarter = new(40f, 45f.Degrees());
    private readonly List<Actor> _hourglasses = module.Enemies((uint)OID.FinalHourglass);
    private readonly AOEInstance[] _aoe = new AOEInstance[1];
    private Angle _lit;
    private DateTime _litAt;

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor)
    {
        if (_litAt == default || WorldState.CurrentTime < _litAt.AddSeconds(StoppedAfter))
            return [];
        _aoe[0] = new(_quarter, Arena.Center, _lit, _litAt.AddSeconds(ResolveAfter));
        return _aoe;
    }

    public override void Update()
    {
        if (_litAt != default && WorldState.CurrentTime > _litAt.AddSeconds(ResolveAfter + 3d))
            _litAt = default;
    }

    public override void OnActorEState(Actor actor, ushort state)
    {
        if (state != 0x8)
            return;
        Angle? dir = actor.OID switch
        {
            (uint)OID.RoulettePointerNE => 45f.Degrees(),
            (uint)OID.RoulettePointerSE => 135f.Degrees(),
            (uint)OID.RoulettePointerSW => -135f.Degrees(),
            (uint)OID.RoulettePointerNW => -45f.Degrees(),
            _ => null
        };
        if (dir is Angle d)
        {
            _lit = d;
            _litAt = WorldState.CurrentTime;
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == WatchedAction)
        {
            ++NumCasts;
            _litAt = default;
        }
    }

    public override void AddGlobalHints(GlobalHints hints)
    {
        var left = 0;
        var count = _hourglasses.Count;
        for (var i = 0; i < count; ++i)
        {
            if (_hourglasses[i].IsTargetable && !_hourglasses[i].IsDeadOrDestroyed)
                ++left;
        }
        if (left != 0)
            hints.Add(string.Format(Loc.T("Kill the hourglasses to stop the roulette ({0} left)"), left));
    }
}

// 死亡宣告 10 秒倒數，站上亮著的台子就解除；每 5 秒換一座亮。
// 物件座標在台子內側、不是台心：站在物件座標上解不掉，台心在場中央斜向各 8.5 碼。
sealed class DoomPads(BossModule module) : BossComponent(module)
{
    private const float Offset = 8.5f;
    private const float Radius = 2f;
    private WPos? _lit;

    public override void OnActorEState(Actor actor, ushort state)
    {
        if (state != 0x4)
            return;
        WDir? dir = actor.OID switch
        {
            (uint)OID.DoomPlatformNE => new(Offset, -Offset),
            (uint)OID.DoomPlatformNW => new(-Offset, -Offset),
            (uint)OID.DoomPlatformSE => new(Offset, Offset),
            (uint)OID.DoomPlatformSW => new(-Offset, Offset),
            _ => null
        };
        if (dir is WDir d)
            _lit = Arena.Center + d;
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (_lit is WPos pad && actor.FindStatus((uint)SID.Doom) != null)
            hints.Add(Loc.T("Go to glowing platform!"), !actor.Position.InCircle(pad, Radius));
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (_lit is WPos pad && actor.FindStatus((uint)SID.Doom) is ActorStatus doom)
            hints.AddForbiddenZone(ShapeDistance.InvertedCircle(pad, Radius), doom.ExpireAt);
    }

    public override void DrawArenaBackground(int pcSlot, Actor pc)
    {
        if (_lit is WPos pad && pc.FindStatus((uint)SID.Doom) != null)
            Arena.ZoneCircle(pad, Radius, Colors.SafeFromAOE);
    }
}

[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "The Combat Reborn Team, croizat (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 111, NameID = 3231)]
public class A31AngraMainyu(WorldState ws, Actor primary) : BossModule(ws, primary, new(-147f, 297f), new ArenaBoundsCircle(30f));
