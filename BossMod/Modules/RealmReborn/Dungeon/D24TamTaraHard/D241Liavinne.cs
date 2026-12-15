namespace BossMod.RealmReborn.Dungeon.D24TamTaraHard.D241Liavinne;

public enum OID : uint
{
    Boss = 0xBEA, // R0.5
    BestMan = 0xBE8, // R0.5
    Bridesmaid = 0xBE9 // R0.5
}

public enum AID : uint
{
    AutoAttack = 873, // Boss->player, no cast, single-target
    AutoAttackAdd = 872, // BestMan->player, no cast, single-target
    QuickNock = 2389, // Boss->player, no cast, range 8+R cone
    Inhumanity = 2390, // Boss->player, no cast, single-target
    RottingArrow = 2391, // Boss->players, no cast, range 10 circle
    Tantrum = 2393, // Boss->self, 2.5s cast, range 60+R circle
    SpontaneousCombustion = 2394, // BestMan->self, no cast, range 60+R circle
    DeathThroes = 2395 // Bridesmaid->player, no cast, single-target
}

public enum IconID : uint
{
    RottingArrow = 189 // player->self
}

sealed class QuickNock(BossModule module) : Components.Cleave(module, (uint)AID.QuickNock, new AOEShapeCone(8.5f, 45f.Degrees()));
sealed class Tantrum(BossModule module) : Components.RaidwideCast(module, (uint)AID.Tantrum);

// 伴郎殭屍倒下時會對全體造成傷害 ⇒ 不主動打，用首領的箭一次解決；摯友殭屍會抓住玩家，優先打。
sealed class Guests(BossModule module) : BossComponent(module)
{
    public readonly List<Actor> BestMen = module.Enemies((uint)OID.BestMan);
    private readonly List<Actor> _bridesmaids = module.Enemies((uint)OID.Bridesmaid);

    public WPos? Horde()
    {
        var sum = new WDir();
        var alive = 0;
        var count = BestMen.Count;
        for (var i = 0; i < count; ++i)
        {
            if (!BestMen[i].IsDeadOrDestroyed)
            {
                sum += BestMen[i].Position.ToWDir();
                ++alive;
            }
        }
        return alive == 0 ? null : (sum / alive).ToWPos();
    }

    public override void AddGlobalHints(GlobalHints hints)
    {
        if (Horde() != null)
            hints.Add(Loc.T("Don't kill the zombies, lure them into the arrow!"));
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        var count = BestMen.Count;
        for (var i = 0; i < count; ++i)
            hints.SetPriority(BestMen[i], AIHints.Enemy.PriorityUndesirable);
        hints.PrioritizeTargetsByOID((uint)OID.Bridesmaid, 1);
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        Arena.Actors(BestMen, Colors.Object);
        Arena.Actors(_bridesmaids);
    }
}

sealed class RottingArrow(BossModule module) : BossComponent(module)
{
    private readonly Guests _guests = module.FindComponent<Guests>()!;
    private Actor? _target;
    private DateTime _activation;

    public override void OnEventIcon(Actor actor, uint iconID, ulong targetID)
    {
        if (iconID == (uint)IconID.RottingArrow)
        {
            _target = actor;
            _activation = WorldState.FutureTime(5.1d);
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.RottingArrow)
            _target = null;
    }

    public override void Update()
    {
        if (_target is { } target && (target.IsDeadOrDestroyed || WorldState.CurrentTime > _activation.AddSeconds(3d)))
            _target = null;
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (_target == actor && _guests.Horde() != null)
            hints.Add(Loc.T("Take the arrow into the zombies!"));
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (_target is not { } target)
            return;
        if (target != actor)
            hints.AddForbiddenZone(ShapeDistance.Circle(target.Position, 10f), _activation);
        else if (_guests.Horde() is WPos horde)
            hints.GoalZones.Add(hints.GoalSingleTarget(horde, 3f, 10f));
    }

    public override PlayerPriority CalcPriority(int pcSlot, Actor pc, int playerSlot, Actor player, ref uint customColor) => player == _target ? PlayerPriority.Danger : PlayerPriority.Irrelevant;

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        if (_target is { } target)
            Arena.AddCircle(target.Position, 10f, Colors.Danger);
    }
}

sealed class D241LiavinneStates : StateMachineBuilder
{
    public D241LiavinneStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<QuickNock>()
            .ActivateOnEnter<Tantrum>()
            .ActivateOnEnter<Guests>()
            .ActivateOnEnter<RottingArrow>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}

// 沒有錄影：場地＝碰撞地板裡放得下的最大圓（比房間小，保守側）。
// 刻意不做非人暴行的集合：沒有讀條，集合範圍與持續時間都沒有證據。
[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "LTS (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 24, NameID = 2852)]
public sealed class D241Liavinne(WorldState ws, Actor primary) : BossModule(ws, primary, new(33f, 90.5f), new ArenaBoundsCircle(19f));
