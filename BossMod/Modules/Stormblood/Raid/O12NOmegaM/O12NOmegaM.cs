namespace BossMod.Stormblood.Raid.O12NOmegaM;

sealed class EfficientBladework(BossModule module) : Components.SimpleAOEs(module, (uint)AID.EfficientBladework, 10f);
sealed class BeyondStrength(BossModule module) : Components.SimpleAOEs(module, (uint)AID.BeyondStrength, new AOEShapeDonut(10f, 40f));
sealed class OptimizedBlizzard(BossModule module) : Components.SimpleAOEs(module, (uint)AID.OptimizedBlizzard, new AOEShapeCross(40f, 5f));
sealed class SuperliminalSteel(BossModule module) : Components.SimpleAOEGroups(module, [(uint)AID.SuperliminalSteel1, (uint)AID.SuperliminalSteel2], new AOEShapeRect(80f, 18f));
sealed class Floodlight(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Floodlight, 6f);
sealed class Spotlight(BossModule module) : Components.StackWithCastTargets(module, (uint)AID.Spotlight, 6f);
sealed class OptimizedFire(BossModule module) : Components.SpreadFromCastTargets(module, (uint)AID.OptimizedFire, 5f);
sealed class SolarRay1(BossModule module) : Components.SingleTargetCast(module, (uint)AID.SolarRay1);
sealed class SolarRay2(BossModule module) : Components.SingleTargetCast(module, (uint)AID.SolarRay2);
sealed class OptimizedBladeDance1(BossModule module) : Components.SingleTargetCast(module, (uint)AID.OptimizedBladeDance1);
sealed class OptimizedBladeDance2(BossModule module) : Components.SingleTargetCast(module, (uint)AID.OptimizedBladeDance2);
sealed class SpotlightDuo(BossModule module) : Components.StackWithCastTargets(module, (uint)AID.SpotlightDuo, 6f);
sealed class Raidwides(BossModule module) : Components.RaidwideCasts(module, [(uint)AID.LaserShower1, (uint)AID.LaserShower2, (uint)AID.LaserShowerEnrage, (uint)AID.FirewallM, (uint)AID.FirewallF,
(uint)AID.CosmoMemory1, (uint)AID.CosmoMemory2, (uint)AID.CosmoMemoryAOE]);
sealed class Passage(BossModule module) : Components.CastHint(module, (uint)AID.LaserShowerEnrage, "Kill Omega-M!");
sealed class OpticalLaser(BossModule module) : Components.SimpleAOEs(module, (uint)AID.OpticalLaser, new AOEShapeRect(100f, 8f));
sealed class OptimizedSagittariusArrow(BossModule module) : Components.SimpleAOEs(module, (uint)AID.OptimizedSagittariusArrow, new AOEShapeRect(100f, 5f));

// 變形後有一發沒有讀條的劍擊（半徑 10）：變形M 之後約 12.1 秒、換成持劍型態之後約 6.2 秒。
// 以變形者當下位置預告，判定或逾時 3 秒後清除。
sealed class EfficientBladeworkHidden(BossModule module) : Components.GenericAOEs(module, (uint)AID.EfficientBladeworkHidden)
{
    private static readonly AOEShapeCircle circle = new(10f);
    private readonly AOEInstance[] _aoe = new AOEInstance[1];
    private ulong _casterID;
    private DateTime _activation;

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => _casterID != default ? _aoe : [];

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID is (uint)AID.SubjectSimulationM or (uint)AID.EfficientBladeworkTransform)
        {
            _casterID = caster.InstanceID;
            _activation = WorldState.FutureTime(spell.Action.ID == (uint)AID.SubjectSimulationM ? 12.1d : 6.2d);
            Update();
        }
        else if (spell.Action.ID == WatchedAction)
        {
            _casterID = default;
            ++NumCasts;
        }
    }

    public override void Update()
    {
        if (_casterID == default)
            return;
        if (WorldState.CurrentTime > _activation.AddSeconds(3d) || WorldState.Actors.Find(_casterID) is not Actor caster)
        {
            _casterID = default;
            return;
        }
        _aoe[0] = new(circle, caster.Position.Quantized(), default, _activation);
    }
}

// 能量放出沒有讀條：變形後約 6.2 秒以變形者為中心擊退 15 碼，場外即死。
sealed class Discharger(BossModule module) : Components.GenericKnockback(module, (uint)AID.Discharger)
{
    private const float Distance = 15f;
    private readonly Knockback[] _knockback = new Knockback[1];
    private ulong _casterID;
    private DateTime _activation;

