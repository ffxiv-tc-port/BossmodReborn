using FFXIVClientStructs.FFXIV.Client.Game;

namespace BossMod.Global.DeepDungeon;

// 本檔假設與契約：
// - 全部在主執行緒（CalculateAIHints 的呼叫鏈）上跑；跨幀只存數值，不存 Actor 或原生指標。
// - 判斷本身在 DeepDungeonPotionAdvisor.Decide（純函式）；這裡只收集輸入、推動作、寫 log。
// - 背包存量（GetInventoryItemCount）只在「想喝」的那幀才查。
public abstract partial class AutoClear
{
    /// <summary>判斷模組最後一次執行的時間；xan 的 DeepDungeonAI 看到它還新鮮就不再自己推秘藥。</summary>
    internal static DateTime PotionAdvisorActiveAt;

    private enum HPGate : byte { None, Travel, Bronze, Silver }

    // 本幀各血量閘門寫進來，下一幀 UpdatePotions 讀（它排在閘門判斷之前）
    private HPGate _hpGateBuilding;
    private int _hpGatePctBuilding;

    private void MarkHPGate(HPGate gate, int pct)
    {
        if (_hpGateBuilding == HPGate.None || pct > _hpGatePctBuilding)
            (_hpGateBuilding, _hpGatePctBuilding) = (gate, pct);
    }

    /// <summary>
    /// 治療劑候選與它們的回復參數（百分比、上限），NQ／HQ 分開；參數讀 ItemAction 表，第一次用到才讀。
    /// </summary>
    /// <remarks>順序只在回復量相同時當平手規則。讀不到參數的那瓶回復量算 0，仍可當最後的候選。</remarks>
    private static readonly ActionID[] HealPotionCandidates = [
        ActionDefinitions.IDPotionMax,
        new(ActionType.Item, 13637),
        ActionDefinitions.IDPotionHyper,
        new(ActionType.Item, 38956),
        ActionDefinitions.IDPotionSuper,
        new(ActionType.Item, 23167),
    ];
    private static (float Pct, float Cap)[]? _healPotionParams;

    private static (float Pct, float Cap)[] HealPotionParams()
    {
        if (_healPotionParams != null)
            return _healPotionParams;
        var res = new (float, float)[HealPotionCandidates.Length];
        for (var i = 0; i < res.Length; ++i)
        {
            var aid = HealPotionCandidates[i];
            var action = Service.LuminaRow<Lumina.Excel.Sheets.Item>(aid.ID % 1000000u)?.ItemAction.ValueNullable;
            if (action is not { } a)
                continue;
            var hq = aid.ID >= 1000000u;
            res[i] = hq ? (a.DataHQ[0], a.DataHQ[1]) : (a.Data[0], a.Data[1]);
        }
        return _healPotionParams = res;
    }

    private static float HealAmount((float Pct, float Cap) p, uint maxHP) => Math.Min(p.Pct * 0.01f * maxHP, p.Cap);

    private const uint UneiOID = 0x3E1A;
    private const uint RegenStatusID = 648;

    private static ActionID RegenPotionFor(DeepDungeonState.DungeonType d) => d switch
    {
        DeepDungeonState.DungeonType.POTD => ActionDefinitions.IDPotionSustaining,
        DeepDungeonState.DungeonType.HOH => ActionDefinitions.IDPotionEmpyrean,
        DeepDungeonState.DungeonType.EO => ActionDefinitions.IDPotionOrthos,
        _ => default,
    };

    #region 近 10 秒實際受傷

    private const int DtpsBuckets = 20; // 每格 0.5 秒
    private static readonly long DtpsBucketTicks = TimeSpan.FromSeconds(0.5).Ticks;
    private readonly double[] _dtpsBucket = new double[DtpsBuckets];
    private long _dtpsLastBucket = -1;
    private uint _dtpsPrevHP, _dtpsPrevMax;

