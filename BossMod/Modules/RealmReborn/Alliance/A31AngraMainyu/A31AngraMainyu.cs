namespace BossMod.RealmReborn.Alliance.A31AngraMainyu;

class DoubleVision(BossModule module) : Components.RaidwideCast(module, (uint)AID.DoubleVision);
// 判定的是 helper 與王同時開始、晚約 1.4 秒結束的 MortalGaze2（落點＝王的位置）；綁王的讀條會讓背對提示提早消失。
class MortalGaze(BossModule module) : Components.CastGaze(module, (uint)AID.MortalGaze2);
// 怪光線沒有讀條，判定方向＝王當下的面向＝朝王的目標。
class Stare(BossModule module) : Components.Cleave(module, (uint)AID.Stare, new AOEShapeRect(63.2f, 4f));
// 王的讀條本身打不到人；真正的判定是讀條結束後 helper 以頭上標記者為圓心放的 12 碼圓。
class Level100Flare(BossModule module) : Components.SpreadFromIcon(module, (uint)IconID.Level100Flare, (uint)AID.Level100Flare2, 12f, 4.8d);
class Level150Death1(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Level150Death1, 10);
class EyesOnMe(BossModule module) : Components.RaidwideCast(module, (uint)AID.EyesOnMe);

[ModuleInfo(BossModuleInfo.Maturity.WIP, Contributors = "The Combat Reborn Team", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 111, NameID = 3231)]
public class A31AngraMainyu(WorldState ws, Actor primary) : BossModule(ws, primary, new(-145, 300), new ArenaBoundsCircle(30))
{
    protected override void DrawEnemies(int pcSlot, Actor pc)
    {
        Arena.Actor(PrimaryActor);
        Arena.Actors(Enemies(OID.FinalHourglass));
        Arena.Actors(Enemies(OID.GrimReaper));
        Arena.Actors(Enemies(OID.AngraMainyusDaewa));
    }
}
