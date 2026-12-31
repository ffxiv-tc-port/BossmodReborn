using static FFXIVClientStructs.FFXIV.Client.Game.InstanceContent.InstanceContentDeepDungeon;

namespace BossMod.Global.DeepDungeon;

// 已經在未仇恨怪的偵測範圍裡時，先退到最近的範圍外再重新規劃。
// 契約：退避只多加一個壓過其他目標的目標區（退出點），形狀照「只禁止更深」畫，玩家格仍是安全格，所以陷阱、牆照常被繞開。
// 刻意不用「把玩家格蓋進禁區」逼尋路逃離：那個模式不管別的禁區，會踩過出口旁的陷阱。跨幀只存座標、時間與字串。
public abstract partial class AutoClear
{
    #region 純函式（離線探針直接呼叫）

    /// <summary>退到離真形狀這麼多碼才算完成；要大於 <see cref="AggroMarginStandoff"/>，完成後照常畫的形狀才不會又蓋住玩家格。</summary>
    public const float AggroRetreatMargin = 1.5f;

    /// <summary>退出點多取這麼多碼：尋路停在離目標最近的格子就算到，貼著完成線取會差一點點、白等到逾時。</summary>
    private const float AggroRetreatExitSlack = 0.5f;

    /// <summary>退避最遠看這麼多碼；更深的位置退出去要走太久，照舊只禁止更深。</summary>
    public const float AggroRetreatMaxDistance = 7f;

    private const double AggroRetreatMaxSeconds = 2d;
    private const double AggroRetreatCooldownSeconds = 3d;
    private const double AggroRetreatGiveUpSeconds = 10d;
    private const double AggroRetreatRelaxSeconds = 0.6d;
    private const float AggroRetreatRelaxDistance = 3f;
    private const double AggroRetreatSettleSeconds = 3d;
    private const float AggroRetreatSettleDistance = 8f;

    public enum AggroRetreatStep { None, Start, Hold, Done, GiveUp }

    /// <summary>退避的時間狀態；<see cref="Since"/> 是 default＝沒在退。</summary>
    public struct AggroRetreatState
    {
        public DateTime Since;
        public DateTime BlockedUntil;
        public DateTime EndedAt; // 上次退完的時間與位置；default＝沒有要追蹤的
        public WPos EndedPos;
        public bool Relaxed;

        public void MarkEnded(DateTime now, WPos pos) => (EndedAt, EndedPos, Relaxed) = (now, pos, false);
        public readonly bool Active => Since != default;
    }

    /// <summary>每幀走一步。Start／Hold＝這一幀要退；其餘＝照舊行為。</summary>
    /// <param name="needExit">還沒離開到 <see cref="AggroRetreatMargin"/> 外。</param>
    /// <param name="exitClear">有乾淨的退路。</param>
    /// <remarks>
    /// 契約（不抖動）：一次最多退 <see cref="AggroRetreatMaxSeconds"/> 秒；結束後要等冷卻才會再退，沒退成的冷卻更長。
    /// 冷卻期間再進範圍一律照舊只禁止更深。
    /// </remarks>
    public static AggroRetreatStep StepAggroRetreat(ref AggroRetreatState s, DateTime now, bool allowed, bool inside, bool needExit, bool exitClear)
    {
        if (!s.Active)
        {
            if (!allowed || !inside || !exitClear || now < s.BlockedUntil)
                return AggroRetreatStep.None;
            s.Since = now;
            return AggroRetreatStep.Start;
        }
        if (allowed && needExit && exitClear && (now - s.Since).TotalSeconds < AggroRetreatMaxSeconds)
            return AggroRetreatStep.Hold;
        var done = !needExit;
        s.Since = default;
        s.BlockedUntil = now.AddSeconds(done || !allowed ? AggroRetreatCooldownSeconds : AggroRetreatGiveUpSeconds);
        return done ? AggroRetreatStep.Done : AggroRetreatStep.GiveUp;
    }

