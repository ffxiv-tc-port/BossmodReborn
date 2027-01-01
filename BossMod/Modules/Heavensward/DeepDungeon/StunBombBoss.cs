namespace BossMod.Heavensward.DeepDungeon.PalaceOfTheDead;

/// <summary>90 層炸彈教母與 190 層炸彈教父共用：首領讀特大爆炸（25 秒、約 99%）時，要讓暈眩炸彈在首領身上爆才打斷得了。</summary>
/// <param name="Spawns">炸彈依序出現的位置（絕對座標）。實際出現處對不上就整場停用預告。</param>
/// <param name="LoopSpawns">清單走完是否從頭循環；否＝走完就不再預告。</param>
/// <param name="KillFirstOID">活著時優先打的另一種炸彈；0＝不看。</param>
/// <param name="CleaveLethal">烈火怒駡會秒殺非坦職：拉怪只在它剛打完的空檔做，其餘時間讓遠程離遠。</param>
public sealed record class StunBombParams(string Tag, string BombName, uint BombOID, uint BlastAID, uint BurstAID, uint CleaveAID, uint SapAID,
    WPos[] Spawns, bool LoopSpawns, uint KillFirstOID = 0, bool CleaveLethal = false);

/// <summary>純幾何，探針直接測。</summary>
public static class StunBombGeometry
{
    public const float BlastRadius = 7.2f; // 6＋炸彈半徑 1.2
    public const float CleaveSafeDistance = 13f; // 烈火怒駡 8＋首領半徑 3.75，留 1.25
    public const float PushLateral = 5f;

    public static bool Touches(WPos bomb, WPos boss, float bossRadius) => boss.InCircle(bomb, BlastRadius + bossRadius);

    /// <summary>從 <paramref name="from"/> 打炸彈、炸彈往遠離出手者的方向退，會不會靠近首領。</summary>
    /// <param name="strictness">1＝允許出手的門檻；小於 1＝站位目標用的較窄範圍。</param>
    public static bool PushesToward(WPos from, WPos bomb, WPos boss, float strictness = 1f)
    {
        var push = bomb - from;
        var toBoss = boss - bomb;
        var len = push.Length();
        if (len < 0.5f)
            return false;
        var dir = push / len;
        return dir.Dot(toBoss) > 0f && Math.Abs(dir.Dot(toBoss.OrthoL())) <= strictness * Math.Max(PushLateral, 0.4f * toBoss.Length());
    }

    /// <summary>推炸彈的站位：炸彈在自己與首領之間、打得到炸彈。</summary>
    public static Func<WPos, float> PushGoal(WPos bomb, WPos boss, float range) => p => p.InCircle(bomb, range) && PushesToward(p, bomb, boss, 0.6f) ? 10f : 0f;

    /// <summary>拉首領：首領追到離自己 <paramref name="follow"/> 就停，讓牠停在 <paramref name="dest"/>。到點後站著不動分數最高，不會又把牠拉走。</summary>
    public static Func<WPos, float> PullGoal(WPos boss, WPos dest, float follow)
    {
        var start = Math.Max((boss - dest).Length(), 1f);
        return p =>
        {
            var toBoss = boss - p;
            var len = toBoss.Length();
            var end = len > follow ? p + toBoss * (follow / len) : boss;
            var miss = (end - dest).Length();
            return miss <= 1.5f ? 10f : 9f * Math.Max(0f, 1f - miss / (start + 1.5f));
        };
    }

    /// <summary>離開烈火怒駡：只看走得到的範圍，避免繞過首領跑到對面；夠遠之後不再加分。</summary>
    public static Func<WPos, float> CleaveGoal(WPos boss, WPos player, float reach) => p
        => p.InCircle(player, reach) ? 5f * Math.Min((p - boss).Length(), CleaveSafeDistance) / CleaveSafeDistance : 0f;
}

