namespace BossMod.RealmReborn.Dungeon.D25StoneVigilHard.D253Giruveganaus;

// 約 60% 血量時會再出現一隻同名的，兩隻都倒下才結束。
public enum OID : uint
{
    Boss = 0xBBF, // R3.4
    Twin = 0xBC0 // R3.4
}

public enum AID : uint
{
    RipperClaw = 2310, // Boss->self, 2.2s cast, range 5+R cone
    Fireball = 2311, // Boss/Twin->location, 3.5s cast, range 6 circle
    HeatBreath = 2312, // Boss/Twin->self, no cast, range 8+R cone, only once the twin is up
    TailSmash = 2313, // Boss/Twin->self, 3.0s cast, range 12+R cone
    WildCharge = 2314, // Boss/Twin->target, 3.5s cast, width 8 rect charge
    Bloodboil = 2315, // Boss/Twin->self, 3.0s cast, single-target, damage up for ~15s
    BoneShaker = 2316 // Boss->self, no cast, single-target, as the twin appears
}

sealed class RipperClaw(BossModule module) : Components.SimpleAOEs(module, (uint)AID.RipperClaw, new AOEShapeCone(8.4f, 45f.Degrees()));
sealed class Fireball(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Fireball, 6f);
sealed class HeatBreath(BossModule module) : Components.Cleave(module, (uint)AID.HeatBreath, new AOEShapeCone(11.4f, 45f.Degrees()), [(uint)OID.Boss, (uint)OID.Twin]);
sealed class TailSmash(BossModule module) : Components.SimpleAOEs(module, (uint)AID.TailSmash, new AOEShapeCone(15.4f, 45f.Degrees()));
sealed class WildCharge(BossModule module) : Components.ChargeAOEs(module, (uint)AID.WildCharge, 4f);
sealed class Bloodboil(BossModule module) : Components.CastHint(module, (uint)AID.Bloodboil, "Boss gains damage up", true);

sealed class D253GiruveganausStates : StateMachineBuilder
{
    public D253GiruveganausStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<RipperClaw>()
            .ActivateOnEnter<Fireball>()
            .ActivateOnEnter<HeatBreath>()
            .ActivateOnEnter<TailSmash>()
            .ActivateOnEnter<WildCharge>()
            .ActivateOnEnter<Bloodboil>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>()
            .Raw.Update = () => module.PrimaryActor.IsDeadOrDestroyed && module.Enemies((uint)OID.Twin).All(e => e.IsDeadOrDestroyed);
    }
}

// 沒有錄影：場地形狀來自上游，已和台服碰撞地板比對過（範圍內都有地板）。
[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "LTS (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 25, NameID = 2774)]
public sealed class D253Giruveganaus(WorldState ws, Actor primary) : BossModule(ws, primary, arena.Center, arena)
{
    private static readonly WPos[] vertices = [new(-144f, -79f), new(-112f, -79f), new(-105f, -72f), new(-105f, -39.5f), new(-112f, -32.5f), new(-144f, -32.5f), new(-151f, -40f), new(-151f, -72f)];
    private static readonly ArenaBoundsComplex arena = new([new PolygonCustom(vertices)]);

    protected override void DrawEnemies(int pcSlot, Actor pc)
    {
        Arena.Actor(PrimaryActor);
        Arena.Actors(Enemies((uint)OID.Twin));
    }
}
