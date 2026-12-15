namespace BossMod.RealmReborn.Dungeon.D23HullbreakerIsle.D231Sasquatch;

// 首領 OID 沒有台服錄影：同名同模型的有 0xB98（上游用的、和本副本其他首領連號）與 0x13DF 兩列，兩個都註冊。
public enum OID : uint
{
    Boss = 0xB98, // R3.0
    BossAlt = 0x13DF,
    SmallfootSifaka = 0xB99 // R0.84
}

public enum AID : uint
{
    AutoAttack = 870, // Boss->player, no cast, single-target
    AutoAttackAdd = 872, // SmallfootSifaka->player, no cast, single-target
    RipeBanana = 2204, // Boss->self, no cast, single-target
    Browbeat = 2205, // Boss->player, no cast, single-target
    StoolPelt = 2206, // Boss->location, 2.5s cast, range 5 circle
    ChestThump = 2207, // Boss->self, no cast, range 50+R circle
    Streak = 2208 // Boss->player, no cast, width 6 rect charge
}

public enum IconID : uint
{
    Streak = 1 // player->self
}

sealed class StoolPelt(BossModule module) : Components.SimpleAOEs(module, (uint)AID.StoolPelt, 5f);
sealed class SmallfootSifaka(BossModule module) : Components.Adds(module, (uint)OID.SmallfootSifaka, 1);

// 衝到被點名的人為止 ⇒ 長度跟著距離走。
sealed class Streak(BossModule module) : Components.BaitAwayIcon(module, new AOEShapeRect(50f, 3f), (uint)IconID.Streak, (uint)AID.Streak, 4.7d)
{
    public override void Update()
    {
        base.Update();
        for (var i = CurrentBaits.Count - 1; i >= 0; --i)
        {
            ref var b = ref CurrentBaits.Ref(i);
            if (b.Activation.AddSeconds(3d) < WorldState.CurrentTime)
            {
                CurrentBaits.RemoveAt(i);
                continue;
            }
            var length = (b.Target.Position - b.Source.Position).Length();
            if (b.Shape is AOEShapeRect rect && rect.LengthFront != length)
                b.Shape = new AOEShapeRect(length, 3f);
        }
    }
}

// 捶胸期間（模型狀態 4）每隔約 6 秒一次全體傷害，讓香蕉掉到首領身上才會停。
sealed class ChestThump(BossModule module) : Components.CastCounter(module, (uint)AID.ChestThump)
{
    private bool _active;
    private DateTime _next;

    public override void OnActorModelStateChange(Actor actor, byte modelState, byte animState1, byte animState2)
    {
        if (actor == Module.PrimaryActor)
        {
            _active = modelState == 4;
            _next = _active ? WorldState.FutureTime(0.9d) : default;
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == WatchedAction)
        {
            ++NumCasts;
            if (_active)
                _next = WorldState.FutureTime(6.1d);
        }
    }

    public override void Update()
    {
        if (_active && _next.AddSeconds(6d) < WorldState.CurrentTime)
            _active = false;
    }

    public override void AddGlobalHints(GlobalHints hints)
    {
        if (_active)
            hints.Add(Loc.T("Stacking raidwides, drop bananas on the boss to interrupt!"));
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (_active)
            hints.AddPredictedDamage(Raid.WithSlot().Mask(), _next);
    }
}

sealed class D231SasquatchStates : StateMachineBuilder
{
    public D231SasquatchStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<StoolPelt>()
            .ActivateOnEnter<SmallfootSifaka>()
            .ActivateOnEnter<Streak>()
            .ActivateOnEnter<ChestThump>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}

// 沒有錄影：場地＝碰撞地板裡放得下的最大圓（比房間小，保守側）。
[ModuleInfo(BossModuleInfo.Maturity.Contributed, StatesType = typeof(D231SasquatchStates), PrimaryActorOID = (uint)OID.Boss, Contributors = "LTS (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 23, NameID = 2901)]
public sealed class D231Sasquatch(WorldState ws, Actor primary) : UnverifiedOidTrialModule(ws, primary, new(220f, -11.5f), new ArenaBoundsCircle(20.5f));

[ModuleInfo(BossModuleInfo.Maturity.Contributed, StatesType = typeof(D231SasquatchStates), PrimaryActorOID = (uint)OID.BossAlt, Contributors = "LTS (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 23, NameID = 2901)]
public sealed class D231SasquatchAlt(WorldState ws, Actor primary) : UnverifiedOidTrialModule(ws, primary, new(220f, -11.5f), new ArenaBoundsCircle(20.5f));