/// <summary>暈眩炸彈的禁打、推／拉引導、畫面與紀錄。</summary>
/// <remarks>
/// 「炸彈往遠離出手者的方向退」來自攻略文字，沒有錄影證實：場上量到相反或推不動時，這一場就不再引導，也不再禁打離首領遠、沒在讀條的炸彈（＝沒有這套引導時的行為）。
/// 禁打管不到浮游砲塔；外部循環的範圍技靠 <see cref="AIHints.Enemy.AvoidAOE"/>。
/// </remarks>
public abstract class StunBomb(BossModule module, StunBombParams p) : Components.SimpleAOEs(module, p.BlastAID, StunBombGeometry.BlastRadius)
{
    private enum Mode { None, Protect, Pull, Push, Free, Preposition }

    private const float SpawnMismatch = 6f;
    private const float KiteReach = 6f; // 約一秒的路

    private readonly StunBombParams _p = p;
    private readonly List<Actor> _bombs = module.Enemies(p.BombOID);
    private readonly List<Actor> _killFirst = p.KillFirstOID != 0 ? module.Enemies(p.KillFirstOID) : [];

    // 循環：怒駡→優先炸彈→爆破×3→怒駡→爆破→特大爆炸。只用次數分前後半，少數一次也分得出來。
    private int _spawned, _saps;
    private bool _cleaveDue = true, _secondHalf, _burstEnded, _spawnsTrusted = true;
    private bool _pushUntrusted;
    private int _stuckHits; // 照引導打卻沒動的連續下數；出手間隔比結算久，要跨次累計
    private bool _protecting, _retargetLogged;
    private Hits? _hits;

    private sealed class Hits(Actor bomb, WPos start, float startDist)
    {
        public readonly Actor Bomb = bomb;
        public readonly WPos Start = start;
        public readonly float StartDist = startDist;
        public int Count;
        public bool Aligned = true;
        public WDir Away;
        public string Effect = "";
        public DateTime SettleAt;
    }

    private Actor Boss => Module.PrimaryActor;
    private bool Bursting => Boss.CastInfo?.Action.ID == _p.BurstAID;
    private bool CastingBlast(Actor bomb) => bomb.CastInfo?.Action.ID == _p.BlastAID;
    private bool Touches(Actor bomb) => StunBombGeometry.Touches(bomb.Position, Boss.Position, Boss.HitboxRadius);
    private float BossDist(Actor bomb) => (bomb.Position - Boss.Position).Length();
    private bool CleaveExpected => _cleaveDue || _saps >= 3;

    public WPos? NextSpawn => !_spawnsTrusted || !_p.LoopSpawns && _spawned >= _p.Spawns.Length ? null : _p.Spawns[_spawned % _p.Spawns.Length];

    // 離首領最近的活炸彈
    private Actor? FocusBomb()
    {
        Actor? best = null;
        for (var i = 0; i < _bombs.Count; ++i)
        {
            var b = _bombs[i];
            if (!b.IsDead && (best == null || BossDist(b) < BossDist(best)))
                best = b;
        }
        return best;
    }

    private Actor? LiveKillFirst()
    {
        for (var i = 0; i < _killFirst.Count; ++i)
            if (_killFirst[i] is { IsDead: false, IsTargetable: true } a)
                return a;
        return null;
    }

    private Mode Decide(Actor actor, Actor? bomb)
    {
        var tanking = Boss.TargetID == actor.InstanceID;
        if (bomb != null)
        {
            if (Bursting)
                // 碰不到首領時炸彈在讀條也照推：空爆必定打斷失敗，被打只是重讀
                return Touches(bomb) ? Mode.Protect : _pushUntrusted ? Mode.Free : Mode.Push;
            // 特大爆炸已經結束才留下的炸彈沒有用處，不為它拉首領
            return tanking && !_burstEnded ? Mode.Pull : Mode.Protect;
        }
        return !Bursting && tanking && NextSpawn != null && (_secondHalf || !_p.CleaveLethal && _spawned > 0) ? Mode.Preposition : Mode.None;
    }

