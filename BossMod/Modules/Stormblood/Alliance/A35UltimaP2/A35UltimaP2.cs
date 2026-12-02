namespace BossMod.Stormblood.Alliance.A35UltimaP2;

class Redemption(BossModule module) : Components.SingleTargetCast(module, (uint)AID.Redemption);
class Auralight1(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Auralight1, new AOEShapeRect(50, 5));
class Auralight2(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Auralight2, new AOEShapeRect(25, 5));
class Bombardment(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Bombardment, 6);
class Embrace2(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Embrace2, 3);
class GrandCrossAOE(BossModule module) : Components.SimpleAOEs(module, (uint)AID.GrandCrossAOE, new AOEShapeCross(60, 7.5f));
class Holy(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Holy, 2);
class HolyIVBait(BossModule module) : Components.SimpleAOEs(module, (uint)AID.HolyIVBait, 6);
class HolyIVSpread(BossModule module) : Components.SpreadFromCastTargets(module, (uint)AID.HolyIVSpread, 6);
class Plummet(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Plummet, new AOEShapeRect(15, 7.5f));

// 光波：場邊的 Dominion1 模型狀態變 24 後約 9 秒，沿面向打 70×10 的直線（不讀條）。
// 最後都停在北緣 x=605 朝南、南緣 x=585／625 朝北；每場第一次先出現在往西 10 碼處，發射前約 2.3 秒才滑過去
// ⇒ 在邊緣上的畫最近那條固定線；不在邊緣、或離固定線超過 10.5 碼，照當下位置畫。
sealed class RayOfLight(BossModule module) : Components.GenericAOEs(module, (uint)AID.RayOfLight2)
{
    private const byte ChargingModelState = 24;
    private static readonly AOEShapeRect rect = new(70f, 5f);
    private static readonly float[] northLanes = [605f], southLanes = [585f, 625f];
    private readonly List<(Actor Caster, DateTime Activation)> _casters = new(3);
    private readonly List<AOEInstance> _aoes = new(3);

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    public override void OnActorModelStateChange(Actor actor, byte modelState, byte animState1, byte animState2)
    {
        if (actor.OID == (uint)OID.Dominion1 && modelState == ChargingModelState)
        {
            Remove(actor);
            _casters.Add((actor, WorldState.FutureTime(9d)));
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        base.OnEventCast(caster, spell);
        if (spell.Action.ID == (uint)AID.RayOfLight1)
            Remove(caster);
    }

    public override void Update()
    {
        _aoes.Clear();
        // 漏掉發射事件時的上限：生效時間過了 2 秒還在就撤掉。
        var limit = WorldState.FutureTime(-2d);
        for (var i = _casters.Count - 1; i >= 0; --i)
        {
            var (c, at) = _casters[i];
            if (c.IsDeadOrDestroyed || at < limit)
                _casters.RemoveAt(i);
            else
                _aoes.Add(new(rect, LaneOrigin(c.Position), c.Rotation, at));
        }
    }

    private static WPos LaneOrigin(WPos pos)
    {
        var lanes = Math.Abs(pos.Z + 630f) < 1f ? northLanes : Math.Abs(pos.Z + 570f) < 1f ? southLanes : null;
        if (lanes == null)
            return pos.Quantized();
        var best = pos;
        var bestDist = 10.5f;
        for (var i = 0; i < lanes.Length; ++i)
        {
            var d = Math.Abs(lanes[i] - pos.X);
            if (d < bestDist)
            {
                bestDist = d;
                best = new(lanes[i], pos.Z);
            }
        }
        return best.Quantized();
    }

    private void Remove(Actor actor)
    {
        for (var i = _casters.Count - 1; i >= 0; --i)
            if (_casters[i].Caster == actor)
                _casters.RemoveAt(i);
    }
}

// 擁抱的陷阱：落點讀條結束後留下，有人踩進去立刻炸、沒人踩約 16.3 秒後自己炸，半徑 7 ⇒ 從讀條開始到炸掉都當危險。
sealed class EmbraceTrap(BossModule module) : Components.GenericAOEs(module, (uint)AID.Embrace3)
{
    private static readonly AOEShapeCircle circle = new(7f);
    private readonly List<AOEInstance> _aoes = new(4);

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.Embrace2)
            _aoes.Add(new(circle, spell.LocXZ, default, Module.CastFinishAt(spell)));
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == WatchedAction)
        {
            ++NumCasts;
            var pos = caster.Position;
            _aoes.RemoveAll(a => a.Origin.InCircle(pos, 1f));
        }
    }

    public override void Update()
    {
        // 漏掉爆炸事件時的上限：自爆時間（約 16.3 秒）再多留 2 秒。
        var limit = WorldState.FutureTime(-18.5d);
        _aoes.RemoveAll(a => a.Activation < limit);
    }
}

class Cataclysm(BossModule module) : Components.StayMove(module)
{
    public override void OnStatusGain(Actor actor, ActorStatus status)
    {
        if ((SID)status.ID == SID.AccelerationBomb && Raid.FindSlot(actor.InstanceID) is var slot && slot >= 0)
            PlayerStates[slot] = new(Requirement.Stay, status.ExpireAt);
    }

    public override void OnStatusLose(Actor actor, ActorStatus status)
    {
        if ((SID)status.ID == SID.AccelerationBomb && Raid.FindSlot(actor.InstanceID) is var slot && slot >= 0)
            PlayerStates[slot] = default;
    }
}

[ModuleInfo(BossModuleInfo.Maturity.WIP, Contributors = "The Combat Reborn Team", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 636, NameID = 7909)]
public class A35UltimaP2(WorldState ws, Actor primary) : BossModule(ws, primary, new(600, -600), new ArenaBoundsSquare(30));
