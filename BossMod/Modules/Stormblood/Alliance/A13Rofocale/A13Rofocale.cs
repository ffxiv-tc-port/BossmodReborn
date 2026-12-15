namespace BossMod.Stormblood.Alliance.A13Rofocale;

sealed class CrushHelm(BossModule module) : Components.SingleTargetCast(module, (uint)AID.CrushHelm1);
sealed class Chariot(BossModule module) : Components.BaitAwayChargeCast(module, (uint)AID.Chariot, 5f);
sealed class CryOfVictory(BossModule module) : Components.SimpleAOEGroups(module, [(uint)AID.CryOfVictory1, (uint)AID.CryOfVictory2], new AOEShapeCone(60f, 90f.Degrees()));
sealed class CrushWeapon(BossModule module) : Components.SimpleAOEs(module, (uint)AID.CrushWeapon, 6f);
sealed class EmbracePlace(BossModule module) : Components.SimpleAOEs(module, (uint)AID.EmbracePlace, 3f);
sealed class HeavenlySubjugation(BossModule module) : Components.RaidwideCast(module, (uint)AID.HeavenlySubjugation1);
sealed class PompAndCircumstance(BossModule module) : Components.ProximityAOEs(module, (uint)AID.PompAndCircumstance, 20f);
sealed class Karma(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Karma, new AOEShapeCone(30f, 45f.Degrees()));
sealed class UnholyDarkness(BossModule module) : Components.SimpleAOEs(module, (uint)AID.UnholyDarkness, 8f);
sealed class Adds(BossModule module) : Components.Adds(module, (uint)OID.Archaeodemon);

// 人馬戰車的點名比讀條早約 8 秒：先標出對象，讀條開始後改由 Chariot 畫到目標為止的長度。
sealed class ChariotBait(BossModule module) : Components.BaitAwayIcon(module, new AOEShapeRect(60f, 5f), (uint)IconID.Chariot, (uint)AID.Chariot, 8.3d)
{
    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        base.OnCastStarted(caster, spell);
        if (spell.Action.ID == (uint)AID.Chariot)
            CurrentBaits.Clear();
    }

    public override void Update()
    {
        base.Update();
        var limit = WorldState.FutureTime(-2d);
        for (var i = CurrentBaits.Count - 1; i >= 0; --i)
            if (CurrentBaits[i].Activation < limit)
                CurrentBaits.RemoveAt(i);
    }
}

// 王不可選取、繞場邊奔跑：沿跑動方向標出接下來約 45 度的弧。
sealed class ChariotRush(BossModule module) : Components.GenericAOEs(module)
{
    private const int Steps = 5;
    private static readonly AOEShapeCircle _shape = new(6f);
    private readonly AOEInstance[] _aoes = new AOEInstance[Steps];

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor)
    {
        var boss = Module.PrimaryActor;
        if (boss.IsTargetable || !boss.InCombat || boss.IsDeadOrDestroyed || boss.FindStatus((uint)SID.Sprint) == null)
            return [];

        var offset = boss.Position - Arena.Center;
        var step = (boss.Rotation.ToDirection().OrthoR().Dot(offset) < 0f ? -1f : 1f) * 11.25f.Degrees();
        for (var i = 0; i < Steps; ++i)
            _aoes[i] = new(_shape, Arena.Center + offset.Rotate(i * step), default, WorldState.FutureTime(i * 0.4d));
        return _aoes;
    }
}

// 蹂躪沿 8 字形衝撞，判定全部沒有讀條，只給走位提示。
sealed class TrampleHint(BossModule module) : BossComponent(module)
{
    private DateTime _expire;

    public override void AddGlobalHints(GlobalHints hints)
    {
        if (WorldState.CurrentTime < _expire)
            hints.Add(Loc.T("Figure-8 trample: stay inside the loops or outside!"));
    }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.TrampleStart)
            _expire = WorldState.FutureTime(20d);
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.TrampleEnd)
            _expire = default;
    }
}

