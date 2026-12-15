namespace BossMod.Endwalker.Trial.T06Golbez;

sealed class Terrastorm(BossModule module) : Components.SimpleAOEs(module, (uint)AID.TerrastormAOE, 16f);
sealed class LingeringSpark(BossModule module) : Components.SimpleAOEs(module, (uint)AID.LingeringSparkAOE, 5f);
sealed class PhasesOfTheBlade(BossModule module) : Components.SimpleAOEs(module, (uint)AID.PhasesOfTheBlade, new AOEShapeCone(22f, 90f.Degrees()));
sealed class PhasesOfTheShadow(BossModule module) : Components.SimpleAOEs(module, (uint)AID.PhasesOfTheShadow, new AOEShapeCone(22f, 90f.Degrees()));
sealed class ArcticAssault(BossModule module) : Components.SimpleAOEs(module, (uint)AID.ArcticAssaultAOE, new AOEShapeRect(15f, 7.5f));
sealed class RisingBeacon(BossModule module) : Components.SimpleAOEs(module, (uint)AID.RisingBeaconAOE, 10f);
sealed class BurningShade(BossModule module) : Components.SpreadFromCastTargets(module, (uint)AID.BurningShade, 5f);
sealed class ImmolatingShade(BossModule module) : Components.StackWithCastTargets(module, (uint)AID.ImmolatingShade, 6f, 4, 8);
sealed class BindingCold(BossModule module) : Components.RaidwideCast(module, (uint)AID.BindingCold);
sealed class BlackFang(BossModule module) : Components.RaidwideCast(module, (uint)AID.BlackFangAOE3);
sealed class DoubleMeteor1(BossModule module) : Components.ProximityAOEs(module, (uint)AID.DoubleMeteorAOE1, 15f);
sealed class DoubleMeteor2(BossModule module) : Components.ProximityAOEs(module, (uint)AID.DoubleMeteorAOE2, 15f);
sealed class CauterizeAOE(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Cauterize, new AOEShapeRect(50f, 6f));

// 機制順序只有一場錄影可對，不排時間軸：每個元件自己看讀條／標記／連線，整場常駐。
class T06GolbezStates : StateMachineBuilder
{
    public T06GolbezStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<Terrastorm>()
            .ActivateOnEnter<LingeringSpark>()
            .ActivateOnEnter<PhasesOfTheBlade>()
            .ActivateOnEnter<PhasesOfTheShadow>()
            .ActivateOnEnter<ArcticAssault>()
            .ActivateOnEnter<RisingBeacon>()
            .ActivateOnEnter<BurningShade>()
            .ActivateOnEnter<ImmolatingShade>()
            .ActivateOnEnter<BindingCold>()
            .ActivateOnEnter<BlackFang>()
            .ActivateOnEnter<VoidMeteor>()
            .ActivateOnEnter<DragonsDescent>()
            .ActivateOnEnter<Explosion>()
            .ActivateOnEnter<Cauterize>()
            .ActivateOnEnter<CauterizeAOE>()
            .ActivateOnEnter<DoubleMeteor1>()
            .ActivateOnEnter<DoubleMeteor2>()
            .ActivateOnEnter<GaleSphere>()
            .ActivateOnEnter<VoidStardust>()
            .ActivateOnEnter<EventideFall>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}

[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 949, NameID = 12365)]
public class T06Golbez(WorldState ws, Actor primary) : BossModule(ws, primary, new(100f, 100f), new ArenaBoundsSquare(15f));