    /// <summary>交戰中每幀的 HP 下降量（最大 HP 比例）記進環形緩衝；最大 HP 變動那幀不算，脫戰不累積。</summary>
    private void UpdateObservedDamage(Actor player)
    {
        var bucket = World.CurrentTime.Ticks / DtpsBucketTicks;
        // 中間有斷（模組剛開、剛被打開）時上一份 HP 不可信，那一幀不算
        var contiguous = _dtpsLastBucket >= 0 && bucket >= _dtpsLastBucket && bucket - _dtpsLastBucket <= 1;
        if (_dtpsLastBucket < 0 || bucket < _dtpsLastBucket || bucket - _dtpsLastBucket >= DtpsBuckets)
            Array.Clear(_dtpsBucket);
        else
            for (var b = _dtpsLastBucket + 1; b <= bucket; ++b)
                _dtpsBucket[b % DtpsBuckets] = 0;
        _dtpsLastBucket = bucket;

        var hp = player.HPMP.CurHP;
        var max = player.HPMP.MaxHP;
        if (contiguous && player.InCombat && !player.IsDead && max > 0 && max == _dtpsPrevMax && hp < _dtpsPrevHP)
            _dtpsBucket[bucket % DtpsBuckets] += (double)(_dtpsPrevHP - hp) / max;
        (_dtpsPrevHP, _dtpsPrevMax) = (hp, max);
    }

    /// <summary>max(近 5 秒/5, 近 10 秒/10)，單位：最大 HP 比例／秒。</summary>
    private double ObservedDtps()
    {
        double sum5 = 0, sum10 = 0;
        for (var i = 0; i < DtpsBuckets; ++i)
        {
            var v = _dtpsBucket[(_dtpsLastBucket - i + DtpsBuckets * 2) % DtpsBuckets];
            sum10 += v;
            if (i < DtpsBuckets / 2)
                sum5 += v;
        }
        return Math.Max(sum5 / 5.0, sum10 / 10.0);
    }

    #endregion

    #region 每層摘要

    private byte _potFloor;
    private DeepDungeonState.DungeonType _potDungeon;
    private int _potRegenCount, _potHealCount;
    private float _potMinHP = 1f;
    private double _potCombatSeconds;

    private void TrackPotionFloor(Actor player)
    {
        var floor = Palace.Floor;
        if (floor != _potFloor)
        {
            FlushPotionSummary();
            (_potFloor, _potDungeon) = (floor, Palace.DungeonId);
            (_potRegenCount, _potHealCount, _potMinHP, _potCombatSeconds) = (0, 0, 1f, 0);
        }
        if (floor == 0)
            return;
        if (player.HPMP.MaxHP > 0)
            _potMinHP = Math.Min(_potMinHP, (float)player.HPMP.CurHP / player.HPMP.MaxHP);
        if (player.InCombat)
            _potCombatSeconds += World.Frame.Duration;
    }

    /// <summary>上線後驗收的主要依據：換層（或離開）時一行。</summary>
    private void FlushPotionSummary()
    {
        if (_potFloor == 0)
            return;
        var regen = RegenPotionFor(_potDungeon);
        var regenName = regen != default ? regen.Name() : "秘藥";
        Service.Logger.Information($"[DD] 藥水摘要 樓層 {_potFloor}：{regenName} {_potRegenCount}、治療劑 {_potHealCount}、最低 HP {_potMinHP * 100f:f0}%、交戰 {_potCombatSeconds:f0} 秒");
        _potFloor = 0;
    }

    #endregion

    private bool _regenPushing, _healPushing, _oocHealSkipLogged, _healDeferredLogged, _idleSkipLogged;
    private DateTime _potionBlockedLogAfter;

    /// <summary>藥水冷卻開始後這幾秒內不寫「還在冷卻中」：剛喝下去的那瓶還沒補到 HP，判斷模組照舊想喝是預期的。</summary>
    private const float PotionJustUsedSeconds = 5f;

    /// <summary>
    /// 待生效傷害：全部，以及收到效果還沒超過 <see cref="DeepDungeonPotionAdvisor.MaxDeferSeconds"/> 秒的部分（單位 HP）。
    /// </summary>
    private (long Total, long Deferrable) PendingDamage(Actor player)
    {
        long total = 0, deferrable = 0;
        foreach (ref var p in CollectionsMarshal.AsSpan(player.PendingHPDifferences))
        {
            if (p.Value >= 0)
                continue;
            total -= p.Value;
            var age = ActorState.PendingEffectLifetime - (p.Effect.Expiration - World.CurrentTime).TotalSeconds;
            if (DeepDungeonPotionAdvisor.IsDeferrable(age))
                deferrable -= p.Value;
        }
        return (total, deferrable);
    }