    public override ReadOnlySpan<Knockback> ActiveKnockbacks(int slot, Actor actor) => _casterID != default ? _knockback : [];

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.DischargerTransform)
        {
            _casterID = caster.InstanceID;
            _activation = WorldState.FutureTime(6.2d);
            Update();
        }
        else if (spell.Action.ID == WatchedAction)
        {
            _casterID = default;
            ++NumCasts;
        }
    }

    public override void Update()
    {
        if (_casterID == default)
            return;
        if (WorldState.CurrentTime > _activation.AddSeconds(1d) || WorldState.Actors.Find(_casterID) is not Actor caster)
        {
            _casterID = default;
            return;
        }
        _knockback[0] = new(caster.Position.Quantized(), Distance, _activation);
    }

    public override bool DestinationUnsafe(int slot, Actor actor, WPos pos) => !Arena.InBounds(pos);

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (_casterID == default || IsImmune(slot, _activation))
            return;
        var origin = _knockback[0].Origin;
        var center = Arena.Center;
        // 落點要留在離邊緣 1 碼內側
        hints.AddForbiddenZone(p => (p + Distance * (p - origin).Normalized()).InCircle(center, 19f) ? 1f : default, _activation);
    }
}

// 急襲（散開）與歐米茄滑躍（分攤）同時點名、約 5.2 秒後判定。分攤標記 62 和聚光燈共用，
// 只有一秒內也出現急襲標記的那次才算滑躍；聚光燈有讀條，由 Spotlight／SpotlightDuo 處理。
sealed class GroundZero(BossModule module) : Components.UniformStackSpread(module, 6f, 6f)
{
    private readonly List<Actor> _pendingStacks = [];
    private DateTime _pendingUntil;
    private DateTime _pairedUntil;

    public override void OnEventIcon(Actor actor, uint iconID, ulong targetID)
    {
        if (iconID == (uint)IconID.GroundZero)
        {
            _pairedUntil = WorldState.FutureTime(1d);
            var activation = WorldState.FutureTime(5.2d);
            AddSpread(actor, activation);
            var count = _pendingStacks.Count;
            for (var i = 0; i < count; ++i)
                AddStack(_pendingStacks[i], activation);
            _pendingStacks.Clear();
        }
        else if (iconID == (uint)IconID.Stack)
        {
            if (WorldState.CurrentTime < _pairedUntil)
            {
                AddStack(actor, WorldState.FutureTime(5.2d));
            }
            else
            {
                _pendingStacks.Add(actor);
                _pendingUntil = WorldState.FutureTime(1d);
            }
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.GroundZero)
            Spreads.Clear();
        else if (spell.Action.ID == (uint)AID.ElectricSlide)
            Stacks.Clear();
    }

    public override void Update()
    {
        base.Update();
        var now = WorldState.CurrentTime;
        if (_pendingStacks.Count != 0 && now > _pendingUntil)
            _pendingStacks.Clear();
        if (Spreads.Count != 0)
            Spreads.RemoveAll(s => s.Activation.AddSeconds(3d) < now);
        if (Stacks.Count != 0)
            Stacks.RemoveAll(s => s.Activation.AddSeconds(3d) < now);
    }
}

// 隕石流星是距離衰減：被點名的人去場邊，其他人離開落點。
sealed class OptimizedMeteor(BossModule module) : Components.BaitAwayCast(module, (uint)AID.OptimizedMeteor, new AOEShapeCircle(10f), true)
{
    private const float EdgeRadius = 16f;

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        base.AddHints(slot, actor, hints);
        if (CurrentBaits.Count != 0 && ActiveBaitsOn(actor).Count != 0 && actor.Position.InCircle(Arena.Center, EdgeRadius))
            hints.Add(Loc.T("Bait meteor to the edge!"));
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        base.AddAIHints(slot, actor, assignment, hints);
        if (CurrentBaits.Count == 0)
            return;
        var baits = ActiveBaitsOn(actor);
        if (baits.Count != 0)
            hints.AddForbiddenZone(ShapeDistance.Circle(Arena.Center, EdgeRadius), baits[0].Activation);
    }
}

// 防護程式：身上的狀態決定打哪一個有效。
sealed class PacketFilter(BossModule module) : BossComponent(module)
{
    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (actor.FindStatus((uint)SID.PacketFilterF) != null)
            hints.Add(Loc.T("Attack Omega-M!"), false);
        else if (actor.FindStatus((uint)SID.PacketFilterM) != null)
            hints.Add(Loc.T("Attack Omega-F!"), false);
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        var immune = actor.FindStatus((uint)SID.PacketFilterM) != null ? Module.PrimaryActor.OID
            : actor.FindStatus((uint)SID.PacketFilterF) != null ? ((O12NOmegaM)Module).OmegaFOID : default;
        if (immune == default)
            return;
        var count = hints.PotentialTargets.Count;
        for (var i = 0; i < count; ++i)
        {
            var e = hints.PotentialTargets[i];
            if (e.Actor.OID == immune)
                e.Priority = AIHints.Enemy.PriorityInvincible;
        }
    }
}