    private bool MayHit(Actor actor, Actor bomb, Mode mode)
        => mode == Mode.Push && LiveKillFirst() == null && StunBombGeometry.PushesToward(actor.Position, bomb.Position, Boss.Position);

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        base.AddAIHints(slot, actor, assignment, hints);

        var focus = FocusBomb();
        var mode = Decide(actor, focus);
        var hit = focus != null && MayHit(actor, focus, mode) ? focus : null;
        Guard(actor, hints, mode == Mode.Free ? focus : hit);

        if (hit != null)
        {
            hints.SetPriority(hit, 6);
            if (hit.IsTargetable)
                hints.ForcedTarget = hit;
        }

        switch (mode)
        {
            case Mode.Push:
                hints.GoalZones.Add(StunBombGeometry.PushGoal(focus!.Position, Boss.Position, actor.Role is Role.Tank or Role.Melee ? 4f : 20f));
                hints.GoalsUrgent = true;
                return;
            case Mode.Pull:
            case Mode.Preposition:
                var follow = (hints.FindEnemy(Boss)?.TankDistance ?? 2f) + Boss.HitboxRadius + 0.5f;
                hints.GoalZones.Add(StunBombGeometry.PullGoal(Boss.Position, focus?.Position ?? NextSpawn!.Value, follow));
                hints.GoalsUrgent |= mode == Mode.Pull || _secondHalf;
                return;
        }