    // 藥水的定義沒設最大次數（＝0），ReadyIn 在冷卻中恆回無限大，只能拿來判「好了沒」；剩幾秒要直接讀冷卻群組。
    private Cooldown PotionCooldown(ActionDefinition? def)
        => def is { MainCooldownGroup: >= 0 } ? World.Client.Cooldowns[def.MainCooldownGroup] : default;

    /// <summary>
    /// 每幀的喝藥入口。判斷模組關著時完全走舊的保命藥水（xan 那邊的秘藥路徑也照舊）。
    /// </summary>
    private unsafe void UpdatePotions(Actor player, AIHints hints)
    {
        var gate = _hpGateBuilding;
        var gatePct = _hpGatePctBuilding;
        (_hpGateBuilding, _hpGatePctBuilding) = (HPGate.None, 0);

        if (!Config.PotionAdvisor)
        {
            UpdateEmergencyPotion(player, hints);
            return;
        }
        PotionAdvisorActiveAt = World.CurrentTime;
        UpdateObservedDamage(player);
        TrackPotionFloor(player);

        var maxHP = player.HPMP.MaxHP;
        if (maxHP == 0 || player.IsDead)
        {
            _regenPushing = _healPushing = _healDeferredLogged = false;
            return;
        }

        var engaged = 0;
        var unei = false;
        foreach (var a in World.Actors)
        {
            if (a.OID == UneiOID)
                unei = true;
            else if (a.Type == ActorType.Enemy && !a.IsDead && a.InCombat && a.TargetID == player.InstanceID)
                ++engaged;
        }

        string? blocked = player.FindStatus(TransfigurationSID) != null ? "變身中"
            : player.FindStatus((uint)SID.ItemPenalty) != null ? "身上有禁止使用道具"
            : null;
        var regenAid = RegenPotionFor(Palace.DungeonId);
        var hot = player.FindStatus(RegenStatusID);
        // 首領層門檻取兩者較寬者：首領層設定只會讓藥喝得更早，不會比平常更省。
        var boss = Palace.IsBossFloor;
        var regenCombatHP = boss ? Math.Max(Config.RegenPotionCombatHP, Config.BossRegenPotionCombatHP) : Config.RegenPotionCombatHP;
        var regenProjectedHP = boss ? Math.Max(Config.RegenPotionProjectedHP, Config.BossRegenPotionProjectedHP) : Config.RegenPotionProjectedHP;
        var emergencyHP = boss ? Math.Max(Config.EmergencyPotionHP, Config.BossEmergencyPotionHP) : Config.EmergencyPotionHP;
        var (pendingDamage, deferrableDamage) = PendingDamage(player);
        var s = new DeepDungeonPotionAdvisor.Snapshot
        {
            HP = player.PendingHPRatio,
            CurrentHP = (double)player.HPMP.CurHP / maxHP,
            PendingDamage = (double)pendingDamage / maxHP,
            DeferrableDamage = (double)deferrableDamage / maxHP,
            InCombat = player.InCombat,
            Engaged = engaged,
            ObservedDtps = ObservedDtps(),
            PerMobDtps = DeepDungeonPotionAdvisor.PerMobDtps((int)Palace.DungeonId, Palace.Floor),
            HotActive = hot != null,
            HotTicksLeft = hot is { } h ? DeepDungeonPotionAdvisor.HotTicksLeft((h.ExpireAt - World.CurrentTime).TotalSeconds) : 0,
            Usable = blocked == null,
            RegenConsent = Config.AutoUseDeepDungeonPotion && !unei && regenAid != default,
            RegenReady = true,
            RegenInStock = true,
            HealReady = true,
            HealInStock = true,
            HPGateBlocking = gate != HPGate.None,
            RegenCombatHP = regenCombatHP / 100.0,
            RegenProjectedHP = regenProjectedHP / 100.0,
            EmergencyHP = emergencyHP / 100.0,
            EmergencyOutOfCombat = Config.EmergencyPotionOutOfCombat,
            RegenWhenGateBlocks = Config.RegenPotionWhenHPGateBlocks,
        };

        // 第一輪先假設有貨、冷卻好了：不想喝就不必碰背包
        var d = DeepDungeonPotionAdvisor.Decide(s);
        LogOutOfCombatHealSkip(player, s);
        LogHealDeferred(s, d);
        LogIdleSkip(s, d, engaged, regenAid);
        var bigHit = Config.BigHitTopUp ? NextKnownBigHit(hints) : default;
        var topUp = new TopUpInput
        {
            Fraction = bigHit.Fraction,
            SecondsToHit = bigHit.Fraction > 0 ? (bigHit.At - World.CurrentTime).TotalSeconds : 0,
            Margin = Config.BigHitTopUpMargin / 100.0,
            CurrentHP = s.CurrentHP,
            PendingDamage = s.PendingDamage,
            DeferrableDamage = s.DeferrableDamage,
            InCombat = s.InCombat,
            HotActive = s.HotActive,
            HotTicksLeft = s.HotTicksLeft,
        };
        var topUpWanted = BigHitTopUp.BelowNeed(topUp);
        TrackBigHit(bigHit, s.CurrentHP, false);
        if (!d.WantRegen && !d.WantHeal && !topUpWanted)
        {
            _regenPushing = _healPushing = false;
            return;
        }

        var defs = ActionDefinitions.Instance;
        var cds = World.Client.Cooldowns;
        var duty = World.Client.DutyActions;
        var inv = InventoryManager.Instance();
        if (inv == null)
            return;

        var regenCount = 0;
        var regenReadyIn = 0f;
        if (d.WantRegen || topUpWanted)
        {
            regenReadyIn = defs[regenAid]?.ReadyIn(cds, duty) ?? float.MaxValue;
            regenCount = inv->GetInventoryItemCount(regenAid.ID, false, false, false);
            s.RegenReady = regenReadyIn <= 0f;
            s.RegenInStock = regenCount > Config.RegenPotionReserve;
        }

        var best = -1;
        var bestAmount = -1f;
        var second = -1;
        var healReadyIn = 0f;
        if (d.WantHeal || topUpWanted)
        {
            var pars = HealPotionParams();
            for (var i = 0; i < HealPotionCandidates.Length; ++i)
            {
                var aid = HealPotionCandidates[i];
                if (inv->GetInventoryItemCount(aid.ID % 1000000u, aid.ID >= 1000000u, false, false) <= 0)
                    continue;
                var amount = HealAmount(pars[i], maxHP);
                if (amount > bestAmount)
                {
                    second = best;
                    (best, bestAmount) = (i, amount);
                }
                else if (second < 0 || amount > HealAmount(pars[second], maxHP))
                    second = i;
            }
            s.HealInStock = best >= 0;
            healReadyIn = best >= 0 ? defs[HealPotionCandidates[best]]?.ReadyIn(cds, duty) ?? float.MaxValue : 0f;
            s.HealReady = healReadyIn <= 0f;
        }

        d = DeepDungeonPotionAdvisor.Decide(s);

        var plan = default(TopUpPlan);
        if (topUpWanted)
        {
            topUp.RegenAllowed = s.Usable && s.RegenConsent && s.RegenReady && s.RegenInStock;
            topUp.HealAllowed = s.Usable && s.HealReady && s.HealInStock;
            topUp.HealAmount = best >= 0 ? bestAmount / maxHP : 0;
            plan = BigHitTopUp.Plan(topUp);
            _hitShort |= plan.Short;
            LogTopUpShort(bigHit, topUp, plan, regenAid, best >= 0);
        }
        var topUpHeal = plan.DrinkHeal && !d.Heal;
        var topUpRegen = plan.DrinkRegen && !d.Regen;

        if (d.Heal || topUpHeal)
        {
            var aid = HealPotionCandidates[best];
            hints.ActionsToExecute.Push(aid, player, ActionQueue.Priority.VeryHigh);
            if (!_healPushing)
            {
                ++_potHealCount;
                if (Config.PotionLowStockNotice > 0 && !_lowHealNoticed)
                {
                    var total = 0;
                    foreach (var c in HealPotionCandidates)
                        total += inv->GetInventoryItemCount(c.ID % 1000000u, c.ID >= 1000000u, false, false);
                    _lowHealNoticed = NoticeLowPotionStock("治療劑", total - 1);
                }
                if (topUpHeal)
                {
                    ++_fightTopUpCount;
                    LogTopUpPush(aid, bigHit, topUp, plan);
                }
                else
                {
                    LogHealPush(player, s, d, aid, bestAmount, second, maxHP);
                }
            }
        }
        _healPushing = d.Heal || topUpHeal;

        if (d.Regen || topUpRegen)
        {
            // 大招前補的秘藥用高優先：判定前來得及多跳一次才有用
            hints.ActionsToExecute.Push(regenAid, player, topUpRegen ? ActionQueue.Priority.VeryHigh : ActionQueue.Priority.Medium);
            if (!_regenPushing)
            {
                ++_potRegenCount;
                if (Config.PotionLowStockNotice > 0 && !_lowRegenNoticed)
                    _lowRegenNoticed = NoticeLowPotionStock(regenAid.Name(), regenCount - 1);
                if (topUpRegen)
                {
                    ++_fightTopUpCount;
                    LogTopUpPush(regenAid, bigHit, topUp, plan);
                }
                else
                {
                    LogRegenPush(s, d, regenAid, engaged, gate, gatePct);
                }
            }
        }
        _regenPushing = d.Regen || topUpRegen;

        string? why = null;
        if (d.WantHeal && !d.Heal)
        {
            var cd = best >= 0 ? PotionCooldown(defs[HealPotionCandidates[best]]) : default;
            why = blocked != null ? $"想喝治療劑但{blocked}"
                : !s.HealInStock ? "想喝治療劑但背包裡沒有任何治療劑"
                : cd.Total > 0 && cd.Elapsed < PotionJustUsedSeconds ? null
                : $"想喝治療劑但還在冷卻中，剩 {(cd.Total > 0 ? cd.Remaining.ToString("f0") : "?")} 秒";
        }
        if (why == null && d.WantRegen && !d.Regen && s.RegenReady)
            why = blocked != null ? $"想喝{regenAid.Name()}但{blocked}"
                : regenCount <= 0 ? $"想喝{regenAid.Name()}但背包裡沒有"
                : $"想喝{regenAid.Name()}但只剩 {regenCount} 瓶（保留 {Config.RegenPotionReserve} 瓶給手動）";
        if (why != null && World.CurrentTime >= _potionBlockedLogAfter)
        {
            _potionBlockedLogAfter = World.CurrentTime.AddSeconds(NoPotionLogIntervalSeconds);
            Service.Logger.Information($"[DD] {why}｜{(s.InCombat ? "交戰中" : "脫戰")} HP {s.HP * 100:f0}%");
        }
    }

