namespace BossMod.RealmReborn.Dungeon.D26SunkenTempleOfQarnHard.D262SabotenderEmperatriz;

public enum OID : uint
{
    Boss = 0xD14, // R2.0
    SabotenderSoldado = 0xD11, // R1.6
    SabotenderCampeador = 0xD12, // R2.8
    SabotenderGuardia = 0xD13 // R2.4
}

public enum AID : uint
{
    AutoAttack = 872, // Boss/adds->player, no cast, single-target
    FiveThousandNeedles = 3104, // SabotenderCampeador->self, 4.0s cast, range 8+R circle
    HundredThousandNeedles = 3105, // Boss->self, 20.0s cast, range 40+R circle, wipes the party unless interrupted
    ThreeThousandNeedles = 3106, // Boss->location, 3.0s cast, range 8 circle
    Sabotendash = 3107, // Boss->player, no cast, single-target
    Cactguard = 3112 // SabotenderGuardia->Boss, no cast, single-target
}

sealed class FiveThousandNeedles(BossModule module) : Components.SimpleAOEs(module, (uint)AID.FiveThousandNeedles, 10.8f);
sealed class ThreeThousandNeedles(BossModule module) : Components.SimpleAOEs(module, (uint)AID.ThreeThousandNeedles, 8f);

// 鬥士自爆（五千根針）炸到首領才會中斷，否則全滅。
sealed class HundredThousandNeedles(BossModule module) : Components.CastHint(module, (uint)AID.HundredThousandNeedles, "Enrage unless interrupted by an explosion near the boss!", true);

// 守衛會對首領施放仙人盾 ⇒ 最先打。
sealed class SabotenderAdds(BossModule module) : Components.AddsMulti(module, [(uint)OID.SabotenderGuardia, (uint)OID.SabotenderCampeador, (uint)OID.SabotenderSoldado])
{
    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        hints.PrioritizeTargetsByOID((uint)OID.SabotenderGuardia, 3);
        hints.PrioritizeTargetsByOID((uint)OID.SabotenderCampeador, 2);
        hints.PrioritizeTargetsByOID((uint)OID.SabotenderSoldado, 1);
    }
}

sealed class D262SabotenderEmperatrizStates : StateMachineBuilder
{
    public D262SabotenderEmperatrizStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<FiveThousandNeedles>()
            .ActivateOnEnter<ThreeThousandNeedles>()
            .ActivateOnEnter<HundredThousandNeedles>()
            .ActivateOnEnter<SabotenderAdds>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}

// 沒有錄影：場地形狀來自上游，已和台服碰撞地板比對過（範圍內都有地板）。
[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "LTS (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 26, NameID = 3071)]
public sealed class D262SabotenderEmperatriz(WorldState ws, Actor primary) : BossModule(ws, primary, arena.Center, arena)
{
    private static readonly WPos[] vertices = [new(238f, -19.5f), new(247.5f, -17f), new(253f, -12.5f), new(255.5f, -8.5f), new(255f, 9.5f), new(247.5f, 17f), new(242f, 19f), new(234f, 19f),
        new(228.5f, 17f), new(223f, 12.5f), new(220.5f, 8.5f), new(221f, -9.5f), new(228.5f, -17f)];
    private static readonly ArenaBoundsComplex arena = new([new PolygonCustom(vertices)]);
}
