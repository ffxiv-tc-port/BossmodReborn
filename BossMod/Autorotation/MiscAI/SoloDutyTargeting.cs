namespace BossMod.Autorotation.MiscAI;

/// <summary>
/// 沒有專用模組的單人任務副本：手上持續沒有可打的目標時，挑一隻給自動選目標用。AutoPull 與 AutoFarm 共用，狀態掛在 <see cref="RotationModuleManager"/>。
/// </summary>
/// <remarks>
/// 只挑正在打我方、或已進戰鬥且正以友方為目標的敵人；沒進戰鬥的、對誰敵對看不出來的、優先度被別處標過的一律不碰（判不出來就不打）。
/// 有首領模組或任務戰鬥模組的副本完全不作用，由模組決定打誰。只在主執行緒呼叫；跨幀只存 id。
/// </remarks>
public sealed class SoloDutyTargeting
{
    public const float IdleDelay = 3f; // 持續沒有可打的目標這麼久才接手，讓過劇情對話與其他選目標來源
    public const float StallTimeout = 10f; // 挑中的目標血量沒掉、也沒更靠近的時間上限
    public const float SkipDuration = 20f; // 打不到的目標先略過多久再重試
    public const float MaxPickDistance = 45f; // 名牌 50 米外不顯示，遊戲端也選不中
    private const float ApproachStep = 1f;

    private uint _cfc;
    private bool _applies;
    private DateTime _lastUpdate;
    private DateTime _idleSince;
    private Actor? _result; // 只在同一幀內重用
    private ulong _pick;
    private ulong _released; // 因打不到而放開的那隻；遊戲裡可能還選著它，略過期滿後要認得是我們選的
    private uint _pickBestHP;
    private float _pickBestDistance;
    private DateTime _pickProgressAt;
    private readonly Dictionary<ulong, DateTime> _skipUntil = [];

    /// <summary>回傳這一幀該改選的目標；不需要插手時回 <see langword="null"/>。同一幀重複呼叫回同一個結果。</summary>
    public Actor? Update(WorldState ws, BossModuleManager bmm, AIHints hints, Actor player)
    {
        var now = ws.CurrentTime;
        if (now == _lastUpdate)
            return _result;

        if (ws.CurrentCFCID != _cfc)
        {
            _cfc = ws.CurrentCFCID;
            _applies = IsSoloDutyWithoutModule(_cfc);
            Reset(now);
        }
        else if (now < _lastUpdate || (now - _lastUpdate).TotalSeconds > 1d)
        {
            Reset(now);
        }
        _lastUpdate = now;
        _result = _applies && bmm.LoadedModules.Count == 0 && bmm.ActiveModule == null && !player.IsDead ? Select(ws, hints, player, now) : null;
        return _result;
    }

    private void Reset(DateTime now)
    {
        _idleSince = now;
        _pick = _released = 0;
        _skipUntil.Clear();
    }

    private Actor? Select(WorldState ws, AIHints hints, Actor player, DateTime now)
    {
        var current = ws.Actors.Find(player.TargetID);
        if (IsUsable(current, player, now))
        {
            _idleSince = now;
            if (current!.InstanceID != _pick)
            {
                _pick = 0; // 使用者或別的來源改選了，不再管上一隻
                if (current.InstanceID != _released)
                    return null;
            }
        }
        else if ((now - _idleSince).TotalSeconds < IdleDelay)
        {
            return null;
        }

        var pick = _pick != 0 ? FindCandidate(ws, hints, ws.Actors.Find(_pick), player, now) : null;
        if (pick != null && IsStalled(pick.Actor, player, now))
        {
            _released = _pick;
            _skipUntil[_pick] = now.AddSeconds(SkipDuration);
            Service.Logger.Information($"[SoloDuty] 副本 {_cfc}：{Describe(pick.Actor)} 持續 {StallTimeout:f0} 秒打不到（血量沒掉、距離沒縮短），先換別的目標");
            pick = null;
        }
        if (pick == null)
        {
            _pick = 0;
            pick = FindBest(ws, hints, player, now);
            if (pick == null)
                return null;
            _pick = pick.Actor.InstanceID;
            _released = 0;
            _pickBestHP = pick.Actor.HPMP.CurHP;
            _pickBestDistance = player.DistanceToHitbox(pick.Actor);
            _pickProgressAt = now;
            Service.Logger.Information($"[SoloDuty] 副本 {_cfc} 沒有專用模組，手上沒有可打的目標（目前：{(current == null ? "無" : Describe(current))}），改選 {Describe(pick.Actor)}，距離 {_pickBestDistance:f1} 米");
        }

        if (pick.Priority < 0)
        {
            pick.Priority = 0;
            hints.PotentialTargets.Sort((b, a) => a.Priority.CompareTo(b.Priority));
            hints.HighestPotentialTargetPriority = Math.Max(0, hints.PotentialTargets[0].Priority);
        }
        return pick.Actor;
    }