// 共鳴程式：兩個首領靠近時戰鬥力提高，坦克把自己那隻拉開。
sealed class LocalResonance(BossModule module) : BossComponent(module)
{
    private bool Active()
    {
        if (Module.PrimaryActor.FindStatus((uint)SID.LocalResonance) != null)
            return true;
        var f = Module.Enemies(((O12NOmegaM)Module).OmegaFOID);
        var count = f.Count;
        for (var i = 0; i < count; ++i)
        {
            if (!f[i].IsDead && f[i].FindStatus((uint)SID.LocalResonance) != null)
                return true;
        }
        return false;
    }

    public override void AddGlobalHints(GlobalHints hints)
    {
        if (Active())
            hints.Add(Loc.T("Move bosses apart!"));
    }
}

sealed class O12NOmegaMStates : StateMachineBuilder
{
    public O12NOmegaMStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<Raidwides>()
            .ActivateOnEnter<Passage>()
            .ActivateOnEnter<Discharger>()
            .ActivateOnEnter<SpotlightDuo>()
            .ActivateOnEnter<GroundZero>()
            .ActivateOnEnter<OptimizedMeteor>()
            .ActivateOnEnter<PacketFilter>()
            .ActivateOnEnter<LocalResonance>()
            .ActivateOnEnter<EfficientBladework>()
            .ActivateOnEnter<EfficientBladeworkHidden>()
            .ActivateOnEnter<BeyondStrength>()
            .ActivateOnEnter<OptimizedBlizzard>()
            .ActivateOnEnter<SuperliminalSteel>()
            .ActivateOnEnter<Floodlight>()
            .ActivateOnEnter<Spotlight>()
            .ActivateOnEnter<OptimizedFire>()
            .ActivateOnEnter<SolarRay1>()
            .ActivateOnEnter<SolarRay2>()
            .ActivateOnEnter<OptimizedBladeDance1>()
            .ActivateOnEnter<OptimizedBladeDance2>()
            .ActivateOnEnter<OpticalLaser>()
            .ActivateOnEnter<OptimizedSagittariusArrow>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>()
            .Raw.Update = () => module.PrimaryActor.IsDeadOrDestroyed && ((O12NOmegaM)module).OmegaFDown();
    }
}

// 場地＝台服碰撞在 (100,100) 的圓形地板（半徑約 20），攻略說是圓形平台、會掉下去；半徑 20 的圓內每格都有地板。
public abstract class O12NOmegaM(WorldState ws, Actor primary) : UnverifiedOidTrialModule(ws, primary, new(100f, 100f), new ArenaBoundsCircle(20f))
{
    public readonly uint OmegaFOID = primary.OID + 1u;

    // M 先倒時 F 還在打，兩個都倒才結束。
    public bool OmegaFDown()
    {
        var f = Enemies(OmegaFOID);
        var count = f.Count;
        for (var i = 0; i < count; ++i)
        {
            if (f[i].IsTargetable && !f[i].IsDeadOrDestroyed)
                return false;
        }
        return true;
    }

    protected override void DrawEnemies(int pcSlot, Actor pc)
    {
        Arena.Actor(PrimaryActor);
        Arena.Actors(Enemies(OmegaFOID));
    }
}

[ModuleInfo(BossModuleInfo.Maturity.Contributed, StatesType = typeof(O12NOmegaMStates), PrimaryActorOID = (uint)OID.BossCandidateA, Contributors = "ffxiv-tc-port, croizat", Expansion = BossModuleInfo.Expansion.Stormblood, Category = BossModuleInfo.Category.Raid, GroupType = BossModuleInfo.GroupType.CFC, GroupID = 590u, NameID = 7633u, SortOrder = 1)]
public sealed class O12NOmegaMA(WorldState ws, Actor primary) : O12NOmegaM(ws, primary);

[ModuleInfo(BossModuleInfo.Maturity.Contributed, StatesType = typeof(O12NOmegaMStates), PrimaryActorOID = (uint)OID.BossCandidateB, Contributors = "ffxiv-tc-port, croizat", Expansion = BossModuleInfo.Expansion.Stormblood, Category = BossModuleInfo.Category.Raid, GroupType = BossModuleInfo.GroupType.CFC, GroupID = 590u, NameID = 7633u, SortOrder = 1)]
public sealed class O12NOmegaMB(WorldState ws, Actor primary) : O12NOmegaM(ws, primary);
