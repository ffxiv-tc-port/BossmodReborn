namespace BossMod.Heavensward.DeepDungeon.PalaceOfTheDead.DD190TheGodfather;

public enum OID : uint
{
    Boss = 0x1820, // R3.750, x1
    GiddyBomb = 0x18F3, // R0.6, small bombs that are untargetable, multiple spawn up and explode at once
    LavaBomb = 0x18F2, // R1.2, (also known as greybomb) cast a pbaoe that stuns needs to be on top of the boss's hitbox to stun
    RemedyBomb = 0x18F1 // R1.2, cast a roomwide aoe that will hit for 80% of max hp + inflicts a dot
}

public enum AID : uint
{
    AutoAttack = 6499, // Boss->player, no cast, single-target

    Flashthoom = 7170, // LavaBomb->self, 5.0s cast, range 6+R circle, needs to be on boss's hitbox and finish the cast to stun the boss
    HypothermalCombustionMinionCast = 7172, // GiddyBomb->self, 1.5s cast, range 6+R circle
    HypothermalCombustionRemedyBomb = 7171, // RemedyBomb->self, 15.0s cast, range 50+R circle, raidwide, will take 80% of your hp and give a dot (15 potency for 5 seconds) if not killed
    MassiveBurst = 7103, // Boss->self, 25.0s cast, range 50 circle, raidwide, needs to be stunned by Flashthoom (Lavabomb/GreyBomb) cast
    Sap = 7169, // Boss->location, 3.5s cast, range 8 circle
    ScaldingScolding = 7168 // Boss->self, no cast, range 8+R 120-degree cone
}

sealed class RemedyBomb(BossModule module) : Components.UrgentAdds(module, (uint)OID.RemedyBomb, 5);

sealed class Flashthoom(BossModule module) : StunBomb(module, Params)
{
    // 位置是上游實測；順序與兩份攻略的分佈圖、文字（右、中、右上、左、中、中上）一致
    private static readonly StunBombParams Params = new("DD190", "熔岩炸彈", (uint)OID.LavaBomb, (uint)AID.Flashthoom, (uint)AID.MassiveBurst, (uint)AID.ScaldingScolding, (uint)AID.Sap,
        [new(-288.626f, -300.256f), new(-297.465f, -297.525f), new(-288.837f, -305.537f), new(-309.132f, -303.739f), new(-298.355f, -293.630f), new(-301.954f, -314.289f), new(-299.119f, -297.563f)],
        false, (uint)OID.RemedyBomb, true);
}
sealed class Sap(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Sap, 8f);
sealed class ScaldingScoldingCleave(BossModule module) : Components.Cleave(module, (uint)AID.ScaldingScolding, new AOEShapeCone(11.75f, 60f.Degrees()), activeWhileCasting: false);
sealed class RemedyBombEnrage(BossModule module) : Components.CastHint(module, (uint)AID.HypothermalCombustionRemedyBomb, "Remedy bomb is enraging!", true);
sealed class MassiveBurstEnrage(BossModule module) : Components.CastHint(module, (uint)AID.MassiveBurst, "Enrage! Stun boss with the Lavabomb!", true);

sealed class HypothermalMinion(BossModule module) : Components.GenericAOEs(module)
{
    private readonly List<AOEInstance> _aoes = [];
    private static readonly AOEShapeCircle circle = new(6.6f);

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    public override void OnActorCreated(Actor actor)
    {
        if (actor.OID == (uint)OID.GiddyBomb)
        {
            _aoes.Add(new(circle, actor.Position.Quantized(), default, WorldState.FutureTime(10d)));
        }
    }

    public override void OnCastFinished(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.HypothermalCombustionMinionCast)
        {
            _aoes.Clear();
        }
    }
}

sealed class DD190TheGodfatherStates : StateMachineBuilder
{
    public DD190TheGodfatherStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<RemedyBomb>()
            .ActivateOnEnter<Flashthoom>()
            .ActivateOnEnter<Sap>()
            .ActivateOnEnter<ScaldingScoldingCleave>()
            .ActivateOnEnter<RemedyBombEnrage>()
            .ActivateOnEnter<MassiveBurstEnrage>()
            .ActivateOnEnter<HypothermalMinion>();
    }
}

[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "LegendofIceman", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 217, NameID = 5471)]
public sealed class DD190TheGodfather(WorldState ws, Actor primary) : StunBombModule(ws, primary, SharedBounds.ArenaBounds160170180190.Center, SharedBounds.ArenaBounds160170180190);
