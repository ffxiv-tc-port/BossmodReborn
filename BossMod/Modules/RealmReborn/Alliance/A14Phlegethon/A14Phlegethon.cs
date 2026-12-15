namespace BossMod.RealmReborn.Alliance.A14Phlegethon;

class MegiddoFlame2(BossModule module) : Components.SimpleAOEs(module, (uint)AID.MegiddoFlame2, 3);
class MegiddoFlame3(BossModule module) : Components.SimpleAOEs(module, (uint)AID.MegiddoFlame3, 4);
class MegiddoFlame4(BossModule module) : Components.SimpleAOEs(module, (uint)AID.MegiddoFlame4, 5);
class MegiddoFlame5(BossModule module) : Components.SimpleAOEs(module, (uint)AID.MegiddoFlame5, 6);
class MoonfallSlash(BossModule module) : Components.SimpleAOEs(module, (uint)AID.MoonfallSlash, new AOEShapeCone(15, 60.Degrees()));
class VacuumSlash2(BossModule module) : Components.SimpleAOEs(module, (uint)AID.VacuumSlash2, new AOEShapeCone(80f, 26f.Degrees()));
sealed class AbyssalSlash2(BossModule module) : Components.SimpleAOEs(module, (uint)AID.AbyssalSlash2, new AOEShapeDonutSector(2.2f, 7.5f, 90f.Degrees()));
sealed class AbyssalSlash4(BossModule module) : Components.SimpleAOEs(module, (uint)AID.AbyssalSlash4, new AOEShapeDonutSector(7.5f, 12.5f, 90f.Degrees()));
sealed class AbyssalSlash3(BossModule module) : Components.SimpleAOEs(module, (uint)AID.AbyssalSlash3, new AOEShapeDonutSector(12.5f, 17.5f, 90f.Degrees()));
// 下面兩招都沒有讀條，朝各自的主目標打
sealed class GrandSword(BossModule module) : Components.Cleave(module, (uint)AID.GrandSword, new AOEShapeCone(15f, 60f.Degrees()), [(uint)OID.IronGiant]);
sealed class GreatDivide(BossModule module) : Components.Cleave(module, (uint)AID.GreatDivide, new AOEShapeRect(15f, 4f), activeWhileCasting: false);
sealed class QuakeIII(BossModule module) : Components.RaidwideCast(module, (uint)AID.QuakeIII);
sealed class Adds(BossModule module) : Components.AddsMulti(module, [(uint)OID.IronGiant, (uint)OID.IronClaws]);

// 古代火光期間外圈三座踏台要各站一隊
sealed class Pads(BossModule module) : AllianceTowers(module)
{
    private static readonly WPos[] _pads = [new(-148.65f, 191.975f), new(-110f, 221.59f), new(-71.35f, 191.975f)];

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.AncientFlare1)
        {
            Towers.Clear();
            var activation = Module.CastFinishAt(spell);
            for (var i = 0; i < _pads.Length; ++i)
                Towers.Add(new(_pads[i], 4.2f, 6, activation));
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.AncientFlare2)
            Towers.Clear();
    }
}

// 主場地的兩種危險：古代火光（讀條開始到地面特效收掉，整個圓都不能站）與平時關著的外圈。
// 不變式：兩者不同時成立，否則全場沒有安全格 ⇒ 古代火光一開始就先解除外圈。
sealed class AncientFlare(BossModule module) : Components.GenericAOEs(module)
{
    private const double MaxDuration = 30d; // 地面特效沒收到「結束」時的上限
    private static readonly AOEShapeCircle _main = new(A14Phlegethon.MainRadius);
    private static readonly AOEShapeDonut _outer = new(A14Phlegethon.MainRadius, 100f);
    private readonly AOEInstance[] _aoe = new AOEInstance[1];
    private DateTime _flare;
    private bool _outerClosed;

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor)
    {
        if (_flare != default)
            _aoe[0] = new(_main, A14Phlegethon.MainCenter, default, _flare);
        else if (_outerClosed)
            _aoe[0] = new(_outer, A14Phlegethon.MainCenter);
        else
            return [];
        return _aoe;
    }

    public override void Update()
    {
        if (_flare != default && WorldState.CurrentTime > _flare.AddSeconds(MaxDuration))
            _flare = default;
    }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.AncientFlare1)
        {
            _flare = Module.CastFinishAt(spell);
            _outerClosed = false;
        }
    }

    public override void OnActorEAnim(Actor actor, uint state)
    {
        if (actor.OID == (uint)OID.FlareVoidzone && state == 0x00110022u)
            _flare = default;
        else if (actor.OID == (uint)OID.OuterRing)
        {
            if (state == 0x00040008u)
                _outerClosed = true;
            else if (state == 0x00010002u)
                _outerClosed = false;
        }
    }
}

[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "The Combat Reborn Team, xan (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 92, NameID = 732)]
public class A14Phlegethon(WorldState ws, Actor primary) : BossModule(ws, primary, _arena.Center, _arena)
{
    public const float MainRadius = 32.45f;
    public static readonly WPos MainCenter = new(-110f, 181.6f);
    private static readonly ArenaBoundsComplex _arena = new([new Circle(MainCenter, MainRadius), new ConeV(MainCenter, 44.5f, default, 97.5f.Degrees(), 64)]);
}
