namespace BossMod.Stormblood.Alliance.A21Famfrit;

class TidePod(BossModule module) : Components.SingleTargetCast(module, (uint)AID.TidePod);
class WaterIV(BossModule module) : Components.RaidwideCast(module, (uint)AID.WaterIV);
class Explosion(BossModule module) : Components.RaidwideCast(module, (uint)AID.Explosion);
class DarkeningDeluge(BossModule module) : Components.SimpleAOEs(module, (uint)AID.DarkeningDeluge, 8f);
class Tsunami9(BossModule module) : Components.SimpleKnockbacks(module, (uint)AID.Tsunami9, 15f, stopAtWall: true, kind: Kind.AwayFromOrigin);
class Materialize(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Materialize, 6f);
class DarkRain2(BossModule module) : Components.SimpleAOEs(module, (uint)AID.DarkRain2, 8f);
class DarkCannonade(BossModule module) : Components.StackTogether(module, (uint)IconID.DoritoStack, 5.1f);
class Adds(BossModule module) : Components.Adds(module, (uint)OID.DarkRain, 1);

class BrinyCannonade(BossModule module) : Components.SpreadFromIcon(module, (uint)IconID.Spreadmarker, (uint)AID.BrinyCannonade2, 6f, 5.2d)
{
    public override void Update()
    {
        base.Update();
        var limit = WorldState.FutureTime(-2d);
        Spreads.RemoveAll(s => s.Activation < limit);
    }
}

// 水瓶沿面向移動，沿路連放激流。
class DarkEwer(BossModule module) : Components.Voidzone(module, 6f, m => m.Enemies((uint)OID.DarkEwer).Where(e => !e.IsDead && e.EventState != 7), 4f);

// 大海嘯：王依讀條的種類朝固定方向噴 120 度，之後可能再接下一個方向；真正判定沒有讀條。
class TsunamiCone(BossModule module) : Components.GenericAOEs(module)
{
    private static readonly AOEShapeCone _shape = new(36.5f, 60f.Degrees());
    private readonly List<AOEInstance> _aoes = [];
    private int _hits;

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    private static Angle? Offset(uint aid) => aid switch
    {
        (uint)AID.Tsunami1 or (uint)AID.Tsunami5 => 180f.Degrees(),
        (uint)AID.Tsunami2 or (uint)AID.Tsunami7 => default(Angle),
        (uint)AID.Tsunami3 or (uint)AID.Tsunami8 => -90f.Degrees(),
        (uint)AID.Tsunami4 or (uint)AID.Tsunami6 => 90f.Degrees(),
        _ => null
    };

    private void Set(WPos origin, Angle direction, double delay)
    {
        _aoes.Clear();
        _aoes.Add(new(_shape, origin, direction, WorldState.FutureTime(delay)));
        _hits = 0;
    }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (Offset(spell.Action.ID) is { } offset)
            Set(caster.Position.Quantized(), spell.Rotation + offset, 11.2d);
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (Offset(spell.Action.ID) is { } offset)
        {
            Set(caster.Position.Quantized(), spell.Rotation + offset, 8.2d);
        }
        else if (spell.Action.ID == (uint)AID.Tsunami10)
        {
            ++NumCasts;
            Set(caster.Position.Quantized(), spell.Rotation, 0d);
        }
        else if (spell.Action.ID == (uint)AID.Tsunami11 && ++_hits >= 9)
        {
            _aoes.Clear();
            _hits = 0;
        }
    }

    public override void Update()
    {
        if (_aoes.Count != 0 && WorldState.CurrentTime > _aoes[0].Activation.AddSeconds(10d))
            _aoes.Clear();
    }
}

// 場地＝碰撞資料的圓形（中心 (-200,66.5)、半徑約 34.9）；南北通道不放進場地。
[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "The Combat Reborn Team", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 550, NameID = 7245)]
public class A21Famfrit(WorldState ws, Actor primary) : BossModule(ws, primary, new(-200f, 66.5f), new ArenaBoundsCircle(34.5f));