    /// <summary>退完之後還在原地附近：先放寬邊距（只回一次），再久一點＝通路整個被蓋住，要讓路（也只回一次）。</summary>
    /// <remarks>一般的卡住判定抓不到這種：人會在範圍外沿著邊緣左右走、或跟著巡邏怪進退，位移一直超過它的門檻。</remarks>
    public static AggroStuckAction AggroRetreatNoProgress(ref AggroRetreatState s, DateTime now, WPos pos)
    {
        if (s.EndedAt == default)
            return AggroStuckAction.None;
        var elapsed = (now - s.EndedAt).TotalSeconds;
        var moved = (pos - s.EndedPos).Length();
        if (elapsed >= AggroRetreatSettleSeconds)
        {
            s.EndedAt = default;
            // 中途打架或去開箱而沒逐幀評估的，回來時已經不是「剛退完」
            return elapsed < AggroRetreatSettleSeconds + 1d && moved < AggroRetreatSettleDistance ? AggroStuckAction.Yield : AggroStuckAction.None;
        }
        if (s.Relaxed || elapsed < AggroRetreatRelaxSeconds)
            return AggroStuckAction.None;
        s.Relaxed = true;
        return moved < AggroRetreatRelaxDistance ? AggroStuckAction.RelaxMargin : AggroStuckAction.None;
    }

    /// <summary>找直線走 <see cref="AggroRetreatMaxDistance"/> 碼內就能離開所有已在裡面的範圍的最近一點；途中不碰別的怪的範圍、任何禁區（陷阱、牆）與障礙。</summary>
    /// <param name="keep">上一幀的退出點；直線仍然乾淨、仍在範圍外就沿用，免得方向逐幀換。</param>
    /// <remarks>契約：只讀 <paramref name="hints"/> 目前已加入的禁區，要在加迴避形狀之前呼叫；玩家格本身已在禁區裡就回 false（那時尋路本來就在逃離）。不配置。</remarks>
    public static bool TryFindAggroExit(AIHints hints, WPos from, ReadOnlySpan<int> mobs, float radius, bool inPotd, WPos? keep, out WPos exit)
    {
        const int directions = 16;
        exit = from;
        if (!AggroCellFree(hints, from))
            return false;
        Span<bool> insideNow = stackalloc bool[mobs.Length];
        for (var i = 0; i < mobs.Length; ++i)
            insideNow[i] = AggroShapeAt(hints.PotentialTargets[mobs[i]].Actor, radius, inPotd, from) <= 0f;
        if (keep is WPos k && (k - from).Length() is var len && len > 0.01f && AggroExitAlong(hints, from, (k - from) / len, len, true, mobs, insideNow, radius, inPotd, out exit))
            return true;
        var best = float.MaxValue;
        for (var i = 0; i < directions; ++i)
        {
            var dir = (i * 360f / directions).Degrees().ToDirection();
            if (AggroExitAlong(hints, from, dir, Math.Min(best, AggroRetreatMaxDistance), false, mobs, insideNow, radius, inPotd, out var p) && (p - from).Length() is var d && d < best - 0.01f)
                (best, exit) = (d, p);
        }
        return best < float.MaxValue;
    }

    /// <summary>沿 <paramref name="dir"/> 每 0.5 碼看一點；<paramref name="toEnd"/>＝要走到底才算（沿用上一幀的退出點），否則第一個合格的點就算。</summary>
    private static bool AggroExitAlong(AIHints hints, WPos from, WDir dir, float maxDistance, bool toEnd, ReadOnlySpan<int> mobs, ReadOnlySpan<bool> insideNow, float radius, bool inPotd, out WPos exit)
    {
        const float step = 0.5f;
        exit = from;
        for (var d = Math.Min(step, maxDistance); ; d = Math.Min(d + step, maxDistance))
        {
            var p = from + d * dir;
            if (!AggroCellFree(hints, p))
                return false;
            var outside = true;
            for (var i = 0; i < mobs.Length; ++i)
            {
                var v = AggroShapeAt(hints.PotentialTargets[mobs[i]].Actor, radius, inPotd, p);
                if (!insideNow[i] && v <= 0f)
                    return false;
                outside &= !insideNow[i] || v > AggroRetreatMargin + AggroRetreatExitSlack;
            }
            if (outside && (!toEnd || d >= maxDistance))
            {
                exit = p;
                return true;
            }
            if (d >= maxDistance)
                return false;
        }
    }