    private DateTime _topUpShortLoggedFor;

    // 區域模組換 CFC（每 10 層一組）就重建 ⇒ 每組每種最多提示一次
    private bool _lowRegenNoticed, _lowHealNoticed;

    /// <summary>剩餘量（不含這次喝掉的）到門檻以下就在聊天欄提示；回傳是否提示了。</summary>
    private bool NoticeLowPotionStock(string name, int remaining)
    {
        if (remaining > Config.PotionLowStockNotice)
            return false;
        remaining = Math.Max(0, remaining);
        Service.ChatGui.Print($"[BMR] 深層迷宮：{name}只剩 {remaining} 瓶（自動喝藥照常，不會停下）。");
        Service.Logger.Information($"[DD] 低存量提示：{name}剩 {remaining} 瓶（門檻 {Config.PotionLowStockNotice}），樓層 {Palace.Floor}");
        return true;
    }

    private static string HitName(uint aid) => new ActionID(ActionType.Spell, aid).Name();

    private void LogTopUpPush(ActionID potion, in BigHit hit, in TopUpInput i, in TopUpPlan plan)
        => Service.Logger.Information(
            $"[DD] 大招前補血：喝 {potion.Name()}｜{HitName(hit.Aid)} {i.SecondsToHit:f1} 秒後扣 {i.Fraction * 100:f0}%＋邊際 {i.Margin * 100:f0}%＝需要 {plan.Need * 100:f0}%" +
            $"｜目前 HP {i.CurrentHP * 100:f0}%（待生效傷害 {i.PendingDamage * 100:f0}%），不喝預估 {plan.Projected * 100:f0}%、能喝的都喝預估 {plan.Best * 100:f0}%");

