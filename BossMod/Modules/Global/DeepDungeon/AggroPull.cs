using BossMod.Autorotation;

namespace BossMod.Global.DeepDungeon;

// 去下一個房間的路整個被未仇恨怪的偵測範圍蓋住、又繞不過去時：傳送裝置還沒開就把那隻單獨引到範圍外打，已經開了就在範圍外等空檔。
// 契約：只在戰鬥外、一次一隻；會連帶引來別隻、高風險或引不動的一律不開打，退回既有的「放寬邊距→讓路」。跨幀只存 id、座標與時間。
public abstract partial class AutoClear
{
    #region 純函式（離線探針直接呼叫）

    public enum AggroPullVerdict { Pull, Risky, GaveUp, NoShot, Crowded }

    /// <summary>可不可以把擋路的這隻引過來打。</summary>
    /// <param name="shotRange">開怪技射程；0＝這個等級沒有可用的開怪技。</param>
    /// <param name="crowdedHere">玩家現在的位置在別隻未仇恨怪的範圍內。</param>
    /// <param name="crowdedThere">目標的位置在別隻未仇恨怪的範圍內；只有要走過去時才算數。</param>
    public static AggroPullVerdict DecideAggroPull(bool risky, bool gaveUp, float shotRange, float distance, bool crowdedHere, bool crowdedThere)
        => risky ? AggroPullVerdict.Risky
            : gaveUp ? AggroPullVerdict.GaveUp
            : shotRange <= 0f ? AggroPullVerdict.NoShot
            : crowdedHere || crowdedThere && distance > shotRange ? AggroPullVerdict.Crowded
            : AggroPullVerdict.Pull;

    public enum AggroPullStep { Hold, Walk, Done, Cancel, GiveUp }

    /// <summary>引怪途中每幀走一步：先站在原地用射程內的技能，打不到或引不動才走近。</summary>
    /// <remarks>契約：最多 <see cref="AggroPullMaxSeconds"/> 秒；走近只在目標旁邊沒有別隻的範圍時才做。</remarks>
    public static AggroPullStep StepAggroPull(double elapsed, bool engaged, bool interrupted, bool inRange, bool crowdedHere, bool crowdedThere)
        => engaged ? AggroPullStep.Done
            : interrupted ? AggroPullStep.Cancel
            : crowdedHere || elapsed >= AggroPullMaxSeconds ? AggroPullStep.GiveUp
            : inRange && elapsed < AggroPullStandSeconds ? AggroPullStep.Hold
            : crowdedThere ? AggroPullStep.GiveUp : AggroPullStep.Walk;

    /// <summary><paramref name="at"/> 在不在 <paramref name="except"/> 以外任何一隻未仇恨怪的整圓內。用整圓：開打後人會動、怪會轉向。</summary>
    public static bool AggroCrowded(AIHints hints, WPos at, Actor except, float radius, bool inPotd)
    {
        var count = hints.PotentialTargets.Count;
        for (var i = 0; i < count; ++i)
        {
            var m = hints.PotentialTargets[i].Actor;
            if (m.InstanceID == except.InstanceID || m.AggroPlayer || m.InCombat || m.IsDeadOrDestroyed)
                continue;
            var r = m.HitboxRadius + radius + (inPotd && IsMimicOid(m.OID) ? MimicExtraRadius : 0f);
            if ((m.Position - at).LengthSq() <= r * r)
                return true;
        }
        return false;
    }

    #endregion

    private const double AggroPullMaxSeconds = 12d;
    private const double AggroPullStandSeconds = 4d;

    /// <summary>有遠程開怪技卻引不動（多半是視線被擋）時走到這麼近（碼）。</summary>
    private const float AggroPullCloseRange = 8f;

    private ulong _aggroPullId;
    private DateTime _aggroPullSince;
    private WPos? _aggroHoldAnchor;
    private Func<WPos, float>? _aggroHoldGoal, _aggroPullWalkGoal;
    private WPos _aggroPullWalkAt;
    private float _aggroPullWalkRange;
    private DateTime _aggroGapSince, _aggroGapUntil;
    private bool _aggroOpenBlockedLogged;
    private int _aggroSumPull, _aggroSumPullDone;
    private readonly HashSet<ulong> _aggroPullGaveUp = [], _aggroPullRefused = [], _aggroGapDone = [];

    /// <summary>正站著引怪或等空檔：站著不動是刻意的，6 秒卡住偵測不要因此放棄目標房間。</summary>
    private bool AggroHolding => _aggroPullId != 0 || World.CurrentTime < _aggroGapUntil;

    private void ResetAggroPull()
    {
        _aggroPullId = 0;
        _aggroGapUntil = default;
        _aggroOpenBlockedLogged = false;
        _aggroSumPull = _aggroSumPullDone = 0;
        _aggroPullGaveUp.Clear();
        _aggroPullRefused.Clear();
        _aggroGapDone.Clear();
    }

