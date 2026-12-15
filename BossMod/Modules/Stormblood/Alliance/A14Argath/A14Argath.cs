namespace BossMod.Stormblood.Alliance.A14Argath;

sealed class Raidwides(BossModule module) : Components.RaidwideCasts(module, [(uint)AID.FireIV, (uint)AID.DarkUltima, (uint)AID.UnholySacrifice]);
sealed class CripplingBlow(BossModule module) : Components.SingleTargetCast(module, (uint)AID.CripplingBlow);
sealed class CrushWeapon(BossModule module) : Components.SimpleAOEs(module, (uint)AID.CrushWeapon, 6f);
sealed class Soulfix(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Soulfix, 12f);
sealed class Heartless(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Heartless, new AOEShapeRect(61f, 5.5f));
sealed class Unrelenting(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Unrelenting, new AOEShapeCone(60.5f, 7.5f.Degrees()));
sealed class SelfDetonate(BossModule module) : Components.SimpleAOEs(module, (uint)AID.SelfDetonate, 7.6f);
sealed class ColdbloodIn(BossModule module) : Components.SimpleAOEs(module, (uint)AID.ColdbloodIn, new AOEShapeDonut(6f, 66f));
sealed class ColdbloodOut(BossModule module) : Components.ProximityAOEs(module, (uint)AID.ColdbloodOut, 30f);
sealed class GnawingDread(BossModule module) : Components.TemporaryMisdirection(module, (uint)AID.GnawingDread);
sealed class Adds(BossModule module) : Components.AddsMulti(module, [(uint)OID.Shade, (uint)OID.ShardOfEmptiness], 1);

// 變成死區的地板：一塊一塊由地上物件的動畫開關。
sealed class JudgmentBlade(BossModule module) : Components.GenericAOEs(module)
{
    private static readonly AOEShapeRect _shape = new(5.5f, 5.5f, 5.5f);
    private readonly List<AOEInstance> _aoes = [];

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    public override void OnActorEAnim(Actor actor, uint state)
    {
        if (actor.OID != (uint)OID.JudgmentBladeTile || state is not (0x00040008u or 0x00010040u))
            return;
        Remove(actor.InstanceID);
        if (state == 0x00040008u)
            _aoes.Add(new(_shape, actor.Position.Quantized(), default, WorldState.CurrentTime, actorID: actor.InstanceID));
    }

    public override void OnActorDestroyed(Actor actor)
    {
        if (actor.OID == (uint)OID.JudgmentBladeTile)
            Remove(actor.InstanceID);
    }

    private void Remove(ulong id) => _aoes.RemoveAll(a => a.ActorID == id);
}

// 狐雞鼠的塔：有人踩＝鼠擊（只打塔內），沒人踩＝雞打（全場）。
sealed class Trepidation(BossModule module) : AllianceTowers(module)
{
    public override void OnActorEState(Actor actor, ushort state)
    {
        if (actor.OID == (uint)OID.TrepidationTower && state is 0x000C or 0x0014 && !Towers.Any(t => t.Position.AlmostEqual(actor.Position, 1f)))
            Towers.Add(new(actor.Position.Quantized(), 5f, activation: WorldState.FutureTime(9.7d)));
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID is (uint)AID.RailOfTheRat or (uint)AID.RailOfTheRooster)
        {
            ++NumCasts;
            Towers.RemoveAll(t => t.Position.AlmostEqual(caster.Position, 2f));
        }
    }

    public override void Update()
    {
        var limit = WorldState.FutureTime(-2d);
        Towers.RemoveAll(t => t.Activation < limit);
    }
}

// 阿加斯之影的連線：兩隻互連時要拉開，連到玩家時只提示對象。
sealed class ShadeTethers(BossModule module) : BossComponent(module)
{
    private readonly List<(Actor Source, Actor Target, bool Pair)> _tethers = [];

    public override void OnTethered(Actor source, ActorTetherInfo tether)
    {
        if (source.OID == (uint)OID.Shade && tether.ID is (uint)TetherID.ShadePair or (uint)TetherID.ShadePlayer && WorldState.Actors.Find(tether.Target) is { } target)
        {
            var pair = tether.ID == (uint)TetherID.ShadePair;
            if (!_tethers.Any(t => t.Pair == pair && (t.Source == source && t.Target == target || pair && t.Source == target && t.Target == source)))
                _tethers.Add((source, target, pair));
        }
    }

    public override void OnUntethered(Actor source, ActorTetherInfo tether)
    {
        if (tether.ID is (uint)TetherID.ShadePair or (uint)TetherID.ShadePlayer)
        {
            var pair = tether.ID == (uint)TetherID.ShadePair;
            _tethers.RemoveAll(t => t.Pair == pair && (t.Source == source || pair && t.Target == source));
        }
    }

