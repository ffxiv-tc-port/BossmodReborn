namespace BossMod.RealmReborn.Alliance.A12Thanatos;

class BlackCloud(BossModule module) : Components.SimpleAOEs(module, (uint)AID.BlackCloud, 6);
class Cloudscourge(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Cloudscourge, 6);
class VoidFireII(BossModule module) : Components.SimpleAOEs(module, (uint)AID.VoidFireII, 5);
class AstralLight(BossModule module) : Components.SimpleAOEs(module, (uint)AID.AstralLight, 6.8f);
sealed class CrepusculeBlade(BossModule module) : Components.SimpleAOEs(module, (uint)AID.CrepusculeBlade, new AOEShapeCone(11f, 60f.Degrees()));
sealed class DarkMist(BossModule module) : Components.SimpleAOEs(module, (uint)AID.DarkMist, 10f);
// 涅墨西斯的無讀條正面扇形（6+R）
sealed class SweetSteel(BossModule module) : Components.Cleave(module, (uint)AID.SweetSteel, new AOEShapeCone(8f, 45f.Degrees()), [(uint)OID.Nemesis]);
sealed class Adds(BossModule module) : Components.AddsMulti(module, [(uint)OID.Nemesis, (uint)OID.Sandman]);

// 只有身上有「星極體」的那一隊打得動首領；其他人打小怪、護魔法罐。
sealed class AstralRealignment(BossModule module) : Components.GenericInvincible(module)
{
    private BitMask _canHitBoss;
    private readonly Actor[] _boss = [module.PrimaryActor];

    protected override ReadOnlySpan<Actor> ForbiddenTargets(int slot, Actor actor) => _canHitBoss[slot] ? [] : _boss;

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        base.AddAIHints(slot, actor, assignment, hints);
        if (_canHitBoss[slot])
            hints.SetPriority(Module.PrimaryActor, 5);
    }

    public override void OnStatusGain(Actor actor, ActorStatus status)
    {
        if (status.ID == (uint)SID.AstralRealignment)
            _canHitBoss.Set(Raid.FindSlot(actor.InstanceID));
    }

    public override void OnStatusLose(Actor actor, ActorStatus status)
    {
        if (status.ID == (uint)SID.AstralRealignment)
            _canHitBoss.Clear(Raid.FindSlot(actor.InstanceID));
    }
}

[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "The Combat Reborn Team, xan (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 92, NameID = 710)]
public class A12Thanatos(WorldState ws, Actor primary) : BossModule(ws, primary, new(440, 280), new ArenaBoundsCircle(30))
{
    protected override void DrawEnemies(int pcSlot, Actor pc)
    {
        Arena.Actor(PrimaryActor);
        Arena.Actors(Enemies(OID.MagicPot), Colors.Object);
    }
}