    /// <summary>同一發大招只記一行（判定時刻差 2 秒內算同一發）。</summary>
    private void LogTopUpShort(in BigHit hit, in TopUpInput i, in TopUpPlan plan, ActionID regenAid, bool healInStock)
    {
        if (!plan.Short || Math.Abs((hit.At - _topUpShortLoggedFor).TotalSeconds) <= 2)
            return;
        _topUpShortLoggedFor = hit.At;
        var regen = regenAid == default ? "這裡沒有秘藥" : i.HotActive ? "已在回復中" : i.RegenAllowed ? "會喝" : "不能喝（沒勾自動喝、冷卻中、沒貨或變身／禁止道具）";
        var heal = !healInStock ? "背包裡沒有" : i.HealAllowed ? "算進去了" : "冷卻中或不能用";
        Service.Logger.Information(
            $"[DD] 大招前補血：藥水補不到｜{HitName(hit.Aid)} {i.SecondsToHit:f1} 秒後扣 {i.Fraction * 100:f0}%，需要 {plan.Need * 100:f0}%；不喝預估 {plan.Projected * 100:f0}%、藥水全用 {plan.Best * 100:f0}%" +
            $"（秘藥{regen}、治療劑{heal}）｜差的要靠其他治療（例：內丹）或在這一發前打倒首領");
    }