        // 有詠唱的職業一路走動會唸不完：只給目標區，不催
        if (_p.CleaveLethal && Boss.TargetID == actor.InstanceID && (Bursting || Boss.CastInfo == null && CleaveExpected)
            && actor.Class.GetClassCategory() is ClassCategory.PhysRanged or ClassCategory.Caster or ClassCategory.Healer)
        {
            hints.GoalZones.Add(StunBombGeometry.CleaveGoal(Boss.Position, actor.Position, KiteReach));
            hints.WantKiting = true;
            hints.GoalsUrgent |= actor.Class.GetClassCategory() == ClassCategory.PhysRanged;
        }
    }

    // 沒有明確允許的活炸彈一律禁打；目標停在上面就鎖回首領（有優先炸彈時鎖到那顆）。
    private void Guard(Actor actor, AIHints hints, Actor? allowed)
    {
        Actor? shown = null;
        var retarget = false;
        for (var i = 0; i < _bombs.Count; ++i)
        {
            var b = _bombs[i];
            if (b.IsDead || b == allowed)
                continue;
            if (hints.FindEnemy(b) is { } e && e.Actor == b)
            {
                e.Priority = AIHints.Enemy.PriorityForbidden;
                e.AvoidAOE = true;
            }
            if (shown == null && (CastingBlast(b) || Touches(b)))
                shown = b;
            retarget |= actor.TargetID == b.InstanceID;
        }
        if (retarget)
        {
            var to = LiveKillFirst() ?? Boss;
            if (to.IsTargetable && !to.IsDead)
                hints.ForcedTarget = to;
        }

        if (shown == null)
        {
            _protecting = false;
        }
        else if (!_protecting)
        {
            _protecting = true;
            Log($"{_p.BombName}{(CastingBlast(shown) ? "正在讀條" : "的爆炸範圍碰得到 Boss")}（離 Boss {BossDist(shown):f1}y），先不打它，讓它在 Boss 身上爆。");
        }
        if (!retarget)
        {
            _retargetLogged = false;
        }
        else if (!_retargetLogged)
        {
            _retargetLogged = true;
            Log($"目前的目標是{_p.BombName}，改鎖回{(LiveKillFirst() == null ? " Boss" : "要先打的炸彈")}。");
        }
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        base.AddHints(slot, actor, hints);
        if (LiveKillFirst() != null)
            hints.Add(Loc.T("Kill the Remedy Bomb first!"));
        var bomb = FocusBomb();
        switch (Decide(actor, bomb))
        {
            case Mode.Protect:
                hints.Add(Text(Touches(bomb!) ? "Don't hit the {0} - let it explode next to the boss!" : "Don't hit the {0}!"), actor.TargetID == bomb!.InstanceID);
                break;
            case Mode.Pull:
                hints.Add(Text("Don't hit the {0} - pull the boss next to it!"), !Touches(bomb!));
                break;
            case Mode.Push:
                if (MayHit(actor, bomb!, Mode.Push))
                    hints.Add(Text("Hit the {0} now to push it into the boss!"));
                else if (!StunBombGeometry.PushesToward(actor.Position, bomb!.Position, Boss.Position))
                    hints.Add(Text("Stand on the far side of the {0}, then push it into the boss!"));
                break;
            case Mode.Preposition:
                hints.Add(Text("Pull the boss to the marked spot - the next {0} spawns there!"), false);
                break;
        }
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        base.DrawArenaForeground(pcSlot, pc);
        var focus = FocusBomb();
        for (var i = 0; i < _bombs.Count; ++i)
        {
            var b = _bombs[i];
            if (b.IsDead)
                continue;
            var color = Touches(b) ? Colors.Safe : Colors.Danger;
            Arena.Actor(b, Colors.Object, true);
            Arena.AddCircle(b.Position, StunBombGeometry.BlastRadius, color);
            Arena.AddLine(b.Position, Boss.Position, color);
            Arena.AddCircle(Boss.Position, Boss.HitboxRadius, color);
        }
        switch (Decide(pc, focus))
        {
            case Mode.Push:
                var away = (focus!.Position - Boss.Position).Normalized();
                Arena.AddCircle(Arena.ClampToBounds(focus.Position + 9f * away), 1f, Colors.Safe, 2f);
                break;
            case Mode.Preposition:
                Arena.AddCircle(NextSpawn!.Value, 1.5f, Colors.Safe, 2f);
                break;
            case Mode.None when NextSpawn is { } next:
                Arena.AddCircle(next, 1.5f, Colors.Object);
                break;
        }
    }

    public override void Update()
    {
        if (_hits is not { } h || WorldState.CurrentTime < h.SettleAt)
            return;
        _hits = null;
        var moved = h.Bomb.Position - h.Start;
        var along = h.Away.Dot(moved);
        var dist = BossDist(h.Bomb);
        Log($"{_p.BombName}被打 {h.Count} 下：移動 {moved.Length():f1}y（遠離出手者方向 {along:f1}y）、離 Boss {h.StartDist:f1}→{dist:f1}y、方向{(h.Aligned ? "朝 Boss" : "不朝 Boss")}{h.Effect}");
        // 只拿「照引導打」的那幾下檢驗假設：該靠近卻變遠，或打了兩下還不動（樓層可能禁止擊退）
        if (!h.Aligned)
            return;
        _stuckHits = moved.Length() < 0.5f ? _stuckHits + h.Count : 0;
        if (!_pushUntrusted && (dist > h.StartDist + 1f || _stuckHits >= 2))
        {
            _pushUntrusted = true;
            Log($"推{_p.BombName}的方向和預期不同，這一場不再引導推它。");
        }
    }

    /// <summary>玩家、寵物或砲塔的技能打到炸彈；模組轉來（<see cref="BossComponent.OnEventCast"/> 不收玩家與寵物）。</summary>
    public void OnFriendlyHit(Actor source, ActorCastEvent ev)
    {
        for (var i = 0; i < ev.Targets.Count; ++i)
        {
            var t = ev.Targets[i];
            for (var j = 0; j < _bombs.Count; ++j)
            {
                var b = _bombs[j];
                if (b.InstanceID != t.ID)
                    continue;
                if (_hits == null || _hits.Bomb != b)
                    _hits = new(b, b.Position, BossDist(b));
                ++_hits.Count;
                _hits.Aligned &= StunBombGeometry.PushesToward(source.Position, b.Position, Boss.Position);
                _hits.Away = b.Position == source.Position ? default : (b.Position - source.Position).Normalized();
                _hits.SettleAt = WorldState.FutureTime(1.2d);
                foreach (var eff in t.Effects)
                    if (eff.Type == ActionEffectType.Knockback)
                        _hits.Effect = $"、擊退表 {eff.Value}＋{eff.Param0}";
            }
        }
    }

    public override void OnActorCreated(Actor actor)
    {
        if (actor.OID != _p.BombOID)
            return;
        var predicted = NextSpawn;
        ++_spawned;
        _burstEnded = false;
        var miss = predicted is { } e ? (actor.Position - e).Length() : 0f;
        Log($"{_p.BombName}第 {_spawned} 顆出現在 ({actor.Position.X:f1}, {actor.Position.Z:f1})，離 Boss {BossDist(actor):f1}y；{(predicted == null ? "沒有預告" : $"與預告差 {miss:f1}y")}");
        if (miss > SpawnMismatch)
        {
            _spawnsTrusted = false;
            Log("出現位置和預告不符，這一場不再預告下一顆。");
        }
    }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        base.OnCastStarted(caster, spell);
        if (spell.Action.ID == _p.BlastAID)
        {
            Log($"{_p.BombName}開始讀條，離 Boss {BossDist(caster):f1}y（{(Touches(caster) ? "碰得到" : "碰不到")}）。");
        }
        else if (spell.Action.ID == _p.BurstAID)
        {
            _secondHalf = false;
            Log($"特大爆炸開始讀條（{spell.NPCTotalTime:f1} 秒），Boss 在 ({Boss.Position.X:f1}, {Boss.Position.Z:f1})。");
        }
    }

    public override void OnCastFinished(Actor caster, ActorCastInfo spell)
    {
        base.OnCastFinished(caster, spell);
        if (spell.Action.ID != _p.BlastAID && spell.Action.ID != _p.BurstAID)
            return;
        var interrupted = !spell.EventHappened && spell.NPCRemainingTime > 1f;
        var result = interrupted ? $"被打斷（剩 {spell.NPCRemainingTime:f1} 秒）" : "讀完";
        if (spell.Action.ID == _p.BlastAID)
        {
            Log($"{_p.BombName}讀條{result}，離 Boss {BossDist(caster):f1}y（{(Touches(caster) ? "碰得到" : "碰不到")}）。");
            return;
        }
        _burstEnded = _cleaveDue = true;
        _saps = 0;
        Log($"特大爆炸{result}。");
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        base.OnEventCast(caster, spell);
        if (spell.Action.ID == _p.SapAID)
        {
            ++_saps;
        }
        else if (spell.Action.ID == _p.CleaveAID)
        {
            _secondHalf = _saps >= 2;
            _cleaveDue = false;
            _saps = 0;
        }
    }

    private string Text(string english) => string.Format(Loc.T(english), _p.BombName);

    private void Log(string text) => Service.Logger.Information($"[{_p.Tag}] {text}");
}

/// <summary>把玩家、寵物打到炸彈的事件轉給 <see cref="StunBomb"/>。</summary>
public abstract class StunBombModule : BossModule
{
    private readonly EventSubscription _hits;

    protected StunBombModule(WorldState ws, Actor primary, WPos center, ArenaBounds bounds) : base(ws, primary, center, bounds)
    {
        _hits = ws.Actors.CastEvent.Subscribe(OnAnyCast);
    }

    protected override void Dispose(bool disposing)
    {
        _hits.Dispose();
        base.Dispose(disposing);
    }

    private void OnAnyCast(Actor source, ActorCastEvent ev)
    {
        if (source.Type is ActorType.Player or ActorType.Pet)
            FindComponent<StunBomb>()?.OnFriendlyHit(source, ev);
    }
}
