namespace BossMod.Global.DeepDungeon;

// 本檔假設與契約：
// - 魔石／亞靈複製體「在特定時機用一個」：天之御柱深層推進最後階段每層一顆、正統優雷卡首領戰叫出一個複製體。判斷在 MagiciteStageRules。
// - 兩條提示路徑每幀都呼叫，框架執行緒；跨幀只存數值（樓層、數量、時間），不存 Actor 或原生指標。
// - 用成功＝持有數變少（不分是我們送的還是手動用的）；同一層一顆的限制也以此計。
public abstract partial class AutoClear
{
    private static readonly TimeSpan StagedMagiciteSettle = TimeSpan.FromSeconds(10);
    private static readonly uint[] FriendlyDemicloneNameIds = [12319, 12320, 12321];

    private (DeepDungeonState.DungeonType, byte) _smFloor = (default, 255);
    private int _smHeldLast;
    private bool _smUsedThisFloor;
    private DateTime _smUsedAt;
    private int _smAttempts;
    private DateTime _smNextAttempt;
    private bool _smGiveUp;
    private bool _stagedMagicitePushedThisFrame;

    private static bool DeepDungeonItemPushed(AIHints hints)
    {
        var entries = hints.ActionsToExecute.Entries;
        for (var i = 0; i < entries.Count; ++i)
            if (entries[i].Action.Type is ActionType.Pomander or ActionType.Magicite)
                return true;
        return false;
    }

    private bool FriendlyDemiclonePresent()
    {
        foreach (var a in World.Actors)
            if (!a.IsDeadOrDestroyed && Array.IndexOf(FriendlyDemicloneNameIds, a.NameID) >= 0)
                return true;
        return false;
    }

    private void UpdateStagedMagicite(Actor player, AIHints hints)
    {
        _stagedMagicitePushedThisFrame = false;
        var now = World.CurrentTime;
        var floor = (Palace.DungeonId, Palace.Floor);
        var held = MagiciteStageRules.HeldCount(Palace.Magicite);
        if (floor != _smFloor)
        {
            _smFloor = floor;
            _smUsedThisFloor = false;
            _smAttempts = 0;
            _smGiveUp = false;
        }
        else if (held < _smHeldLast)
        {
            _smUsedThisFloor = true;
            _smUsedAt = now;
            _smAttempts = 0;
        }
        _smHeldLast = held;

        var hoh = Config.DeepProgressionMagicite && Config.DeepProgression && Config.AllowPomander && Palace.DungeonId == DeepDungeonState.DungeonType.HOH;
        var eo = Config.BossFloorDemiclone && Palace.DungeonId == DeepDungeonState.DungeonType.EO;
        if (!hoh && !eo || held == 0 || Palace.Floor == 0 || BetweenFloors || _chestPomanderPending || PlayerLoadingOrInEvent || player.IsDead)
            return;
        if (now < _smUsedAt + StagedMagiciteSettle || now < _timedFloorSince + TimedSettle || _healPushing || _regenPushing || DeepDungeonItemPushed(hints))
            return;
        if (IsActionLocked(player) || player.FindStatus((uint)SID.ItemPenalty) != null || player.FindStatus((uint)SID.MagicitePenalty) != null)
            return;

        int? slot = null;
        if (hoh)
        {
            var endFloor = PomanderProgressionRules.EndFloor(Config.DeepProgressionEndFloor, DungeonLastFloor(Palace.DungeonId));
            var final = PomanderProgressionRules.StageOf(Palace.Floor, endFloor, ProgressionThresholdsFromConfig()) == ProgressionStage.Final;
            if (MagiciteStageRules.HohFloorClearWanted(final, Palace.IsBossFloor, Palace.PassageActive, _smUsedThisFloor))
                slot = MagiciteStageRules.PickHohFloorClear(Palace.Magicite);
        }
        else if (Palace.IsBossFloor && player.InCombat)
        {
            var boss = FindBossFloorBoss();
            if (MagiciteStageRules.BossDemicloneWanted(true, true, boss is { IsDead: false }, _smUsedThisFloor, FriendlyDemiclonePresent(), player.FindStatus((uint)SID.DemicloneForbidden) != null))
                slot = MagiciteStageRules.PickBossDemiclone(Palace.Magicite);
        }
        if (slot is not int s)
        {
            _smAttempts = 0;
            return;
        }
        if (_smGiveUp || now < _smNextAttempt)
            return;
        if (_smAttempts >= SpecialItemMaxAttempts)
        {
            _smGiveUp = true;
            Service.Logger.Information($"[DD] {(hoh ? "最後階段魔石" : "首領層亞靈複製體")}：連續 {SpecialItemMaxAttempts} 次送出數量都沒變，本層放棄。");
            return;
        }
        ++_smAttempts;
        _smNextAttempt = now + SpecialItemRetryInterval;
        _stagedMagicitePushedThisFrame = true;
        var kind = Palace.Magicite[s];
        Service.Logger.Information(
            $"[DD] {(hoh ? "最後階段魔石" : "首領層亞靈複製體")}：送出第 {s + 1} 格「{MagiciteName(kind)}」（型別 {kind}）第 {_smAttempts}/{SpecialItemMaxAttempts} 次；" +
            $"樓層 {Palace.Floor}、戰鬥中={player.InCombat}、三格＝[{Palace.Magicite[0]}, {Palace.Magicite[1]}, {Palace.Magicite[2]}]");
        hints.ActionsToExecute.Push(new ActionID(ActionType.Magicite, (uint)(s + 1)), null, ActionQueue.Priority.VeryHigh);
    }
}
