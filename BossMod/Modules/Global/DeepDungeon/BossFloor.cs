namespace BossMod.Global.DeepDungeon;

// 本檔假設與契約：
// - 首領層的魔陶器、大招前補血的預告來源、每場首領戰一行摘要；全部在框架執行緒（提示建構鏈）上跑。
// - 跨幀只存數值（實體 ID、時間、數量），不存 Actor 或原生指標；首領每幀用 ID 重查。
// - 判斷本身在 BossFloorRules.cs（純函式）。
public abstract partial class AutoClear
{
    // 死者宮殿實測：強化自身＝狀態 687（傷害 ×1.30 已驗）、強化防禦＝狀態 1100；其他深層迷宮沒驗過，當成看不到。
    private const uint PotdStrengthSID = 687;
    private const uint PotdSteelSID = 1100;

    private bool SelfBuffStatusKnown(PomanderID p) => Palace.DungeonId == DeepDungeonState.DungeonType.POTD && p is PomanderID.Strength or PomanderID.Steel;

    private bool SelfBuffOn(Actor player, PomanderID p) => SelfBuffStatusKnown(p)
        && player.FindStatus(p == PomanderID.Strength ? PotdStrengthSID : PotdSteelSID) != null;

    /// <summary>場上最大 HP 最高的敵人；首領層上就是首領。找不到回 null。</summary>
    private Actor? FindBossFloorBoss()
    {
        Actor? best = null;
        foreach (var a in World.Actors)
        {
            if (a.Type != ActorType.Enemy || a.IsDestroyed || a.HPMP.MaxHP == 0)
                continue;
            if (best == null || a.HPMP.MaxHP > best.HPMP.MaxHP)
                best = a;
        }
        return best;
    }

    /// <summary>本幀最早一筆傷害預告還有幾秒；沒有＝<see cref="float.MaxValue"/>。</summary>
    private float NextPredictedHitIn(AIHints hints)
    {
        var now = World.CurrentTime;
        var best = float.MaxValue;
        foreach (ref readonly var d in CollectionsMarshal.AsSpan(hints.PredictedDamage))
        {
            var t = (float)(d.Activation - now).TotalSeconds;
            if (t >= 0 && t < best)
                best = t;
        }
        return best;
    }

    private readonly record struct BigHit(uint Aid, float Fraction, DateTime At);

    /// <summary>最早一筆「扣固定比例」的全體傷害預告；沒有回 Fraction＝0。</summary>
    private BigHit NextKnownBigHit(AIHints hints)
    {
        var now = World.CurrentTime;
        var res = default(BigHit);
        foreach (ref readonly var d in CollectionsMarshal.AsSpan(hints.PredictedDamage))
        {
            if (d.Type != AIHints.PredictedDamageType.Raidwide || d.Activation < now)
                continue;
            var f = KnownPercentHits.FractionOf(d.SourceAction);
            if (f > 0 && (res.Fraction == 0 || d.Activation < res.At))
                res = new(d.SourceAction, f, d.Activation);
        }
        return res;
    }

    #region 首領層魔陶器（Config.BossFloorPomanders）

    private (DeepDungeonState.DungeonType, byte) _bfPomFloor = (default, 255);
    private ulong _bfAttemptBoss;
    private DateTime _bfStrengthPushedAt, _bfSteelPushedAt;
    private DateTime _bfNextAttempt;
    private PomanderID _bfAttemptKind;
    private int _bfAttempts;
    private byte _bfRaisingLastCount = byte.MaxValue;
    private DateTime _bfRaisingCountChangedAt;

    private static float SecondsSince(DateTime at, DateTime now) => at == default ? float.MaxValue : (float)(now - at).TotalSeconds;

    private bool BossFloorPomanderFloorOk(DeepDungeonState.DungeonType dungeon, int floor)
        => BossFloorPomanderRules.FloorQualifies(floor, DungeonLastFloor(dungeon), Config.BossFloorPomanderLastFloors);