    private void LogOutOfCombatHealSkip(Actor player, in DeepDungeonPotionAdvisor.Snapshot s)
    {
        var low = !s.InCombat && !s.EmergencyOutOfCombat && s.HP < s.EmergencyHP;
        if (!low)
        {
            _oocHealSkipLogged = false;
            return;
        }
        if (_oocHealSkipLogged)
            return;
        _oocHealSkipLogged = true;
        Service.Logger.Information($"[DD] 脫戰 HP {player.HPRatio * 100f:f0}%：不喝治療劑（留給戰鬥；脫戰每 3 秒回 10%）");
    }

    private void LogHealDeferred(in DeepDungeonPotionAdvisor.Snapshot s, in DeepDungeonPotionAdvisor.Decision d)
    {
        var deferred = d.HealDeferred && s.Usable;
        if (deferred && !_healDeferredLogged)
            Service.Logger.Information($"[DD] 喝藥：等這一下打到再喝治療劑｜待生效傷害 {s.DeferrableDamage * 100:f0}%，目前 HP {s.CurrentHP * 100:f0}%（扣完 {s.HP * 100:f0}%，打不死）");
        _healDeferredLogged = deferred;
    }

    /// <summary>每場戰鬥只記第一次（交戰中咬住的隻數會跳動，逐次記會洗版）；脫戰時改成每次轉換記一行。</summary>
    private void LogIdleSkip(in DeepDungeonPotionAdvisor.Snapshot s, in DeepDungeonPotionAdvisor.Decision d, int engaged, ActionID regenAid)
    {
        var skipped = s.Usable && (d.IdleSkippedRegen || d.IdleSkippedHeal);
        if (skipped && !_idleSkipLogged)
        {
            var what = !d.IdleSkippedHeal ? regenAid.Name() : d.IdleSkippedRegen ? $"{regenAid.Name()}、治療劑" : "治療劑";
            var est = d.IdleSkippedHeal
                ? d.HealHP < s.EmergencyHP
                    ? $"治療劑門檻 {s.EmergencyHP * 100:f0}%"
                    : $"預估 4 秒後 {d.Projected4 * 100:f0}% < {DeepDungeonPotionAdvisor.HealProjectedHP * 100:f0}%"
                : $"預估 10 秒後 {d.Projected10 * 100:f0}%，{(Palace.IsBossFloor ? "BOSS 層" : "")}門檻 {(d.Projected10 < s.RegenProjectedHP ? s.RegenProjectedHP : s.RegenCombatHP) * 100:f0}%";
            Service.Logger.Information($"[DD] 不喝藥：{what}｜{(s.InCombat ? "交戰中" : "脫戰")} HP {s.HP * 100:f0}%、近 10 秒沒受傷（{est}｜咬住 {engaged} 隻，樓層下限每秒 {engaged * s.PerMobDtps * 100:f1}%）｜開始掉血就照常判斷{(s.InCombat ? "，這場戰鬥只記這一次" : "")}");
        }
        if (skipped)
            _idleSkipLogged = true;
        else if (!s.InCombat)
            _idleSkipLogged = false;
    }

