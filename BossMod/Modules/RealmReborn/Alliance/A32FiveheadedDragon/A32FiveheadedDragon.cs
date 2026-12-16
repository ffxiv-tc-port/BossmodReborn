namespace BossMod.RealmReborn.Alliance.A32FiveheadedDragon;

// 普攻是無讀條扇形，沿首領當下朝向揮出；朝向和目標方向不一致時兩個方向都畫。
class AutoAttackCleave(BossModule module) : Components.Cleave(module, (uint)AID.AutoAttack1, new AOEShapeCone(14f, 60f.Degrees()))
{
    private readonly List<(Actor origin, Actor target, Angle angle)> _withFacing = [];

    public override List<(Actor origin, Actor target, Angle angle)> OriginsAndTargets()
    {
        var baseList = base.OriginsAndTargets();
        _withFacing.Clear();
        var count = baseList.Count;
        for (var i = 0; i < count; ++i)
        {
            var e = baseList[i];
            _withFacing.Add(e);
            if (!e.angle.AlmostEqual(e.origin.Rotation, 0.1f))
                _withFacing.Add((e.origin, e.target, e.origin.Rotation));
        }
        return _withFacing;
    }
}
class WhiteBreath(BossModule module) : Components.SimpleAOEs(module, (uint)AID.WhiteBreath, new AOEShapeCone(30, 60.Degrees()));
class BreathOfFire(BossModule module) : Components.SimpleAOEs(module, (uint)AID.BreathOfFire, 6);
class BreathOfLight(BossModule module) : Components.SimpleAOEs(module, (uint)AID.BreathOfLight, 6);
class BreathOfPoison(BossModule module) : Components.SimpleAOEs(module, (uint)AID.BreathOfPoison, 6);
class BreathOfIce(BossModule module) : Components.SimpleAOEs(module, (uint)AID.BreathOfIce, 6);
// 雷之吐息沒有讀條：標記 318 落在一人身上約 6.1 秒後，以他為中心半徑 6 分攤（錄影兩次 17、19 人一起吃）。
class BreathOfThunder(BossModule module) : Components.StackWithIcon(module, (uint)IconID.Icon318, (uint)AID.BreathOfThunder, 6f, 6.1d);

class Radiance(BossModule module) : Components.RaidwideCast(module, (uint)AID.Radiance);
class HeatWave(BossModule module) : Components.RaidwideCast(module, (uint)AID.HeatWave);
class Discordance(BossModule module) : Components.RaidwideCast(module, (uint)AID.Discordance, "Raidwide, kill the heads!");
sealed class Fermata(BossModule module) : Components.BaitAwayIcon(module, 20f, (uint)IconID.Fermata, (uint)AID.Fermata, 8.6d);
sealed class Heads(BossModule module) : Components.AddsMulti(module, [(uint)OID.HeadOfPoison, (uint)OID.HeadOfFire, (uint)OID.HeadOfThunder, (uint)OID.HeadOfIce], 1);
sealed class Prominence(BossModule module) : Components.Adds(module, (uint)OID.Prominence, 2);
sealed class Slimes(BossModule module) : Components.AddsMulti(module, [(uint)OID.PoisonSlime, (uint)OID.ToxicSlime], 1);

// 冰之吐息判定後約 7.4 秒留下半徑 12 的冰地，踩到會凍結 20 秒
sealed class IceFloor(BossModule module) : Components.VoidzoneAtCastTarget(module, 12f, (uint)AID.BreathOfIce, m => m.Enemies((uint)OID.IceFloor).Where(z => z.EventState != 7), 7.4d);

sealed class HeatWavePyretic(BossModule module) : Components.StayMove(module)
{
    public override void OnStatusGain(Actor actor, ActorStatus status)
    {
        if (status.ID == (uint)SID.Pyretic && Raid.FindSlot(actor.InstanceID) is var slot && slot >= 0)
            PlayerStates[slot] = new(Requirement.Stay, WorldState.CurrentTime);
    }

    public override void OnStatusLose(Actor actor, ActorStatus status)
    {
        if (status.ID == (uint)SID.Pyretic && Raid.FindSlot(actor.InstanceID) is var slot && slot >= 0)
            PlayerStates[slot] = default;
    }
}

[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "The Combat Reborn Team, croizat (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 111, NameID = 3227)]
public class A32FiveheadedDragon(WorldState ws, Actor primary) : BossModule(ws, primary, new(200, 180), new ArenaBoundsCircle(30));
