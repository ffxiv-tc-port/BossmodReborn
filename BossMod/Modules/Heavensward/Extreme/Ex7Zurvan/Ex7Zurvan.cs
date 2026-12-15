namespace BossMod.Heavensward.Extreme.Ex7Zurvan;

abstract class MetalCutter(BossModule module, uint aid, uint oid) : Components.Cleave(module, aid, new AOEShapeCone(37.44f, 45f.Degrees()), [oid]);
sealed class P1MetalCutter(BossModule module) : MetalCutter(module, (uint)AID.MetalCutterP1, (uint)OID.BossP1);

sealed class P1FlareStar(BossModule module) : Components.SimpleAOEs(module, (uint)AID.FlareStarAOE, 6f);
sealed class P1Purge(BossModule module) : Components.CastCounter(module, (uint)AID.Purge);
sealed class P2MetalCutter(BossModule module) : MetalCutter(module, (uint)AID.MetalCutterP2, (uint)OID.BossP2);
sealed class P2IcyVoidzone(BossModule module) : Components.Voidzone(module, 5f, m => m.Enemies((uint)OID.IcyVoidzone).Where(z => z.EventState != 7));
sealed class P2BitingHalberd(BossModule module) : Components.SimpleAOEs(module, (uint)AID.BitingHalberd, new AOEShapeCone(55.27f, 135f.Degrees()));
sealed class P2TailEnd(BossModule module) : Components.SimpleAOEs(module, (uint)AID.TailEnd, 15f);
sealed class P2Ciclicle(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Ciclicle, new AOEShapeDonut(10f, 20f));
sealed class P2SouthernCross(BossModule module) : Components.SimpleAOEs(module, (uint)AID.SouthernCrossAOE, 6f);
sealed class P2SouthernCrossVoidzone(BossModule module) : Components.Voidzone(module, 6f, m => m.Enemies((uint)OID.SouthernCrossVoidzone).Where(z => z.EventState != 7));
sealed class P2WaveCannon(BossModule module) : Components.BaitAwayCast(module, (uint)AID.WaveCannonSolo, new AOEShapeRect(55.27f, 5f));
sealed class P2TyrfingFire(BossModule module) : Components.Cleave(module, (uint)AID.TyrfingFire, new AOEShapeCircle(5f), [(uint)OID.BossP2], originAtTarget: true);

// 場地沿用普通版的 ZurvanFloor（第一階段環形與塌陷、第二階段外圈扣血）；首領繪製交給 ZurvanModule。
[ModuleInfo(BossModuleInfo.Maturity.WIP, PrimaryActorOID = (uint)OID.BossP1, Contributors = "The Combat Reborn Team (LTS)", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 224u, NameID = 5567u)]
public sealed class Ex7Zurvan(WorldState ws, Actor primary) : Trial.T07Zurvan.ZurvanModule(ws, primary, (uint)OID.BossP2)
{
    private Actor? _bossP2;

    public Actor? BossP1() => PrimaryActor.IsDestroyed ? null : PrimaryActor;
    public Actor? BossP2() => _bossP2;

    protected override void UpdateModule()
    {
        _bossP2 ??= GetActor((uint)OID.BossP2);
    }
}