    /// <summary>判定繞不過去、要放寬邊距或讓路之前呼叫；回 true＝改成引怪或等空檔，這一幀不放寬也不讓路。</summary>
    /// <param name="doorMob">真的蓋住下一個門口的那隻。</param>
    /// <param name="nearMob">人正貼著的那隻；只在 <paramref name="final"/>（已經要讓路）時才拿來當擋路的。</param>
    private bool TryUnblockAggro(Actor player, AIHints hints, Actor? doorMob, Actor? nearMob, bool approaching, bool inside, bool final, float radius, bool inPotd, DateTime now)
    {
        // 走向寶箱、傳送裝置、光點時另有延後與等待的規則
        if (approaching)
            return false;
        if (Palace.PassageActive)
            return doorMob != null && WaitAggroGap(player, doorMob, inside, now);
        if (!Config.AggroPullBlocker || inside || (doorMob ?? (final ? nearMob : null)) is not Actor mob || !AggroPullAllowed(player))
            return false;
        // 玩家自己選了別的敵人＝他有打算，不換他的目標
        if (World.Actors.Find(player.TargetID) is Actor t && !t.IsAlly && !t.IsDeadOrDestroyed && t.InstanceID != mob.InstanceID)
            return false;

        var range = OpenerRange(player);
        var dist = player.DistanceToHitbox(mob);
        var verdict = DecideAggroPull(RiskyToPull(mob, player), _aggroPullGaveUp.Contains(mob.InstanceID), range, dist,
            AggroCrowded(hints, player.Position, mob, radius, inPotd), AggroCrowded(hints, mob.Position, mob, radius, inPotd));
        if (verdict != AggroPullVerdict.Pull)
        {
            if (verdict != AggroPullVerdict.GaveUp && _aggroPullRefused.Add(mob.InstanceID))
                Service.Logger.Information($"[DD] 引開擋路的怪：樓層 {Palace.Floor}，「{mob.Name}」（NameID {mob.NameID}、{dist:f1}y 外）擋住去路但不引（{verdict switch
                {
                    AggroPullVerdict.Risky => "高風險或身上有危險增益",
                    AggroPullVerdict.NoShot => "這個等級沒有可用的開怪技",
                    _ => "會連帶引來別隻"
                }}）⇒ 照舊放寬邊距／讓路。");
            return false;
        }

        (_aggroPullId, _aggroPullSince) = (mob.InstanceID, now);
        _aggroHoldAnchor = null;
        _aggroProgressSample = null;
        AggroSumTouch();
        ++_aggroSumPull;
        Service.Logger.Information($"[DD] 引開擋路的怪：樓層 {Palace.Floor}，「{mob.Name}」（NameID {mob.NameID}、{dist:f1}y 外、開怪技射程 {range:f0}y）的範圍蓋住去路、傳送裝置還沒開" +
            $" ⇒ {(dist <= range ? "站在範圍外先出手引過來" : "走過去引")}，最多 {AggroPullMaxSeconds:f0} 秒。");
        return true;
    }

    /// <summary>傳送裝置已開：不值得再打，在範圍外等怪走開或轉向；每隻每層只等一次。</summary>
    private bool WaitAggroGap(Actor player, Actor doorMob, bool inside, DateTime now)
    {
        var wait = Config.AggroPullBlocker && !inside && !_aggroGapDone.Contains(doorMob.InstanceID) ? Config.AggroPassageWaitSeconds : 0f;
        if (!_aggroOpenBlockedLogged)
        {
            _aggroOpenBlockedLogged = true;
            Service.Logger.Information($"[DD] 傳送裝置已開仍被整間蓋住：樓層 {Palace.Floor}，下一個門口在「{doorMob.Name}」（NameID {doorMob.NameID}、{player.DistanceToHitbox(doorMob):f1}y 外）的範圍內" +
                $" ⇒ {(wait > 0f ? $"在範圍外等空檔，最多 {wait:f0} 秒" : "照舊放寬邊距／讓路")}。本層只記一次。");
        }
        if (wait <= 0f)
            return false;
        _aggroGapDone.Add(doorMob.InstanceID);
        (_aggroGapSince, _aggroGapUntil) = (now, now.AddSeconds(wait));
        _aggroHoldAnchor = null;
        _aggroProgressSample = null;
        return true;
    }

    /// <summary>等空檔中就把人留在原地；門口露出來或人進了範圍就結束。回 true＝這一幀站著是刻意的。</summary>
    private bool UpdateAggroGap(Actor player, AIHints hints, Actor? doorMob, bool inside, DateTime now)
    {
        if (now >= _aggroGapUntil)
            return false;
        if (doorMob == null || inside)
        {
            Service.Logger.Information($"[DD] 等空檔：樓層 {Palace.Floor}，等了 {(now - _aggroGapSince).TotalSeconds:f1} 秒，{(inside ? "怪走過來了" : "門口空出來了")} ⇒ 重新規劃路線。");
            _aggroGapUntil = default;
            return false;
        }
        AddAggroHoldGoal(player, hints);
        return true;
    }

