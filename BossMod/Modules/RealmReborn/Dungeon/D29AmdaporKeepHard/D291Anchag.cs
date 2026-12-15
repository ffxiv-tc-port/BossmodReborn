namespace BossMod.RealmReborn.Dungeon.D29AmdaporKeepHard.D291Anchag;

public enum OID : uint
{
    Boss = 0xD60, // R2.52
    ForebodingStatue = 0xD61 // R2.07
}

public enum AID : uint
{
    AutoAttack = 3164, // Boss->players, no cast, range 8+R cone
    Geirrothr = 3165, // Boss->self, no cast, range 6+R cone
    HallOfSorrow = 3166, // Boss->location, 3.0s cast, range 8 circle
    Valfodr = 3167, // Boss->player, 3.0s cast, width 6 rect charge
    Yggr = 3168 // Helper->player, no cast, single-target
}

public enum IconID : uint
{
    Yggr = 15 // player->self
}

sealed class AutoAttack(BossModule module) : Components.Cleave(module, (uint)AID.AutoAttack, new AOEShapeCone(10.5f, 60f.Degrees()));
sealed class HallOfSorrow(BossModule module) : Components.SimpleAOEs(module, (uint)AID.HallOfSorrow, 8f);
sealed class Valfodr(BossModule module) : Components.BaitAwayChargeCast(module, (uint)AID.Valfodr, 3f);

// 被盯上的人要躲到災兆魔像後面。只給文字與連線，不叫 AI 走位：魔像擋不擋得住沒有台服證據。
sealed class Yggr(BossModule module) : BossComponent(module)
{
    private readonly List<Actor> _statues = module.Enemies((uint)OID.ForebodingStatue);
    private Actor? _target;
    private DateTime _expire;

    public override void OnEventIcon(Actor actor, uint iconID, ulong targetID)
    {
        if (iconID == (uint)IconID.Yggr)
        {
            _target = actor;
            _expire = WorldState.FutureTime(20d);
        }
    }

    public override void OnActorModelStateChange(Actor actor, byte modelState, byte animState1, byte animState2)
    {
        if (actor == Module.PrimaryActor && modelState == 0)
            _target = null;
    }

    public override void Update()
    {
        if (_target is { } target && (target.IsDeadOrDestroyed || _expire < WorldState.CurrentTime))
            _target = null;
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (actor == _target)
            hints.Add(Loc.T("Break line of sight behind a statue!"));
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        if (_target is { } target)
            Arena.AddLine(Module.PrimaryActor.Position, target.Position, Colors.Danger);
        Arena.Actors(_statues, Colors.Object, true);
    }
}

sealed class D291AnchagStates : StateMachineBuilder
{
    public D291AnchagStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<AutoAttack>()
            .ActivateOnEnter<HallOfSorrow>()
            .ActivateOnEnter<Valfodr>()
            .ActivateOnEnter<Yggr>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}

// 沒有錄影：場地位置與大小來自上游，已和台服碰撞地板比對過（範圍內都有地板）。
[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "LTS (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 29, NameID = 3272)]
public sealed class D291Anchag(WorldState ws, Actor primary) : BossModule(ws, primary, new(-124.2f, -0.25f), new ArenaBoundsSquare(19f));
