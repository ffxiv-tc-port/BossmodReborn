namespace BossMod.Stormblood.Raid.O9NChaos;

sealed class ChaoticDispersion(BossModule module) : Components.SingleTargetCast(module, (uint)AID.ChaoticDispersion);
sealed class DamningEdict(BossModule module) : Components.SimpleAOEs(module, (uint)AID.DamningEdict, new AOEShapeRect(60f, 30f));
// 兩對對向扇形先後判定，同時畫四個會把整圈都畫成危險區：只畫先到的一對。
sealed class Shockwave(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Shockwave, new AOEShapeCone(60f, 45f.Degrees()), 2);
sealed class BigBangSmall(BossModule module) : Components.SimpleAOEs(module, (uint)AID.BigBangSmall, 6f);
sealed class BigBangLarge(BossModule module) : Components.SimpleAOEs(module, (uint)AID.BigBangLarge, 15f);
sealed class FiendishOrbsLine(BossModule module) : Components.ChargeAOEs(module, (uint)AID.FiendishOrbsLine, 1.5f);
sealed class KnockStack(BossModule module) : Components.StackWithIcon(module, (uint)IconID.KnockStack, (uint)AID.KnockStack, 6f, 5.9d)
{
    // 點名後沒有放出來時自己收掉。
    public override void Update()
    {
        base.Update();
        if (Stacks.Count != 0)
            Stacks.RemoveAll(s => s.Target.IsDead || s.Activation.AddSeconds(3d) < WorldState.CurrentTime);
    }
}

// 距離衰減，標記後約 6 秒判定；真正的衰減範圍不明，照上游畫 15 碼並請被點名的人到場邊放。
sealed class KnockProximity(BossModule module) : Components.BaitAwayIcon(module, new AOEShapeCircle(15f), (uint)IconID.KnockProximity, (uint)AID.KnockProximity, 6d, true)
{
    private const float EdgeRadius = 17.5f;

    public override void Update()
    {
        base.Update();
        if (CurrentBaits.Count != 0)
            CurrentBaits.RemoveAll(b => b.Activation.AddSeconds(3d) < WorldState.CurrentTime);
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        base.AddHints(slot, actor, hints);
        if (HasActiveBaitOn(actor) && actor.Position.InCircle(Arena.Center, EdgeRadius))
            hints.Add(Loc.T("Bait to the edge!"));
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        base.AddAIHints(slot, actor, assignment, hints);
        var baits = CollectionsMarshal.AsSpan(CurrentBaits);
        for (var i = 0; i < baits.Length; ++i)
        {
            if (baits[i].Target == actor)
                hints.AddForbiddenZone(ShapeDistance.Circle(Arena.Center, EdgeRadius), baits[i].Activation);
        }
    }
}

// 混沌之水：標記後約 5.4 秒以本人為中心放甜甜圈，旁邊的人貼緊他或離開 10 碼。
sealed class ChaoticWater(BossModule module) : Components.BaitAwayIcon(module, new AOEShapeDonut(5f, 10f), (uint)IconID.DynamicFluid, (uint)AID.ChaoticWater, 5.4d, true)
{
    public override void Update()
    {
        base.Update();
        if (CurrentBaits.Count != 0)
            CurrentBaits.RemoveAll(b => b.Activation.AddSeconds(3d) < WorldState.CurrentTime);
    }
}

sealed class FiendishOrbsTether(BossModule module) : Components.CastHint(module, (uint)AID.FiendishOrbsVisual2, "Orb tether");

sealed class CycloneKnockback(BossModule module) : Components.SimpleKnockbacks(module, (uint)AID.CycloneKnockback, 10f, shape: new AOEShapeCircle(30f))
{
    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (Casters.Count == 0)
            return;
        ref readonly var c = ref Casters.Ref(0);
        var act = c.Activation;
        if (IsImmune(slot, act))
            return;
        var origin = c.Origin;
        var center = Arena.Center;
        hints.AddForbiddenZone(p => (p + 10f * (p - origin).Normalized()).InSquare(center, 19f) ? 1f : default, act);
    }
}

// 往南推 15 碼，南半場是地震地形 ⇒ 要站在最北邊 5 碼內，推完才不會落進去。
sealed class EarthquakeKnockback(BossModule module) : Components.SimpleKnockbacks(module, (uint)AID.EarthquakeKnockback, 15f, shape: new AOEShapeRect(40.5f, 20f), kind: Kind.DirForward)
{
    private static readonly AOEShapeRect pushedSouth = new(35f, 20f);
    private static readonly WPos pushedSouthOrigin = new(100f, 85f);
    private static readonly WPos northEdge = new(100f, 82f);

