namespace BossMod.RealmReborn.Dungeon.D26SunkenTempleOfQarnHard.D263VicegerentToTheWarden;

public enum OID : uint
{
    Boss = 0xD15, // R4.6
    TempleMummy = 0xCAB,
    MummyFlamen = 0xD3A // R1.3
}

public enum AID : uint
{
    AutoAttack = 870, // Boss->player, no cast, single-target
    SmiteOfFury = 3108, // Boss->player, no cast, single-target
    FlurryOfRage = 3109, // Boss->player, no cast, single-target
    LightOfAnathema = 3110, // Boss->self, 2.0s cast, range 40+R width 4 rect
    WhispersOfIre = 3116, // Boss->self, no cast, single-target
    ChainsOfMalison = 3161 // Boss->player, no cast, single-target
}

public enum IconID : uint
{
    ChainsOfMalison = 22 // player->self
}

sealed class LightOfAnathema(BossModule module) : Components.SimpleAOEs(module, (uint)AID.LightOfAnathema, new AOEShapeRect(44.6f, 2f));

// 被木乃伊碰到會疊詛咒、疊滿 4 層被木乃伊化。哪一種木乃伊在這場出現沒有台服錄影，兩種都算。
sealed class Mummies(BossModule module) : Components.Voidzone(module, 1.5f, m => m.Enemies(_mummies).Where(z => !z.IsDeadOrDestroyed), 4f)
{
    private static readonly uint[] _mummies = [(uint)OID.TempleMummy, (uint)OID.MummyFlamen];
}

sealed class ChainsOfMalison(BossModule module) : BossComponent(module)
{
    private Actor? _target;
    private DateTime _expire;

    public override void OnEventIcon(Actor actor, uint iconID, ulong targetID)
    {
        if (iconID == (uint)IconID.ChainsOfMalison)
        {
            _target = actor;
            _expire = WorldState.FutureTime(8d);
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.ChainsOfMalison)
            _target = null;
    }

    public override void Update()
    {
        if (_target != null && _expire < WorldState.CurrentTime)
            _target = null;
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (_target == actor)
            hints.Add(Loc.T("Getting chained by the boss!"), false);
    }
}

sealed class D263VicegerentToTheWardenStates : StateMachineBuilder
{
    public D263VicegerentToTheWardenStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<LightOfAnathema>()
            .ActivateOnEnter<Mummies>()
            .ActivateOnEnter<ChainsOfMalison>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}

// 沒有錄影：場地位置與大小來自上游，已和台服碰撞地板比對過（範圍內都有地板）。
[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "LTS (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 26, NameID = 3075)]
public sealed class D263VicegerentToTheWarden(WorldState ws, Actor primary) : BossModule(ws, primary, new(115f, 0f), new ArenaBoundsSquare(19f))
{
    private static readonly uint[] _mummies = [(uint)OID.TempleMummy, (uint)OID.MummyFlamen];

    protected override void DrawEnemies(int pcSlot, Actor pc)
    {
        Arena.Actor(PrimaryActor);
        Arena.Actors(Enemies(_mummies), Colors.Object, true);
    }
}
