namespace BossMod.Stormblood.Alliance.A30DarkCrusader;

public enum OID : uint
{
    Boss = 0x25E3, // R3.500, x1；進區時就載入但標成死亡且不可選取，三隻暗夜追蹤者倒下後才復活開打
    Helper = 0x233C, // R0.500
    NightStalker = 0x25E4 // R2.500, x3；首領開打前的小怪
}

public enum AID : uint
{
    AutoAttack = 870, // Boss/NightStalker->player, no cast, single-target
    NewFlare = 14206, // Boss->self, 3.7s cast, range 40 circle；新烈光，全體傷害
    DarkRitual = 14207, // Boss->self, 8.7s cast, single-target；暗之儀式
    HellWaveVisual = 14208, // Boss->self, 1.2s cast, single-target
    HellWave = 14209 // Helper->self, 2.7s cast, range 40 width 8 rect；地獄波動，每輪三條
}

sealed class NewFlare(BossModule module) : Components.RaidwideCast(module, (uint)AID.NewFlare);
sealed class HellWave(BossModule module) : Components.SimpleAOEs(module, (uint)AID.HellWave, new AOEShapeRect(40f, 4f));

sealed class A30DarkCrusaderStates : StateMachineBuilder
{
    public A30DarkCrusaderStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<NewFlare>()
            .ActivateOnEnter<HellWave>();
    }
}

// 圓形房間，碰撞可走到半徑約 19.85；東西兩個出入口開打後有屏障 ⇒ 取 20 偏大不偏小。
[ModuleInfo(BossModuleInfo.Maturity.Contributed, GroupType = BossModuleInfo.GroupType.CFC, GroupID = 636, NameID = 7950)]
public sealed class A30DarkCrusader(WorldState ws, Actor primary) : BossModule(ws, primary, new(-625.3f, -431.1f), new ArenaBoundsCircle(20f));
