namespace BossMod.RealmReborn.Dungeon.D25StoneVigilHard.D251Gorynich;

public enum OID : uint
{
    Boss = 0xBB6, // R5.3
    VigilHeir = 0xBB7 // R1.0
}

public enum AID : uint
{
    AutoAttack = 870, // Boss->player, no cast, single-target
    AutoAttackAdd = 872, // VigilHeir->player, no cast, single-target
    Rake = 2293, // Boss->player, 3.0s cast, single-target
    TheLionsBreath = 2294, // Boss->self, 3.0s cast, range 6+R cone
    Swinge = 2295, // Boss->self, 3.0s cast, range 40+R cone
    AgonyCone = 2296, // VigilHeir->self, 3.0s cast, range 20+R 60-degree cone
    AgonyCircle = 2297 // VigilHeir->self, 3.0s cast, range 15 circle
}

sealed class Rake(BossModule module) : Components.SingleTargetCast(module, (uint)AID.Rake);
sealed class TheLionsBreath(BossModule module) : Components.SimpleAOEs(module, (uint)AID.TheLionsBreath, new AOEShapeCone(11.3f, 60f.Degrees()));
sealed class Swinge(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Swinge, new AOEShapeCone(45.3f, 30f.Degrees()));
sealed class AgonyCone(BossModule module) : Components.SimpleAOEs(module, (uint)AID.AgonyCone, new AOEShapeCone(21f, 30f.Degrees()));
sealed class AgonyCircle(BossModule module) : Components.SimpleAOEs(module, (uint)AID.AgonyCircle, 15f);
sealed class VigilHeir(BossModule module) : Components.Adds(module, (uint)OID.VigilHeir, 1);

sealed class D251GorynichStates : StateMachineBuilder
{
    public D251GorynichStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<Rake>()
            .ActivateOnEnter<TheLionsBreath>()
            .ActivateOnEnter<Swinge>()
            .ActivateOnEnter<AgonyCone>()
            .ActivateOnEnter<AgonyCircle>()
            .ActivateOnEnter<VigilHeir>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}

// 沒有錄影：場地形狀來自上游，已和台服碰撞地板比對過（範圍內都有地板）。
[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "LTS (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 25, NameID = 2778)]
public sealed class D251Gorynich(WorldState ws, Actor primary) : BossModule(ws, primary, arena.Center, arena)
{
    private static readonly WPos[] vertices = [new(-86.5f, -11.5f), new(-44.5f, -11.5f), new(-44.5f, 14.5f), new(-37.5f, 16.5f), new(-37.5f, 29f), new(-41.5f, 34f), new(-80f, 34.5f), new(-83f, 33.5f), new(-86.5f, 28.5f)];
    private static readonly ArenaBoundsComplex arena = new([new PolygonCustom(vertices)]);
}