    private bool IsStalled(Actor target, Actor player, DateTime now)
    {
        var distance = player.DistanceToHitbox(target);
        if (target.HPMP.CurHP < _pickBestHP || distance < _pickBestDistance - ApproachStep)
        {
            _pickBestHP = Math.Min(_pickBestHP, target.HPMP.CurHP);
            _pickBestDistance = Math.Min(_pickBestDistance, distance);
            _pickProgressAt = now;
            return false;
        }
        return (now - _pickProgressAt).TotalSeconds >= StallTimeout;
    }

    // 補師選著受傷的友方是在補血，不搶。
    private bool IsUsable(Actor? target, Actor player, DateTime now)
    {
        if (target == null || target.IsDeadOrDestroyed || !target.IsTargetable)
            return false;
        return target.IsAlly
            ? player.Role == Role.Healer && target.HPMP.CurHP < target.HPMP.MaxHP
            : target.Type == ActorType.Enemy && !IsSkipped(target, now);
    }

    private bool IsSkipped(Actor target, DateTime now) => _skipUntil.TryGetValue(target.InstanceID, out var until) && now < until;

    private AIHints.Enemy? FindBest(WorldState ws, AIHints hints, Actor player, DateTime now)
    {
        AIHints.Enemy? best = null;
        (bool NotOnUs, float Distance) bestKey = default;
        foreach (var e in hints.PotentialTargets)
        {
            if (FindCandidate(ws, hints, e.Actor, player, now) == null)
                continue;
            var key = (e.Priority < 0, player.DistanceToHitbox(e.Actor));
            if (key.Item2 <= MaxPickDistance && (best == null || key.CompareTo(bestKey) < 0))
                (best, bestKey) = (e, key);
        }
        return best;
    }

    private AIHints.Enemy? FindCandidate(WorldState ws, AIHints hints, Actor? target, Actor player, DateTime now)
        => hints.FindEnemy(target) is { } e && e.Actor == target && target!.Type == ActorType.Enemy && target.InCombat && !target.IsStrikingDummy && !IsSkipped(target, now)
            && (e.Priority >= 0 || e.Priority == AIHints.Enemy.PriorityUndesirable && target.FateID == 0 && ws.Actors.Find(target.TargetID) is { IsAlly: true, IsDeadOrDestroyed: false })
            ? e : null;

    private static string Describe(Actor a) => $"{a.Name} [{a.InstanceID:X}{(a.IsAlly ? "，友方" : "")}]";

    /// <summary>單人任務副本，而且 BMR 既沒有登記區域模組、也沒有登記這個任務的首領模組（不看使用者有沒有啟用）。</summary>
    public static bool IsSoloDutyWithoutModule(uint cfc)
    {
        if (cfc == 0 || Service.LuminaRow<Lumina.Excel.Sheets.ContentFinderCondition>(cfc) is not { ContentLinkType: 5 } row || ZoneModuleRegistry.HasModule(cfc))
            return false;
        var quest = Service.LuminaRow<Lumina.Excel.Sheets.QuestBattle>(row.Content.RowId)?.Quest.RowId ?? 0;
        foreach (var m in BossModuleRegistry.RegisteredModules.Values)
            if (m.GroupType == BossModuleInfo.GroupType.CFC && m.GroupID == cfc || m.GroupType == BossModuleInfo.GroupType.Quest && quest != 0 && m.GroupID == quest)
                return false;
        return true;
    }
}