    /// <param name="alreadyPushed">同一幀已經有別條送出魔陶器（金寶箱騰位置、依時機、戰況）。</param>
    private void UpdateBossFloorPomanders(Actor player, AIHints hints, bool alreadyPushed)
    {
        var now = World.CurrentTime;
        var floor = (Palace.DungeonId, Palace.Floor);
        if (floor != _bfPomFloor)
        {
            _bfPomFloor = floor;
            _bfAttemptBoss = 0;
            (_bfStrengthPushedAt, _bfSteelPushedAt) = (default, default);
            _bfAttemptKind = PomanderID.None;
            _bfAttempts = 0;
        }
        var eo = Palace.DungeonId == DeepDungeonState.DungeonType.EO;
        var raisingId = TacticalPomanderRules.RaisingFor(eo);
        var raising = Palace.GetPomanderState(raisingId);
        if (raising.Count != _bfRaisingLastCount)
        {
            _bfRaisingLastCount = raising.Count;
            _bfRaisingCountChangedAt = now;
        }

        if (!Config.BossFloorPomanders || !Config.AllowPomander || !Palace.IsBossFloor || Palace.Floor == 0 || BetweenFloors || alreadyPushed || _chestPomanderPending)
            return;
        if (!BossFloorPomanderFloorOk(Palace.DungeonId, Palace.Floor))
            return;
        if (player.IsDead || InParty() || PlayerLoadingOrInEvent)
            return;

        var boss = FindBossFloorBoss();
        var bossId = boss?.InstanceID ?? 0;
        if (bossId != _bfAttemptBoss)
        {
            // 新的首領實體＝復生後重打：身上的增益已隨死亡消失，本次嘗試重新起算
            _bfAttemptBoss = bossId;
            (_bfStrengthPushedAt, _bfSteelPushedAt) = (default, default);
        }

        var manual = ActionManagerEx.LastManualPomanderUseTick;
        if (manual != 0 && Environment.TickCount64 - manual < TimedManualPauseMs)
            return;
        if (now < _bfRaisingCountChangedAt + RaisingSettle)
            return;
        if (IsPlayerTransformed(player) || player.FindStatus((uint)SID.Silence) != null || player.FindStatus((uint)SID.Pacification) != null || player.FindStatus((uint)SID.ItemPenalty) != null)
            return;

        var strengthId = eo ? PomanderID.ProtoStrength : PomanderID.Strength;
        var steelId = eo ? PomanderID.ProtoSteel : PomanderID.Steel;
        var strength = Palace.GetPomanderState(strengthId);
        var steel = Palace.GetPomanderState(steelId);
        var bossHP = boss is { IsDead: false } && boss.HPMP.MaxHP > 0 ? (float)boss.HPMP.CurHP / boss.HPMP.MaxHP : -1f;
        var situation = new BossFloorPomanderSituation(true, player.InCombat, bossHP, Config.BossFloorPomanderMinBossHP, NextPredictedHitIn(hints));
        var pick = BossFloorPomanderRules.Pick(situation,
            Config.BossFloorRaising && !_pomanderGiveUp.Contains(raisingId), new PomanderSlotView(raisingId, raising.Count, raising.Usable, raising.Active),
            new SelfBuffState(Config.BossFloorStrength && !_pomanderGiveUp.Contains(strengthId), SelfBuffStatusKnown(strengthId), SelfBuffOn(player, strengthId), SecondsSince(_bfStrengthPushedAt, now)),
            new PomanderSlotView(strengthId, strength.Count, strength.Usable, strength.Active),
            new SelfBuffState(Config.BossFloorSteel && !_pomanderGiveUp.Contains(steelId), SelfBuffStatusKnown(steelId), SelfBuffOn(player, steelId), SecondsSince(_bfSteelPushedAt, now)),
            new PomanderSlotView(steelId, steel.Count, steel.Usable, steel.Active));
        if (pick == PomanderID.None)
        {
            _bfAttemptKind = PomanderID.None;
            _bfAttempts = 0;
            return;
        }
        if (now < _bfNextAttempt)
            return;
        if (_bfAttemptKind != pick)
            (_bfAttemptKind, _bfAttempts) = (pick, 0);
        if (_bfAttempts >= SpecialItemMaxAttempts)
        {
            _pomanderGiveUp.Add(pick);
            Service.Logger.Information($"[DD] 首領層魔陶器：「{PomanderLogName(pick)}」連續 {SpecialItemMaxAttempts} 次送出都沒生效，本層放棄這一種。");
            return;
        }
        ++_bfAttempts;
        _bfNextAttempt = now + SpecialItemRetryInterval;
        if (pick == strengthId)
            _bfStrengthPushedAt = now;
        else if (pick == steelId)
            _bfSteelPushedAt = now;

        Service.Logger.Information(
            $"[DD] 首領層魔陶器：送出「{PomanderLogName(pick)}」第 {_bfAttempts}/{SpecialItemMaxAttempts} 次；樓層 {Palace.Floor}、戰鬥中={player.InCombat}、" +
            $"首領 HP {(bossHP < 0 ? "?" : $"{bossHP * 100:f1}%")}（門檻 {Config.BossFloorPomanderMinBossHP}%）、存量 {Palace.GetPomanderState(pick).Count}");
        hints.ActionsToExecute.Push(new ActionID(ActionType.Pomander, (uint)pick), null, ActionQueue.Priority.VeryHigh);
    }