    private static bool AggroCellFree(AIHints hints, WPos p)
    {
        if (!hints.PathfindMapBounds.Contains(p - hints.PathfindMapCenter))
            return false;
        var zones = hints.ForbiddenZones;
        for (var i = 0; i < zones.Count; ++i)
            if (zones[i].shapeDistance(p) <= 0f)
                return false;
        if (hints.PathfindMapObstacles.Bitmap is not { } bitmap)
            return true;
        // 障礙圖的格線以尋路視窗中心對齊視窗矩形的中心（見 AIHints.InitPathfindMap）；圖外的格子不算障礙。
        var rect = hints.PathfindMapObstacles.Rect;
        var off = p - hints.PathfindMapCenter;
        var x = (rect.Left + rect.Right) / 2 + (int)MathF.Floor(off.X / bitmap.PixelSize);
        var y = (rect.Top + rect.Bottom) / 2 + (int)MathF.Floor(off.Z / bitmap.PixelSize);
        return x < 0 || y < 0 || x >= bitmap.Width || y >= bitmap.Height || !bitmap[x, y];
    }

    #endregion

    /// <summary>玩家自己按方向鍵或暫停自動移動之後，這麼久（秒）內不替他往外退。</summary>
    private const double AggroRetreatManualSeconds = 3d;

    /// <summary>每層最多記幾行退避結果；之後只計數，在每層摘要裡報。</summary>
    private const int AggroRetreatLogCap = 8;

    /// <summary>退出點目標區的權重：要壓過同一幀所有趕路、寶箱與互動的目標區相加；每離退出點 1 碼少十分之一。</summary>
    public const float AggroRetreatWeight = 1000f;

    private AggroRetreatState _aggroRetreat;
    private WPos? _aggroRetreatExit;
    private Func<WPos, float>? _aggroRetreatGoal;
    private DateTime _aggroRetreatManualAt;
    private float _aggroRetreatStartDepth, _aggroRetreatDeepest;
    private string _aggroRetreatMob = "";
    private int _aggroSumRetreat, _aggroSumRetreatDone;

