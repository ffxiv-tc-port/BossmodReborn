namespace BossMod.RealmReborn.Dungeon.D29AmdaporKeepHard.D293Ferdiad;

public enum OID : uint
{
    Boss = 0xD68, // R2.55
    AbyssalScythe = 0xD69, // R1.0
    AbyssalLance = 0xD6A, // R1.0
    WickedJester = 0xD6B, // R0.9
    Suppuration = 0xD6C, // R1.2
    CankerousGobbet = 0xD6D, // R1.75
    Troubadour = 0xD6E // R2.0
}

public enum AID : uint
{
    SleightJump = 3178, // Boss->location, no cast, single-target
    AutoAttack = 3180, // Boss->players, no cast, range 8+R cone
    JongleursX = 3181, // Boss->player, no cast, single-target
    Blackout = 3182, // Boss->self, 3.0s cast, range 60+R circle
    BlackWind = 3184, // Boss->location, no cast, range 5 circle
    Sleight = 3185, // visual, no cast, single-target
    JestersReap = 3186, // Boss->self, 9.0s cast, range 12+R 120-degree cone
    DeathScythe = 3187, // AbyssalScythe->self, no cast, range 4+R circle
    AbyssalCharge = 3188 // AbyssalLance->self, 3.0s cast, range 45+R width 4 rect
}

sealed class AutoAttack(BossModule module) : Components.Cleave(module, (uint)AID.AutoAttack, new AOEShapeCone(10.6f, 45f.Degrees()));
sealed class Blackout(BossModule module) : Components.RaidwideCast(module, (uint)AID.Blackout);
sealed class JestersReap(BossModule module) : Components.SimpleAOEs(module, (uint)AID.JestersReap, new AOEShapeCone(14.6f, 60f.Degrees()));
sealed class AbyssalCharge(BossModule module) : Components.SimpleAOEs(module, (uint)AID.AbyssalCharge, new AOEShapeRect(46f, 2f));

// 全能牌 3183（讀條 24 秒、範圍隨時間變大）要在讀條結束前打倒小怪解除首領的護盾。
// 刻意不列進 AID：留給後備猜法照 EXD 畫首領腳下的小圓（真實範圍會變大，沒有證據畫多大）。
sealed class WildCard(BossModule module) : Components.CastHint(module, 3183u, "Kill the adds to remove the boss shield!", true);

sealed class FerdiadAdds(BossModule module) : Components.AddsMulti(module, [(uint)OID.WickedJester, (uint)OID.Suppuration, (uint)OID.CankerousGobbet, (uint)OID.Troubadour], 1);

// 黑風落點約 2 秒後長出鐮刀，留在原地持續傷害；鐮刀沒長出來的預告 2 秒後收掉。
sealed class DeathScythe(BossModule module) : Components.VoidzoneAtCastTarget(module, 5f, (uint)AID.BlackWind, m => m.Enemies((uint)OID.AbyssalScythe).Where(s => !s.IsDeadOrDestroyed), 2.2d)
{
    public override void Update()
    {
        base.Update();
        if (_predictedByEvent.Count != 0)
            _predictedByEvent.RemoveAll(p => p.time.AddSeconds(2d) < WorldState.CurrentTime);
    }
}

sealed class D293FerdiadStates : StateMachineBuilder
{
    public D293FerdiadStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<AutoAttack>()
            .ActivateOnEnter<Blackout>()
            .ActivateOnEnter<JestersReap>()
            .ActivateOnEnter<AbyssalCharge>()
            .ActivateOnEnter<WildCard>()
            .ActivateOnEnter<FerdiadAdds>()
            .ActivateOnEnter<DeathScythe>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}

// 沒有錄影：場地位置與大小來自上游，已和台服碰撞地板比對過（範圍內都有地板）。
[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "LTS (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 29, NameID = 3280)]
public sealed class D293Ferdiad(WorldState ws, Actor primary) : BossModule(ws, primary, new(200f, 230f), new ArenaBoundsCircle(19.5f));