    private bool AggroPullAllowed(Actor player)
        => Config.AggroPullBlocker && !Palace.PassageActive && AiDriving() && !HoardWalkSteering && !IsPlayerTransformed(player) && !TravelBlockedByHP(player)
            && (player.CastInfo != null || !IsInteracting(player));

    /// <summary>引怪途中每幀呼叫：鎖定目標、把人留在原地或走近、推開怪技。回 true＝這一幀由它決定目標。</summary>
    private bool UpdateAggroPull(Actor player, AIHints hints)
    {
        if (_aggroPullId == 0)
            return false;
        var target = World.Actors.Find(_aggroPullId);
        var radius = Config.AggroAvoidRadius;
        var inPotd = Palace.DungeonId == DeepDungeonState.DungeonType.POTD;
        var elapsed = (World.CurrentTime - _aggroPullSince).TotalSeconds;
        var gone = target == null || target.IsDeadOrDestroyed || !hints.PathfindMapBounds.Contains(target.Position - hints.PathfindMapCenter);
        var step = StepAggroPull(elapsed, player.InCombat || !gone && (target!.AggroPlayer || target.InCombat), gone || !AggroPullAllowed(player),
            !gone && player.DistanceToHitbox(target!) <= OpenerRange(player) - 0.5f,
            !gone && AggroCrowded(hints, player.Position, target!, radius, inPotd), !gone && AggroCrowded(hints, target!.Position, target, radius, inPotd));
        if (step is not (AggroPullStep.Hold or AggroPullStep.Walk))
        {
            if (step == AggroPullStep.Done)
                ++_aggroSumPullDone;
            else if (step == AggroPullStep.GiveUp)
                _aggroPullGaveUp.Add(_aggroPullId);
            Service.Logger.Information($"[DD] 引開擋路的怪：樓層 {Palace.Floor}，「{target?.Name ?? "已消失"}」{elapsed:f1} 秒後" + step switch
            {
                AggroPullStep.Done => $"進入戰鬥（人在牠 {(target == null ? 0f : player.DistanceToHitbox(target)):f1}y 外、{(target?.AggroPlayer == true ? "已對你仇恨" : "還沒在你的仇恨列表")}）。",
                AggroPullStep.Cancel => "取消（目標離開、玩家手動操作、血量低於門檻或傳送裝置已開）。",
                _ => "引不過來或旁邊來了別隻 ⇒ 本層不再引這隻，照舊放寬邊距／讓路。"
            });
            _aggroPullId = 0;
            _aggroProgressSample = null;
            return false;
        }

        if (step == AggroPullStep.Hold)
            AddAggroHoldGoal(player, hints);
        else
        {
            _aggroHoldAnchor = null;
            var approach = Math.Min(PullApproachRange(player), AggroPullCloseRange) + target!.HitboxRadius;
            if (_aggroPullWalkGoal == null || _aggroPullWalkRange != approach || (target.Position - _aggroPullWalkAt).LengthSq() > 0.25f)
            {
                (_aggroPullWalkAt, _aggroPullWalkRange) = (target.Position, approach);
                _aggroPullWalkGoal = AggroPullWalkGoal(target.Position, approach);
            }
            hints.GoalZones.Add(_aggroPullWalkGoal);
        }
        hints.ForcedTarget = target;
        hints.SetPriority(target!, 0);
        PushOpenerShot(player, hints, target!);
        return true;
    }

    private void AddAggroHoldGoal(Actor player, AIHints hints)
    {
        if (_aggroHoldGoal == null || _aggroHoldAnchor == null)
        {
            _aggroHoldAnchor = player.Position;
            _aggroHoldGoal = AggroRetreatGoal(player.Position);
        }
        hints.GoalZones.Add(_aggroHoldGoal);
    }

    public static Func<WPos, float> AggroPullWalkGoal(WPos target, float approach)
        => p => AggroRetreatWeight * Math.Max(0f, 1f - Math.Max(0f, (p - target).Length() - approach) / 60f);

    /// <summary>這個職業現在用得出來的開怪技裡最遠的射程；沒有＝0。</summary>
    private float OpenerRange(Actor player)
    {
        var best = 0f;
        foreach (var aid in OpenerShots(player.Class))
            if (ActionDefinitions.Instance[aid] is { } def && def.IsUnlocked(World, player))
                best = Math.Max(best, def.Range);
        return best;
    }

    /// <summary>高風險怪不引：沿用「深層推進」的威脅門檻與內建名單，但不看那邊的開關——這裡是插件自己決定要開打。</summary>
    private bool RiskyToPull(Actor a, Actor player)
    {
        foreach (ref readonly var s in a.Statuses.AsSpan())
            if (IsDangerousOutOfCombatStatus(s.ID))
                return true;
        return ThreatAvoidRules.ShouldSkip(GetThreat(a.NameID), (int)Config.DeepProgressionAvoidThreatLevel, false)
            || MobTraitsData.AvoidPull(a.NameID, Palace.Floor) || SkipForThreat(a, player);
    }
}