// 抱擁留下的陷阱：看起來只有 3 米，踩進去會炸 7 米。
sealed class EmbraceTraps(BossModule module) : Components.GenericAOEs(module)
{
    private static readonly AOEShapeCircle _shape = new(7f);
    private readonly List<(WPos Pos, DateTime Expire)> _traps = [];
    private readonly List<AOEInstance> _aoes = [];

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor)
    {
        _aoes.Clear();
        foreach (var (pos, _) in _traps)
            _aoes.Add(new(_shape, pos));
        return CollectionsMarshal.AsSpan(_aoes);
    }

    public override void OnCastFinished(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.EmbracePlace)
            _traps.Add((spell.LocXZ, WorldState.FutureTime(18d)));
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.EmbraceTrigger)
            Remove(caster.Position);
    }

    public override void OnActorDestroyed(Actor actor)
    {
        if (actor.OID == (uint)OID.Embrace)
            Remove(actor.Position);
    }

    public override void Update()
    {
        var now = WorldState.CurrentTime;
        _traps.RemoveAll(t => t.Expire < now);
    }

    private void Remove(WPos pos)
    {
        var i = _traps.FindIndex(t => t.Pos.AlmostEqual(pos, 2f));
        if (i >= 0)
            _traps.RemoveAt(i);
    }
}

// 暗黑魔法陣：每個圈要一個人踩。
sealed class DarkGeas(BossModule module) : AllianceTowers(module)
{
    private static bool IsDarkCircle(uint oid) => oid is (uint)OID.DarkCircle1 or >= (uint)OID.DarkCircle2 and <= (uint)OID.DarkCircle12;

    public override void OnActorEAnim(Actor actor, uint state)
    {
        if (!IsDarkCircle(actor.OID))
            return;
        if (state == 0x00040004u)
        {
            Remove(actor.Position);
            Towers.Add(new(actor.Position.Quantized(), 2f, activation: WorldState.FutureTime(20d)));
        }
        else if (state == 0x00010002u)
        {
            Remove(actor.Position);
        }
    }

    public override void OnActorDestroyed(Actor actor)
    {
        if (IsDarkCircle(actor.OID))
            Remove(actor.Position);
    }

    public override void Update()
    {
        var limit = WorldState.FutureTime(-5d);
        Towers.RemoveAll(t => t.Activation < limit);
    }

    private void Remove(WPos pos) => Towers.RemoveAll(t => t.Position.AlmostEqual(pos, 1f));
}

// 對地點讀條的矩形（CastType 12）：從施放者起算、朝讀條落點，長度固定 60（EXD），不是到落點為止。
sealed class Maverick(BossModule module) : Components.GenericAOEs(module)
{
    private readonly List<AOEInstance> _aoes = [];
    private static readonly AOEShapeRect _shape = new(60f, 8f);

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID is (uint)AID.Maverick1 or (uint)AID.Maverick2 or (uint)AID.Maverick3)
        {
            var dir = spell.LocXZ - caster.Position;
            var rot = dir.LengthSq() > 0.01f ? Angle.FromDirection(dir) : spell.Rotation;
            _aoes.Add(new(_shape, caster.Position.Quantized(), rot, Module.CastFinishAt(spell), actorID: caster.InstanceID));
        }
    }

    public override void OnCastFinished(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID is (uint)AID.Maverick1 or (uint)AID.Maverick2 or (uint)AID.Maverick3)
        {
            var id = caster.InstanceID;
            for (var i = _aoes.Count - 1; i >= 0; --i)
                if (_aoes[i].ActorID == id)
                    _aoes.RemoveAt(i);
        }
    }
}

// 場地＝碰撞資料的圓形（中心 (106,-191)、半徑約 29.8）。
[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "The Combat Reborn Team, ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 281, NameID = 6941)]
public sealed class A13Rofocale(WorldState ws, Actor primary) : BossModule(ws, primary, new(106f, -191f), new ArenaBoundsCircle(29.5f));
