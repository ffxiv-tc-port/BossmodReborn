namespace BossMod.RealmReborn.Dungeon.D26SunkenTempleOfQarnHard.D261DamagedAdjudicator;

public enum OID : uint
{
    Boss = 0xCD4, // R1.35
    SandSphere = 0xCFC, // R1.0
    RuinsCrawler = 0xCFD, // R1.3
    HeadOfTheAdjudicator = 0xD16, // R1.35
    ArmOfTheAdjudicator = 0xD17, // R1.35
    TailOfTheAdjudicator = 0xD18 // R1.35
}

public enum AID : uint
{
    AutoAttack = 872, // Boss->player, no cast, single-target
    AutoAttackAdd = 870, // RuinsCrawler->player, no cast, single-target
    Sandblast = 2897, // Boss->self, no cast, range 8+R cone
    DesertStorm = 2898, // Boss->self, 2.0s cast, range 40+R width 4 rect
    DustToDust = 2899, // Boss->player, no cast, single-target
    Subduction = 3032 // SandSphere->self, no cast, range 8+R circle
}

public enum IconID : uint
{
    DustToDust = 22 // player->self
}

sealed class Sandblast(BossModule module) : Components.Cleave(module, (uint)AID.Sandblast, new AOEShapeCone(9.35f, 30f.Degrees()));
sealed class DesertStorm(BossModule module) : Components.SimpleAOEs(module, (uint)AID.DesertStorm, new AOEShapeRect(41.35f, 2f));
sealed class RuinsCrawler(BossModule module) : Components.Adds(module, (uint)OID.RuinsCrawler, 1);
sealed class Subduction(BossModule module) : Components.Voidzone(module, 9f, m => m.Enemies((uint)OID.SandSphere).Where(s => !s.IsDeadOrDestroyed));

sealed class DustToDust(BossModule module) : Components.BaitAwayIcon(module, 9f, (uint)IconID.DustToDust, (uint)AID.DustToDust, 2.8d)
{
    public override void Update()
    {
        base.Update();
        if (CurrentBaits.Count != 0)
            CurrentBaits.RemoveAll(b => b.Activation.AddSeconds(2d) < WorldState.CurrentTime);
    }
}

sealed class D261DamagedAdjudicatorStates : StateMachineBuilder
{
    private static readonly uint[] _parts = [(uint)OID.HeadOfTheAdjudicator, (uint)OID.ArmOfTheAdjudicator, (uint)OID.TailOfTheAdjudicator];
    private DateTime _deadSince;

    // 首領會拆成頭、手、尾三塊，這段期間本體可能算倒下 ⇒ 三塊也不在、並且維持 10 秒才當作打完。
    public D261DamagedAdjudicatorStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<Sandblast>()
            .ActivateOnEnter<DesertStorm>()
            .ActivateOnEnter<RuinsCrawler>()
            .ActivateOnEnter<DustToDust>()
            .ActivateOnEnter<Subduction>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>()
            .Raw.Update = () =>
            {
                if (module.PrimaryActor.IsDestroyed)
                    return true;
                if (!module.PrimaryActor.IsDead || module.Enemies(_parts).Any(p => !p.IsDeadOrDestroyed))
                {
                    _deadSince = default;
                    return false;
                }
                if (_deadSince == default)
                    _deadSince = module.WorldState.CurrentTime;
                return _deadSince.AddSeconds(10d) < module.WorldState.CurrentTime;
            };
    }
}

// 沒有錄影：場地位置與大小來自上游，已和台服碰撞地板比對過（範圍內都有地板）。
[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "LTS (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 26, NameID = 3065)]
public sealed class D261DamagedAdjudicator(WorldState ws, Actor primary) : BossModule(ws, primary, new(-44.5f, -0.75f), new ArenaBoundsCircle(19f))
{
    private static readonly uint[] _parts = [(uint)OID.HeadOfTheAdjudicator, (uint)OID.ArmOfTheAdjudicator, (uint)OID.TailOfTheAdjudicator];

    protected override void DrawEnemies(int pcSlot, Actor pc)
    {
        Arena.Actor(PrimaryActor);
        Arena.Actors(Enemies(_parts));
    }
}