    #endregion

    #region 每場首領戰一行摘要

    private const int FightLogCapacity = 16;
    private readonly (PomanderID Id, DateTime At)[] _fightPoms = new (PomanderID, DateTime)[FightLogCapacity];
    private readonly (uint Aid, float Fraction, float HPBefore, bool Short)[] _fightHits = new (uint, float, float, bool)[FightLogCapacity];
    private readonly byte[] _fightPomCounts = new byte[DeepDungeonState.NumPomanderSlots];
    private int _fightPomCount, _fightHitCount;
    private (DeepDungeonState.DungeonType, byte) _fightFloor = (default, 255);
    private bool _fightOpen;
    private ulong _fightBoss;
    private DateTime _fightStart;
    private float _fightBossHP = -1f;
    private int _fightAttempt;
    private int _fightRegen0, _fightHeal0, _fightTopUp0, _fightTopUpCount;

    // 大招追蹤：預告的判定時刻換了（上一發已結算）或預告消失，就把上一幀的 HP 記成「那一發打到前的 HP」
    private bool _hitTracking;
    private DateTime _hitAt;
    private uint _hitAid;
    private float _hitFraction, _hitHP;
    private bool _hitShort;

    private void TrackBigHit(in BigHit hit, double currentHP, bool shortNow)
    {
        if (hit.Fraction > 0)
        {
            if (_hitTracking && Math.Abs((hit.At - _hitAt).TotalSeconds) > 2)
                FinalizeBigHit();
            if (!_hitTracking)
                _hitShort = false;
            (_hitTracking, _hitAt, _hitAid, _hitFraction, _hitHP) = (true, hit.At, hit.Aid, hit.Fraction, (float)currentHP);
            _hitShort |= shortNow;
        }
        else if (_hitTracking)
        {
            FinalizeBigHit();
        }
    }

    private void FinalizeBigHit()
    {
        _hitTracking = false;
        if (_fightOpen && _fightHitCount < FightLogCapacity)
            _fightHits[_fightHitCount++] = (_hitAid, _hitFraction, _hitHP, _hitShort);
    }

