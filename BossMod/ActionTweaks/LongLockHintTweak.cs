namespace BossMod;

// 放出後很久不能動的技能（極限技等）：放出時若站著不動會被 BMR 已知的危險區打到，聊天欄提示一次。
// 只提示：不擋、不延後、不改任何佇列，也不分是誰按的（使用者、別的插件、BMR 自己的循環）。
// 判斷只用技能請求事件與這一幀的 AIHints，兩者在框架執行緒寫、Draw 回呼讀，同一條執行緒、不存原生指標。
public sealed class LongLockHintTweak : IDisposable
{
    /// <summary>動作鎖（不含詠唱）至少這麼長才看：BMR 動作表裡的極限技都在 3.1 秒以上，一般技能與道具不超過 2.1 秒。</summary>
    public const float MinLockSeconds = 3f;

    // 請求後超過這麼久還沒評估（例如 Draw 那一步連續擲例外）就作廢：站位與危險區都已不是放出那一刻的
    private const double PendingMaxAgeSeconds = 1d;

    public readonly record struct Hazard(float CastSeconds, float LockSeconds, double ActivatesIn, float Exit, int Count);

    private readonly WorldState _ws;
    private readonly AIHints _hints;
    private readonly ActionTweaksConfig _config = Service.Config.Get<ActionTweaksConfig>();
    private readonly EventSubscriptions _subscriptions;
    private ActionID _pendingAction;
    private float _pendingCast;
    private DateTime _pendingAt;

    public LongLockHintTweak(WorldState ws, AIHints hints)
    {
        _ws = ws;
        _hints = hints;
        _subscriptions = new(ws.Client.ActionRequested.Subscribe(OnActionRequested));
    }

    public void Dispose() => _subscriptions.Dispose();

    private void OnActionRequested(ClientState.OpActionRequest op)
    {
        if (!_config.LongLockHazardHint)
            return;
        _pendingAction = op.Request.Action;
        _pendingCast = op.Request.InitialCastTimeTotal;
        _pendingAt = _ws.CurrentTime;
    }

    /// <summary>每幀在這一幀的 AIHints 建好之後呼叫（Draw 回呼）；沒有待評估的請求時只比一次值。</summary>
    public void Update()
    {
        if (!_pendingAction)
            return;
        var action = _pendingAction;
        var cast = _pendingCast;
        var at = _pendingAt;
        _pendingAction = default; // 先清：下面擲例外時不會每幀重來
        if ((_ws.CurrentTime - at).TotalSeconds > PendingMaxAgeSeconds || !_config.LongLockHazardHint)
            return;
        var lockTime = LockAfter(action, cast, out var castTime);
        if (lockTime < MinLockSeconds)
            return;
        if (Evaluate(_ws, _hints, castTime, lockTime, at) is not { } h)
        {
            Service.Logger.Information($"[長動作鎖] 「{action.Name()}」（{action}）詠唱 {castTime:f1} 秒＋動作鎖 {lockTime:f1} 秒：BMR 沒看到這段時間內站著會被打到的已知危險區 ⇒ 不提示");
            return;
        }
        var castPart = castTime > 0 ? $"詠唱 {castTime:f1} 秒＋" : "";
        var cancel = castTime > 0 ? "；要躲就在詠唱中移動取消" : "";
        Service.ChatGui.Print($"[BMR] 「{action.Name()}」{castPart}放出後約 {lockTime:f0} 秒不能動，腳下的危險區 {h.ActivatesIn:f1} 秒後生效，這段時間內躲不開{cancel}");
        Service.Logger.Information($"[長動作鎖] 「{action.Name()}」（{action}）詠唱 {castTime:f2} 秒＋動作鎖 {lockTime:f2} 秒：腳下有 {h.Count} 個已知危險區在不能動的期間（含走出去所需時間）生效，最早 {h.ActivatesIn:f2} 秒後、要走 {h.Exit:f1} 碼 ⇒ 聊天欄提示一次（只提示，技能照常放出）");
    }

    /// <summary>
    /// 放出後的動作鎖秒數（不含詠唱）；查不到動作定義回 0。<paramref name="castTime"/>＝請求當下遊戲記的詠唱總長，
    /// 還沒開始記（0）而動作表說是詠唱技時用表上的基本詠唱時間。
    /// </summary>
    public static float LockAfter(ActionID action, float requestedCast, out float castTime)
    {
        castTime = 0f;
        var def = ActionDefinitions.Instance[action];
        if (def == null)
            return ManualActionQueueTweak.LockAfterUse(action);
        castTime = requestedCast > 0f ? requestedCast : def.CastTime;
        return Math.Max(castTime > 0f ? def.CastAnimLock : def.InstantAnimLock, ManualActionQueueTweak.LockAfterUse(action));
    }

    /// <summary>
    /// 站在原地 <paramref name="castTime"/>＋<paramref name="lockTime"/> 秒（從 <paramref name="requestedAt"/> 起算）會不會被已知危險區打到：
    /// 玩家現在的位置在區內、生效時間在未來，且照尋路的算法（生效前 <see cref="Pathfinding.NavigationDecision.ActivationTimeCushion"/> 秒、直線走出去）
    /// 最晚動身時刻早於能動的那一刻。生效時間未知（default）或已生效的區不算；沒有玩家或沒有這類區回 null。純函式，離線探針直接呼叫。
    /// </summary>
    public static Hazard? Evaluate(WorldState ws, AIHints hints, float castTime, float lockTime, DateTime requestedAt)
    {
        var player = ws.Party.Player();
        if (player == null)
            return null;
        var now = ws.CurrentTime;
        var freeAt = requestedAt.AddSeconds(castTime + lockTime);
        var speed = ws.Client.MoveSpeed;
        if (speed is not (> 0.1f and < 200f))
            speed = Pathfinding.NavigationDecision.NominalPlayerSpeed;
        var pos = player.Position;
        var count = 0;
        var first = DateTime.MaxValue;
        var firstExit = 0f;
        foreach (var z in hints.ForbiddenZones)
            Check(z.shapeDistance, z.activation);
        foreach (var z in hints.FutureForbiddenZones)
            Check(z.shapeDistance, z.activation);
        return count > 0 ? new(castTime, lockTime, (first - now).TotalSeconds, firstExit, count) : null;

        void Check(Func<WPos, float> shapeDistance, DateTime activation)
        {
            if (activation <= now)
                return;
            var d = shapeDistance(pos);
            if (!(d < 0f))
                return;
            var exit = float.IsFinite(d) ? -d : 0f;
            var moveBy = activation.AddSeconds(-Pathfinding.NavigationDecision.ActivationTimeCushion - exit / speed);
            if (moveBy >= freeAt)
                return;
            ++count;
            if (activation < first)
            {
                first = activation;
                firstExit = exit;
            }
        }
    }
}
