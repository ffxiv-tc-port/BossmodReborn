namespace BossMod;

// Utility for automatically cancelling casts in some conditions (when target dies, when ai wants it, etc).
// Since the game API is sending a packet, this implements some rate limiting.
public sealed class CancelCastTweak(WorldState ws, AIHints hints)
{
    private readonly ActionTweaksConfig _config = Service.Config.Get<ActionTweaksConfig>();
    private readonly WorldState _ws = ws;
    private DateTime _nextCancelAllowed;

    public bool ShouldCancel(DateTime currentTime, bool force)
    {
        if (currentTime < _nextCancelAllowed)
            return false;

        if (!force && !WantCancel())
            return false;

        _nextCancelAllowed = currentTime.AddSeconds(0.2d);
        return true;
    }

    private bool WantCancel()
    {
        if (_config.PyreticThreshold > 0 && hints.ImminentSpecialMode.mode == AIHints.SpecialMode.Pyretic && hints.ImminentSpecialMode.activation < _ws.FutureTime(_config.PyreticThreshold))
            return true;

        var cast = _ws.Party.Player()?.CastInfo;
        if (cast == null || cast.Action.Type == ActionType.KeyItem) // don't auto cancel quest items, that's never a good idea
            return false;

        var target = _ws.Actors.Find(cast.TargetID);
        if (target == null)
            return false;

        // 詠唱中目標變成 Forbidden（打了可能滅團）就取消，與「目標死亡取消」各自獨立；起手時 ActionManagerEx 已擋佇列動作（緊急模式只在本設定開著時擋、逃生鍵按著放行）
        if (_config.PreventForbiddenTargets && hints.FindEnemy(target)?.Priority == AIHints.Enemy.PriorityForbidden)
        {
            // 回 true 就一定送取消（ShouldCancel 的節流在呼叫這裡之前）⇒ 這裡記的次數＝實際取消次數
            ForbiddenTargetLog.Record(ForbiddenTargetLog.CastCancelled, cast.Action, target, _ws.CurrentTime);
            return true;
        }

        if (!_config.CancelCastOnDeadTarget)
            return false;

        var isRaise = Service.LuminaRow<Lumina.Excel.Sheets.Action>(cast.Action.SpellId())?.DeadTargetBehaviour == 1;
        if (!isRaise)
            return target.IsDead;

        // for raise spells, we want to cancel them if target becomes alive or gains 'raise' status
        return !target.IsDead || target.Statuses.Any(s => s.ID is 148 or 1140);
    }
}
