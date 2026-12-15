namespace BossMod.RealmReborn.Dungeon.D29AmdaporKeepHard.D292Boogyman;

// 低血量時分裂成兩隻，兩隻都倒下才結束。
public enum OID : uint
{
    Boss = 0xD62, // R1.8
    Twin = 0xD63, // R1.8
    Luminescence = 0xD64, // R1.0
    BloodmoonSacrifice = 0xD65, // R0.75
    BloodmoonMartyr = 0xD67 // R0.75
}

public enum AID : uint
{
    AutoAttack = 872, // Boss/Twin/adds->player, no cast, single-target
    SmiteOfGloom = 3169, // Boss/Twin->players, 3.0s cast, range 3 circle
    RipplesOfGloom = 3170, // Boss->self, 3.0s cast, range 80+R circle
    Invisible = 3171, // Boss/Twin->self, 3.0s cast, single-target
    Entrance = 3173, // Boss/Twin->self, 2.5s cast, range 60+R 120-degree cone
    Doppelganger = 3174, // Boss->self, 3.0s cast, single-target
    BanishingLight = 3175, // Luminescence->player, 1.0s cast, single-target
    CadavericSpasm = 3177, // BloodmoonSacrifice->player, no cast, single-target
    SpontaneousCombustion = 3179 // BloodmoonMartyr->self, 15.0s cast, range 60+R circle
}

public enum SID : uint
{
    Invisible = 616, // Boss->Boss
    Irradiated = 617 // none->player
}

// 首領隱形時，身上有「含光」（從幻光球得到）的人才打得到牠：沒有就去找幻光球，有就回去打首領。
sealed class Invisibility(BossModule module) : BossComponent(module)
{
    private readonly List<Actor> _orbs = module.Enemies((uint)OID.Luminescence);
    private WPos? _lastOrb;
    private bool _invisible;

    private static bool Irradiated(Actor actor) => actor.FindStatus((uint)SID.Irradiated) != null;

    public override void Update()
    {
        _invisible = Module.PrimaryActor.FindStatus((uint)SID.Invisible) != null;
        var count = _orbs.Count;
        for (var i = 0; i < count; ++i)
            if (!_orbs[i].IsDestroyed)
                _lastOrb = _orbs[i].Position;
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (_invisible && !Irradiated(actor))
            hints.Add(Loc.T("Touch a luminescence to see the boss!"));
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        hints.PrioritizeTargetsByOID((uint)OID.Luminescence, 1);
        if (!_invisible)
            return;
        if (Irradiated(actor))
        {
            hints.GoalZones.Add(hints.GoalSingleTarget(Module.PrimaryActor, 1f, 10f));
            return;
        }
        var any = false;
        var count = _orbs.Count;
        for (var i = 0; i < count; ++i)
        {
            if (!_orbs[i].IsDeadOrDestroyed)
            {
                any = true;
                hints.GoalZones.Add(hints.GoalProximity(_orbs[i].Position, 40f, 10f));
            }
        }
        if (!any && _lastOrb is WPos last)
            hints.GoalZones.Add(hints.GoalProximity(last, 40f, 10f));
    }
}

sealed class SmiteOfGloom(BossModule module) : Components.SpreadFromCastTargets(module, (uint)AID.SmiteOfGloom, 3f);
sealed class RipplesOfGloom(BossModule module) : Components.RaidwideCast(module, (uint)AID.RipplesOfGloom);
sealed class Entrance(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Entrance, new AOEShapeCone(61.8f, 60f.Degrees()));
sealed class SpontaneousCombustion(BossModule module) : Components.RaidwideCast(module, (uint)AID.SpontaneousCombustion, "Raidwide + bleed, kill the Martyr!");
sealed class BloodmoonMartyr(BossModule module) : Components.Adds(module, (uint)OID.BloodmoonMartyr, 2);
sealed class BloodmoonSacrifice(BossModule module) : Components.Adds(module, (uint)OID.BloodmoonSacrifice, 1);

sealed class D292BoogymanStates : StateMachineBuilder
{
    public D292BoogymanStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<Invisibility>()
            .ActivateOnEnter<SmiteOfGloom>()
            .ActivateOnEnter<RipplesOfGloom>()
            .ActivateOnEnter<Entrance>()
            .ActivateOnEnter<SpontaneousCombustion>()
            .ActivateOnEnter<BloodmoonMartyr>()
            .ActivateOnEnter<BloodmoonSacrifice>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>()
            .Raw.Update = () => module.PrimaryActor.IsDeadOrDestroyed && module.Enemies((uint)OID.Twin).All(e => e.IsDeadOrDestroyed);
    }
}

// 沒有錄影：場地位置來自上游，邊長照台服碰撞地板內縮到範圍內都有地板。
[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "Simon Latusek (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 29, NameID = 3274)]
public sealed class D292Boogyman(WorldState ws, Actor primary) : BossModule(ws, primary, new(200f, -150f), new ArenaBoundsSquare(18.5f))
{
    protected override void DrawEnemies(int pcSlot, Actor pc)
    {
        Arena.Actor(PrimaryActor);
        Arena.Actors(Enemies((uint)OID.Twin));
        Arena.Actors(Enemies((uint)OID.Luminescence), Colors.Object, true);
    }
}