    /// <summary>兩條提示路徑每幀都呼叫；只在首領層做事。</summary>
    private void UpdateBossFightLog(Actor player, bool bossModuleActive)
    {
        var floor = (Palace.DungeonId, Palace.Floor);
        if (floor != _fightFloor)
        {
            FinalizeBossFight(player, "離開樓層");
            _fightFloor = floor;
            _fightAttempt = 0;
            _fightPomCount = 0;
            for (var i = 0; i < _fightPomCounts.Length; ++i)
                _fightPomCounts[i] = Palace.Pomanders[i].Count;
        }
        if (!Palace.IsBossFloor || Palace.Floor == 0)
            return;

        var now = World.CurrentTime;
        for (var i = 0; i < _fightPomCounts.Length; ++i)
        {
            var c = Palace.Pomanders[i].Count;
            if (c < _fightPomCounts[i] && _fightPomCount < FightLogCapacity)
                _fightPoms[_fightPomCount++] = (Palace.GetPomanderID(i), now);
            _fightPomCounts[i] = c;
        }

        var boss = FindBossFloorBoss();
        if (_fightOpen)
        {
            if (boss != null && boss.InstanceID == _fightBoss && boss.HPMP.MaxHP > 0)
                _fightBossHP = (float)boss.HPMP.CurHP / boss.HPMP.MaxHP;
            if (player.IsDead)
                FinalizeBossFight(player, "陣亡");
            else if (!bossModuleActive || boss == null || boss.InstanceID != _fightBoss)
                FinalizeBossFight(player, boss == null || boss.InstanceID == _fightBoss && boss.IsDead ? "擊破" : "結束");
        }
        if (!_fightOpen && bossModuleActive && player.InCombat && !player.IsDead && boss != null)
        {
            _fightOpen = true;
            _fightBoss = boss.InstanceID;
            _fightStart = now;
            _fightBossHP = boss.HPMP.MaxHP > 0 ? (float)boss.HPMP.CurHP / boss.HPMP.MaxHP : -1f;
            ++_fightAttempt;
            _fightHitCount = 0;
            (_fightRegen0, _fightHeal0, _fightTopUp0) = (_potRegenCount, _potHealCount, _fightTopUpCount);
        }
    }

    private void FinalizeBossFight(Actor player, string outcome)
    {
        if (!_fightOpen)
            return;
        if (_hitTracking)
            FinalizeBigHit();
        _fightOpen = false;
        var now = World.CurrentTime;
        var sb = new StringBuilder();
        sb.Append($"[DD] 首領戰摘要 樓層 {_fightFloor.Item2} 第 {_fightAttempt} 次：{outcome}、交戰 {(now - _fightStart).TotalSeconds:f0} 秒、首領剩 {(_fightBossHP < 0 ? "?" : $"{_fightBossHP * 100:f1}%")}");
        sb.Append("｜魔陶器：");
        if (_fightPomCount == 0)
            sb.Append("無");
        for (var i = 0; i < _fightPomCount; ++i)
        {
            var (id, at) = _fightPoms[i];
            var t = (at - _fightStart).TotalSeconds;
            sb.Append(i > 0 ? "、" : "").Append($"{PomanderLogName(id)}（{(t < 0 ? $"開打前 {-t:f0}" : $"{t:f0}")} 秒）");
        }
        if (Config.BossFloorPomanders && !BossFloorPomanderFloorOk(_fightFloor.Item1, _fightFloor.Item2))
        {
            var first = BossFloorPomanderRules.FirstQualifyingFloor(DungeonLastFloor(_fightFloor.Item1), Config.BossFloorPomanderLastFloors);
            sb.Append($"（本層低於門檻，首領層魔陶器未使用：設定為最後 {Config.BossFloorPomanderLastFloors} 層＝{first} 層起）");
        }
        sb.Append($"｜固定比例大招 {_fightHitCount} 次");
        for (var i = 0; i < _fightHitCount; ++i)
        {
            var (aid, f, hp, shortOf) = _fightHits[i];
            sb.Append(i > 0 ? "、" : "：").Append($"{new ActionID(ActionType.Spell, aid).Name()} 前 HP {hp * 100:f0}%（扣 {f * 100:f0}%，餘裕 {(hp - f) * 100:+0;-0}%{(shortOf ? "，藥水補不到" : "")}）");
        }
        sb.Append($"｜自動喝藥：秘藥 {_potRegenCount - _fightRegen0}、治療劑 {_potHealCount - _fightHeal0}（其中大招前補血 {_fightTopUpCount - _fightTopUp0}）");
        Service.Logger.Information(sb.ToString());
        _fightPomCount = 0;
        _fightHitCount = 0;
    }

    #endregion
}