    /// <summary>這一幀要不要先往範圍外退（要就加退出點的目標區）；要在加任何迴避形狀之前呼叫。</summary>
    private bool UpdateAggroRetreat(Actor player, AIHints hints, ReadOnlySpan<int> mobs, float radius, bool inPotd, Actor? coffer, Actor? passage, Actor? hoardLight, DateTime now)
    {
        if (!Config.AggroRetreatFirst)
        {
            _aggroRetreat = default;
            return false;
        }
        if (!AiDriving())
            _aggroRetreatManualAt = now;

        bool inside = false, needExit = false, coversGoal = false;
        var depth = float.MaxValue;
        Actor? deepest = null;
        for (var i = 0; i < mobs.Length; ++i)
        {
            var a = hints.PotentialTargets[mobs[i]].Actor;
            var v = AggroShapeAt(a, radius, inPotd, player.Position);
            if (v > AggroRetreatMargin)
                continue;
            needExit = true;
            if (v > 0f)
                continue;
            inside = true;
            // 目標或下一個門口在同一隻的範圍裡＝非走進去不可，退出來只會再走進去（會引開或等空檔的例外）。
            coversGoal |= !Config.AggroPullBlocker && _aggroTravelDoor is WPos door && AggroShapeAt(a, radius, inPotd, door) <= 0f || AggroCovers(a, radius, inPotd, coffer) || AggroCovers(a, radius, inPotd, passage) || AggroCovers(a, radius, inPotd, hoardLight);
            if (v < depth)
                (depth, deepest) = (v, a);
        }
        if (!inside && !_aggroRetreat.Active)
            return false;

        var allowed = !coversGoal && !IsInteracting(player) && !IsPlayerTransformed(player)
            && (_aggroRetreatManualAt == default || (now - _aggroRetreatManualAt).TotalSeconds >= AggroRetreatManualSeconds);
        var since = _aggroRetreat.Since;
        var exit = player.Position;
        // 已經出了真形狀、只差餘裕時沒有「還在裡面」的範圍可判，照原來的退出點走完
        var exitClear = allowed && (_aggroRetreat.Active || now >= _aggroRetreat.BlockedUntil)
            && TryFindAggroExit(hints, player.Position, mobs, radius, inPotd, _aggroRetreat.Active ? _aggroRetreatExit : null, out exit);
        // 尋路算不出退路就不要乾等
        if (exitClear && _aggroRetreat.Active && Autorotation.MiscAI.NormalMovement.NoDestinationSince is DateTime noDest
            && (now - (noDest > since ? noDest : since)).TotalSeconds >= AggroInsideBlockedSeconds)
            exitClear = false;
        if (inside && depth < _aggroRetreatDeepest)
            _aggroRetreatDeepest = depth;
        var step = StepAggroRetreat(ref _aggroRetreat, now, allowed, inside, needExit, exitClear);
        switch (step)
        {
            case AggroRetreatStep.Start:
                (_aggroRetreatStartDepth, _aggroRetreatDeepest, _aggroRetreatMob) = (depth, depth, deepest!.Name);
                AggroSumTouch();
                ++_aggroSumRetreat;
                AddAggroRetreatGoal(hints, exit);
                return true;
            case AggroRetreatStep.Hold:
                AddAggroRetreatGoal(hints, exit);
                return true;
            case AggroRetreatStep.Done:
            case AggroRetreatStep.GiveUp:
                if (step == AggroRetreatStep.Done)
                    ++_aggroSumRetreatDone;
                if (allowed)
                    _aggroRetreat.MarkEnded(now, player.Position);
                if (_aggroSumRetreat <= AggroRetreatLogCap)
                    Service.Logger.Information(
                        $"[DD] 仇恨迴避往外退：樓層 {Palace.Floor}，從「{_aggroRetreatMob}」的範圍內 {-_aggroRetreatStartDepth:f1}y 起退，{(now - since).TotalSeconds:f1} 秒後" +
                        (step == AggroRetreatStep.Done ? "已離開範圍 ⇒ 重新規劃路線" : $"停止（{(!allowed ? "玩家手動操作、互動中或目標在範圍裡" : exitClear ? "逾時" : "沒有乾淨的退路")}）⇒ 照舊只禁止往更深處") +
                        $"；期間最深 {-_aggroRetreatDeepest:f1}y。");
                break;
        }
        return false;
    }

    private void AddAggroRetreatGoal(AIHints hints, WPos exit)
    {
        if (_aggroRetreatGoal == null || _aggroRetreatExit != exit)
        {
            _aggroRetreatExit = exit;
            _aggroRetreatGoal = AggroRetreatGoal(exit);
        }
        hints.GoalZones.Add(_aggroRetreatGoal);
    }

    public static Func<WPos, float> AggroRetreatGoal(WPos exit) => p => Math.Max(0f, AggroRetreatWeight * (1f - (p - exit).Length() * 0.1f));

    private static bool AggroCovers(Actor a, float radius, bool inPotd, Actor? target) => target != null && AggroShapeAt(a, radius, inPotd, target.Position) <= 0f;

    /// <summary>判定繞不過去而讓路時呼叫：讓路就是要直穿，抑制結束後的一段時間內不要又退回來。</summary>
    private void AggroRetreatHoldOff(DateTime now)
    {
        _aggroRetreat.Since = _aggroRetreat.EndedAt = default;
        _aggroRetreat.BlockedUntil = now.AddSeconds(AggroSuppressSeconds + AggroRetreatGiveUpSeconds);
    }
}