    public override void DrawArenaBackground(int pcSlot, Actor pc)
    {
        if (Casters.Count != 0)
            pushedSouth.Draw(Arena, pushedSouthOrigin, default);
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (Casters.Count == 0)
            return;
        hints.AddForbiddenZone(pushedSouth, pushedSouthOrigin, default, Casters.Ref(0).Activation);
        hints.GoalZones.Add(hints.GoalSingleTarget(northEdge, 2f, 10f));
    }
}
sealed class Blaze(BossModule module) : Components.RaidwideCast(module, (uint)AID.Blaze);
sealed class Tsunami(BossModule module) : Components.RaidwideCast(module, (uint)AID.Tsunami);
sealed class Cyclone(BossModule module) : Components.RaidwideCast(module, (uint)AID.Cyclone);
sealed class Earthquake(BossModule module) : Components.RaidwideCast(module, (uint)AID.Earthquake);
sealed class BowelsOfAgony(BossModule module) : Components.RaidwideCast(module, (uint)AID.BowelsOfAgony);

// 狀態到期時以本人為中心爆炸；同一時間有兩批不同到期時間的人，只移除到期那個人的散開。
sealed class Entropy(BossModule module) : Components.GenericStackSpread(module)
{
    public override void OnStatusGain(Actor actor, ActorStatus status)
    {
        if (status.ID == (uint)SID.Entropy)
            Spreads.Add(new(actor, 5f, status.ExpireAt));
    }

    public override void OnStatusLose(Actor actor, ActorStatus status)
    {
        if (status.ID == (uint)SID.Entropy)
            Spreads.RemoveAll(s => s.Target == actor);
    }
}

// 元素地形讀條（火＝外圈、水＝東西兩側、風＝中央龍捲、土＝南半）在讀完後持續到下一個元素地形或深層痛楚。
// 追蹤讀條後 9.4／12 秒地形收掉（照上游）；另設 100 秒上限防止殘留。
sealed class ElementalTerrain(BossModule module) : Components.GenericAOEs(module)
{
    private readonly List<AOEInstance> _aoes = [];
    private uint _current;
    private DateTime _expire = DateTime.MaxValue;

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        var id = spell.Action.ID;
        AOEShape? shape = id switch
        {
            (uint)AID.FireTerrain or (uint)AID.FireTerrain2 => new AOEShapeDonut(10f, 30f),
            (uint)AID.WaterTerrain => new AOEShapeRect(15f, 20f),
            (uint)AID.WindTerrain => new AOEShapeCircle(10f),
            (uint)AID.EarthTerrain => new AOEShapeRect(20f, 20f),
            _ => null
        };
        if (shape != null)
        {
            if (_current != id)
                _aoes.Clear();
            _current = id;
            _expire = DateTime.MaxValue;
            _aoes.Add(new(shape, spell.LocXZ, spell.Rotation, Module.CastFinishAt(spell)));
        }
        else if (id == (uint)AID.BowelsOfAgony)
        {
            _aoes.Clear();
            _current = default;
        }
        else if (_aoes.Count != 0 && id is (uint)AID.FiendishOrbsVisual1 or (uint)AID.FiendishOrbsVisual2)
        {
            _expire = WorldState.FutureTime(id == (uint)AID.FiendishOrbsVisual1 ? 9.4d : 12d);
        }
    }

    public override void Update()
    {
        if (_aoes.Count != 0 && (WorldState.CurrentTime > _expire || WorldState.CurrentTime > _aoes[0].Activation.AddSeconds(100d)))
        {
            _aoes.Clear();
            _current = default;
        }
    }
}

sealed class O9NChaosStates : StateMachineBuilder
{
    public O9NChaosStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<ChaoticDispersion>()
            .ActivateOnEnter<DamningEdict>()
            .ActivateOnEnter<Shockwave>()
            .ActivateOnEnter<BigBangSmall>()
            .ActivateOnEnter<BigBangLarge>()
            .ActivateOnEnter<FiendishOrbsLine>()
            .ActivateOnEnter<KnockStack>()
            .ActivateOnEnter<KnockProximity>()
            .ActivateOnEnter<ChaoticWater>()
            .ActivateOnEnter<FiendishOrbsTether>()
            .ActivateOnEnter<CycloneKnockback>()
            .ActivateOnEnter<EarthquakeKnockback>()
            .ActivateOnEnter<Blaze>()
            .ActivateOnEnter<Tsunami>()
            .ActivateOnEnter<Cyclone>()
            .ActivateOnEnter<Earthquake>()
            .ActivateOnEnter<BowelsOfAgony>()
            .ActivateOnEnter<Entropy>()
            .ActivateOnEnter<ElementalTerrain>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}

// 場地＝LGB 地形事件範圍圍出的 40×40 方形（中心 (100,100)）；台服碰撞地板延伸到 ±28，方形內每格都有地板。
[ModuleInfo(BossModuleInfo.Maturity.Contributed, StatesType = typeof(O9NChaosStates), Contributors = "ffxiv-tc-port", Expansion = BossModuleInfo.Expansion.Stormblood, Category = BossModuleInfo.Category.Raid, GroupType = BossModuleInfo.GroupType.CFC, GroupID = 587u, NameID = 7691u, SortOrder = 1)]
public sealed class O9NChaos(WorldState ws, Actor primary) : BossModule(ws, primary, new(100f, 100f), new ArenaBoundsSquare(20f));