    public override void Update() => _tethers.RemoveAll(t => t.Source.IsDeadOrDestroyed || t.Target.IsDeadOrDestroyed);

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        foreach (var (source, target, _) in _tethers)
            Arena.AddLine(source.Position, target.Position, Colors.Danger);
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        var id = actor.InstanceID;
        if (_tethers.Any(t => t.Pair && (t.Source.TargetID == id || t.Target.TargetID == id)))
            hints.Add(Loc.T("Separate adds!"));
        if (_tethers.Any(t => !t.Pair && t.Target == actor))
            hints.Add(Loc.T("Add is tethered to you!"), false);
    }
}

// 神諭：真實的面具＝照指令做，虛假的面具＝反著做；結算是無讀條的神罰，時間軸上固定在面具後約 8 秒。
// 指令看頭上標記或狀態，狀態有到期時間就以它為準；面具或指令任一沒看到就不給要求（猜錯會吃懲罰）。
// 神罰沒來時在預估結算 3 秒後自行清掉。
sealed class CommandState(BossModule module) : BossComponent(module)
{
    public bool? Truth;
    public DateTime Activation;
    public readonly bool[] Flee = new bool[PartyState.MaxAllies];
    public readonly bool[] Turn = new bool[PartyState.MaxAllies];

    public override void OnEventIcon(Actor actor, uint iconID, ulong targetID)
    {
        if (iconID is not (uint)IconID.CommandFlee and not (uint)IconID.CommandTurn)
            return;
        var slot = Raid.FindSlot(actor.InstanceID);
        if (slot < 0)
            return;
        if (iconID == (uint)IconID.CommandFlee)
            Flee[slot] = true;
        else
            Turn[slot] = true;
    }

    public override void OnStatusGain(Actor actor, ActorStatus status)
    {
        if (status.ID is not (uint)SID.DivineCommandmentFlee and not (uint)SID.DivineCommandmentTurn)
            return;
        var slot = Raid.FindSlot(actor.InstanceID);
        if (slot < 0)
            return;
        if (status.ID == (uint)SID.DivineCommandmentFlee)
            Flee[slot] = true;
        else
            Turn[slot] = true;
        if (status.ExpireAt > Activation && status.ExpireAt < WorldState.FutureTime(30d))
            Activation = status.ExpireAt;
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        switch (spell.Action.ID)
        {
            case (uint)AID.MaskOfTruth:
            case (uint)AID.MaskOfLies:
                Truth = spell.Action.ID == (uint)AID.MaskOfTruth;
                if (Activation <= WorldState.CurrentTime)
                    Activation = WorldState.FutureTime(8d);
                break;
            case (uint)AID.TheWord:
                Reset();
                break;
        }
    }

    public override void Update()
    {
        if (Activation != default && WorldState.CurrentTime > Activation.AddSeconds(3d))
            Reset();
    }

    private void Reset()
    {
        Truth = null;
        Activation = default;
        Array.Clear(Flee);
        Array.Clear(Turn);
    }
}

sealed class CommandFlee(BossModule module) : Components.StayMove(module)
{
    private readonly CommandState? _state = module.FindComponent<CommandState>();

    public override void Update()
    {
        if (_state == null)
            return;
        for (var i = 0; i < PlayerStates.Length; ++i)
        {
            if (_state.Truth is bool truth && _state.Flee[i])
            {
                var s = new PlayerState(truth ? Requirement.Move : Requirement.Stay, _state.Activation);
                SetState(i, in s);
            }
            else if (PlayerStates[i].Requirement != Requirement.None)
            {
                ClearState(i);
            }
        }
    }
}

sealed class CommandTurn(BossModule module) : Components.GenericGaze(module)
{
    private readonly CommandState? _state = module.FindComponent<CommandState>();
    private readonly Eye[] _eye = new Eye[1];

    public override ReadOnlySpan<Eye> ActiveEyes(int slot, Actor actor)
    {
        if (_state?.Truth is not bool truth || slot < 0 || slot >= _state.Turn.Length || !_state.Turn[slot])
            return [];
        _eye[0] = new(Module.PrimaryActor.Position, _state.Activation, inverted: !truth);
        return _eye;
    }
}

// 場地＝碰撞資料的正方形地板（中心 (106,-386)、半邊 27），內縮 0.5。
[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "The Combat Reborn Team, ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 281, NameID = 6925)]
public sealed class A14Argath(WorldState ws, Actor primary) : BossModule(ws, primary, new(106f, -386f), new ArenaBoundsSquare(26.5f));