    private void LogHealPush(Actor player, in DeepDungeonPotionAdvisor.Snapshot s, in DeepDungeonPotionAdvisor.Decision d, ActionID aid, float amount, int second, uint maxHP)
    {
        var cmp = "";
        if (second >= 0)
        {
            var other = HealAmount(HealPotionParams()[second], maxHP);
            cmp = $"，{HealPotionCandidates[second].Name()} 只回 {other:N0}＝{other * 100f / maxHP:f0}%";
        }
        var reason = d.HealHP < s.EmergencyHP
            ? $"HP {d.HealHP * 100:f0}% < {s.EmergencyHP * 100:f0}%"
            : $"HP {d.HealHP * 100:f0}%，預估 4 秒後 {d.Projected4 * 100:f0}% < {DeepDungeonPotionAdvisor.HealProjectedHP * 100:f0}%";
        if (s.PendingDamage > 0)
            reason += $"（目前 HP {s.CurrentHP * 100:f0}%，待生效傷害 {s.PendingDamage * 100:f0}%{(s.CurrentHP - s.PendingDamage > 0 ? "" : "，這一下會打死")}）";
        Service.Logger.Information($"[DD] 喝藥：{aid.Name()}（回 {amount:N0}＝{amount * 100f / maxHP:f0}%{cmp}）｜{(s.InCombat ? "交戰中" : "脫戰")} {reason}");
    }

    private void LogRegenPush(in DeepDungeonPotionAdvisor.Snapshot s, in DeepDungeonPotionAdvisor.Decision d, ActionID aid, int engaged, HPGate gate, int gatePct)
    {
        if (s.InCombat)
        {
            var thr = d.Projected10 < s.RegenProjectedHP ? s.RegenProjectedHP : s.RegenCombatHP;
            Service.Logger.Information($"[DD] 喝藥：{aid.Name()}｜交戰中 HP {s.HP * 100:f0}%，預估 10 秒後 {d.Projected10 * 100:f0}%（{(Palace.IsBossFloor ? "BOSS 層" : "")}門檻 {thr * 100:f0}%）｜咬住 {engaged} 隻，近 10 秒每秒受傷 {s.ObservedDtps * 100:f1}%（樓層下限 {engaged * s.PerMobDtps * 100:f1}%）");
            return;
        }
        var what = gate switch
        {
            HPGate.Bronze => "開銅寶箱",
            HPGate.Silver => "開銀寶箱",
            _ => "趕路",
        };
        var target = gatePct / 100.0;
        var natural = Math.Max(0, (target - s.HP) / DeepDungeonPotionAdvisor.RegenPerSecOutOfCombat);
        var withPotion = Math.Max(0, (target - s.HP) / (DeepDungeonPotionAdvisor.RegenPerSecOutOfCombat + DeepDungeonPotionAdvisor.HotTickFraction / DeepDungeonPotionAdvisor.HotTickInterval));
        Service.Logger.Information($"[DD] 喝藥：{aid.Name()}｜脫戰 HP {s.HP * 100:f0}%，低於{what}門檻 {gatePct}%（自然回復約 {natural:f0} 秒，加秘藥約 {withPotion:f0} 秒）");
    }
}
