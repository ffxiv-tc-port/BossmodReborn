using BossMod.Autorotation;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using FFXIVClientStructs.FFXIV.Client.Game.Group;

namespace BossMod.AI;

sealed class AIManager : IDisposable
{
    public static AIManager? Instance;
    public readonly RotationModuleManager Autorot;
    public readonly AIController Controller;
    private static readonly AIConfig _config = Service.Config.Get<AIConfig>();
    private readonly AIManagementWindow _wndAI;
    public int MasterSlot = PartyState.PlayerSlot; // non-zero means corresponding player is master
    public AIBehaviour? Beh;
    public Preset? AiPreset;
    private bool _autoEnableAttempted;
    private TransientConfigOverrides.StringOverride? _appliedPresetOverride;
    private readonly AIStateLog _stateLog = new(static () => Environment.TickCount64, static msg => Service.Logger?.Information(msg));

    // 狀態 log 的來源標籤（同時是節流的鍵）；別的類別的寫入點用 NoteState 傳自己的常數。
    internal const string SrcUnknown = "未列管的路徑（設定檔重新載入、反射或其他插件直接改欄位）";
    internal const string SrcCommandAI = "指令 /bmrai";
    internal const string SrcCommandCfg = "指令 /bmr cfg";
    internal const string SrcWindowAI = "AI 視窗";
    internal const string SrcWindowConfig = "設定視窗";
    internal const string SrcDtr = "伺服器資訊欄點擊";
    internal const string SrcIpcSetEnabled = "IPC BossMod.AI.SetEnabled";
    internal const string SrcIpcSetPreset = "IPC BossMod.AI.SetPreset";
    internal const string SrcIpcConfiguration = "IPC BossMod.Configuration";
    internal const string SrcIpcTransientPreset = "IPC 暫時覆寫 AI 預設（SetTransientString／ClearTransient／ClearAllTransient／擁有者卸載）";
    private const string SrcAutoEnable = "登入後自動開啟（Enable AI automatically when the plugin loads）";
    private const string SrcMasterGone = "跟隨對象不在隊伍資料裡，自動關閉";

    public WorldState WorldState => Autorot.Bossmods.WorldState;
    public float ForceMovementIn => Beh?.ForceMovementIn ?? float.MaxValue;
    public string GetAIPreset => AiPreset?.Name ?? string.Empty;

    /// <summary>AI 目前是否在運作。判的條件與 /bmrai toggle、AI 視窗標題完全相同（Beh != null）。</summary>
    public bool IsEnabled => Beh != null;

    public AIManager(RotationModuleManager autorot, ActionManagerEx amex, MovementOverride movement)
    {
        Instance = this;
        _wndAI = new AIManagementWindow(this);
        Autorot = autorot;
        Controller = new(autorot.WorldState, amex, movement);
        Service.CommandManager.AddHandler("/bmrai", new Dalamud.Game.Command.CommandInfo(OnCommand) { HelpMessage = "Toggle AI mode" });
        // the plugin instance (and this manager) survives character switches and full relogs
        // within the same game client session - re-arm the one-shot auto-enable attempt on
        // every new character login, not just once for the plugin's entire lifetime
        Service.ClientState.Login += OnLogin;
    }

    private void OnLogin() => _autoEnableAttempted = false;

    public void SetAIPreset(Preset? p)
    {
        AiPreset = p;
        _config.AIAutorotPresetName = p?.Name;
        Beh?.AIPreset = p;
    }

    public void Dispose()
    {
        // 卸載不一定在主執行緒，不碰 _stateLog
        if (Beh != null)
            Service.Logger?.Information("[BMR AI 狀態] AI 開→關（來源：插件卸載）");
        SwitchToIdle();
        _wndAI.Dispose();
        Service.CommandManager.RemoveHandler("/bmrai");
        Service.ClientState.Login -= OnLogin;
        Instance = null;
    }

    private AIStateSnapshot CaptureState()
        => new(Beh != null, Beh != null ? MasterSlot : PartyState.PlayerSlot, _config.ForbidMovement, _config.ForbidAIMovementMounted, _config.ForbidActions, AiPreset?.Name);

    /// <summary>寫入點改完 AI 狀態後呼叫：真的變了才記一行。只在主執行緒呼叫；<paramref name="source"/> 傳上面的常數。</summary>
    internal void NoteState(string source) => _stateLog.Note(CaptureState(), source);

    private long _aiErrorLoggedAtMs = long.MinValue / 2; // 不用 MinValue：下面相減會溢位

    // AI 的例外原本變成沒人觀察的 Task（GC 時才由 Dalamud 記、無節流）；改成主執行緒每 10 秒至多一行
    private void ReportAIError(string where, Exception ex)
    {
        var now = Environment.TickCount64;
        if (now - _aiErrorLoggedAtMs < 10_000)
            return;
        _aiErrorLoggedAtMs = now;
        Service.Logger.Error(ex, $"[AI] AIBehaviour.Execute {where}擲出例外（同類失敗每 10 秒最多記一次）");
    }

    // 設定頁的整數輸入框沒有夾限（0 按「−」＝−1）；讀取處夾到隊伍槽號範圍，不改存檔值
    private int FollowSlot => Math.Clamp(_config.FollowSlot, 0, PartyState.MaxPartySize - 1);

    public void Update()
    {
        NoteState(SrcUnknown);
        ApplyTransientAIPresetIfChanged();

        if (!_autoEnableAttempted && _config.AutoEnableOnLoad && Beh == null && WorldState.Party.Player() != null
            && WorldState.Party.Members[FollowSlot].IsValid())
        {
            // deferred to the first tick where party data actually exists (rather than done in the constructor) so this doesn't race plugin load;
            // only attempted once per login, so it won't fight a player who deliberately switches AI back off afterward.
            // Player() (world actor) and Members[].IsValid() (party-list network state) are independent data streams that don't necessarily land on
            // the same tick: gate on both, otherwise the "!Members[MasterSlot].IsValid() -> SwitchToIdle()" check right below undoes this on the
            // same frame it just enabled AI (and it never retries, since the attempt flag is already set).
            _autoEnableAttempted = true;
            SwitchToFollow(FollowSlot);
            NoteState(SrcAutoEnable);
        }

        if (!WorldState.Party.Members[MasterSlot].IsValid())
        {
            SwitchToIdle();
            NoteState(SrcMasterGone);
        }

        var player = WorldState.Party.Player();
        var master = WorldState.Party[MasterSlot];
        var canRun = Beh != null && player != null && master != null && !WorldState.Party.Members[PartyState.PlayerSlot].InCutscene;
        var running = canRun && !ExternalZoneYield.Effective;
        if (canRun && !running)
            Beh!.UpdateYielded(player!);
        if (running)
        {
            var exec = Beh!.Execute(player!, master!);
            if (exec.IsFaulted)
                ReportAIError("主執行緒那段", exec.Exception!.InnerException ?? exec.Exception);
        }
        if (Beh?.TakeBackgroundError() is { } bgError)
            ReportAIError("背景尋路後的後半段", bgError);
        if (!running)
            Controller.Clear();
        Controller.ArrivalHoldEnabled = _config.ArrivalHold;
        Controller.ArrivalHoldDistance = _config.ArrivalHoldDistance;
        Controller.Update(player, Autorot.Hints, WorldState.CurrentTime);
        // 純顯示。呼叫點在自動移動模組（_rotation.Update）之後、疊加層（WindowSystem.Draw）之前；AI 沒在跑就只清掉它留下的舊路線
        Autorotation.MiscAI.NormalMovement.OfferAIVisualization(running ? Beh?.PathVisualization : null);
    }

    public void SwitchToIdle()
    {
        Beh?.Dispose();
        Beh = null;
        MasterSlot = PartyState.PlayerSlot;
        Autorot.Preset = null;
        Controller.Clear();
        _wndAI.UpdateTitle();
    }

    public void SwitchToFollow(int masterSlot)
    {
        SwitchToIdle();
        MasterSlot = WorldState.Party[masterSlot]?.Name == null ? 0 : masterSlot;
        Beh = new AIBehaviour(Controller, Autorot, FindPreset(_config.AIAutorotPresetNameEffective));
        _wndAI.UpdateTitle();
    }

    private Preset? FindPreset(string? name)
    {
        var presets = Autorot.Database.Presets.AllPresets;
        var count = presets.Count;
        for (var i = 0; i < count; ++i)
            if (string.Equals(presets[i].Name, name, PresetDatabase.NameComparison))
                return presets[i];
        return null;
    }

    /// <summary>
    /// 其他插件的 AI 預設覆寫（TransientConfigOverrides）有新的一次設定或被清掉時，套到執行中的 AI；不寫設定欄位。
    /// 只在框架執行緒呼叫。SetAIPreset（使用者在視窗選、舊的 AI.SetPreset）照舊立即生效＝最後寫的為準。
    /// </summary>
    internal void ApplyTransientAIPresetIfChanged()
    {
        var ov = TransientConfigOverrides.AIAutorotPresetName;
        if (ReferenceEquals(ov, _appliedPresetOverride))
            return;
        _appliedPresetOverride = ov;
        var name = ov != null ? ov.Value : _config.AIAutorotPresetName;
        var preset = FindPreset(name);
        if (!ReferenceEquals(preset, AiPreset))
            Service.Logger.Information(ov == null
                ? $"[BMR AI] 暫時覆寫已清除，AI 自動循環預設回到你選的「{preset?.Name ?? "（不選）"}」。"
                : $"[BMR AI] {ov.Owner} 暫時把 AI 自動循環預設改成「{ov.Value ?? "（不選）"}」{(name != null && preset == null ? "（找不到同名預設，AI 不帶自動循環）" : "")}，不寫進設定檔。");
        AiPreset = preset;
        Beh?.AIPreset = preset;
        NoteState(SrcIpcTransientPreset);
    }

    private unsafe int FindPartyMemberSlotFromSender(SeString sender)
    {
        var sources = sender.Payloads.Count != 0 ? sender.Payloads[0] : null;
        if (sources is not PlayerPayload source)
            return -1;
        var group = GroupManager.Instance()->GetGroup();
        var slot = -1;
        // MemberCount 是遊戲寫入的 byte，PartyMembers 是 FixedSizeArray8 —— 兩者之間沒有結構
        // 保證，Count 異常時會索引到陣列外。夾到容量內，越界時安靜少讀。
        var memberCount = Math.Min((int)group->MemberCount, group->PartyMembers.Length);
        for (var i = 0; i < memberCount; ++i)
        {
            if (group->PartyMembers[i].HomeWorld == source.World.RowId && group->PartyMembers[i].NameString == source.PlayerName)
            {
                slot = i;
                break;
            }
        }
        return slot >= 0 ? Array.FindIndex(WorldState.Party.Members, m => m.ContentId == group->PartyMembers[slot].ContentId) : -1;
    }

    private void OnCommand(string cmd, string message)
    {
        OnCommandCore(cmd, message);
        NoteState(SrcCommandAI);
    }

    private void OnCommandCore(string cmd, string message)
    {
        var messageData = message.Split(' ');
        if (messageData.Length == 0)
            return;

        var configModified = false;

        switch (messageData[0].ToUpperInvariant())
        {
            case "ON":
                EnableConfig(true);
                break;
            case "OFF":
                EnableConfig(false);
                break;
            case "TOGGLE":
                ToggleConfig();
                break;
            case "TARGETMASTER":
                configModified = ToggleFocusTargetMaster();
                break;
            case "FOLLOW":
                var cfgFollowSlot = _config.FollowSlot;
                HandleFollowCommand(messageData);
                configModified = cfgFollowSlot != _config.FollowSlot;
                break;
            case "UI":
                configModified = ToggleDebugMenu();
                break;
            case "FORBIDACTIONS":
                var cfgForbidActions = _config.ForbidActions;
                ToggleForbidActions(messageData);
                configModified = cfgForbidActions != _config.ForbidActions;
                break;
            case "FORBIDMOVEMENT":
                var cfgForbidMovement = _config.ForbidMovement;
                ToggleForbidMovement(messageData);
                configModified = cfgForbidMovement != _config.ForbidMovement;
                break;
            case "IDLEWHILEMOUNTED":
                var cfgMountedIdle = _config.ForbidAIMovementMounted;
                ToggleIdleWhileMounted(messageData);
                configModified = cfgMountedIdle != _config.ForbidAIMovementMounted;
                break;
            case "FOLLOWOUTOFCOMBAT":
                var cfgFollowOOC = _config.FollowOutOfCombat;
                ToggleFollowOutOfCombat(messageData);
                configModified = cfgFollowOOC != _config.FollowOutOfCombat;
                break;
            case "FOLLOWCOMBAT":
                var cfgFollowIC = _config.FollowDuringCombat;
                ToggleFollowCombat(messageData);
                configModified = cfgFollowIC != _config.FollowDuringCombat;
                break;
            case "FOLLOWMODULE":
                var cfgFollowM = _config.FollowDuringActiveBossModule;
                ToggleFollowModule(messageData);
                configModified = cfgFollowM != _config.FollowDuringActiveBossModule;
                break;
            case "FOLLOWTARGET":
                var cfgFollowT = _config.FollowTarget;
                ToggleFollowTarget(messageData);
                configModified = cfgFollowT != _config.FollowTarget;
                break;
            case "OBSTACLEMAPS":
                var cfgOM = _config.DisableObstacleMaps;
                ToggleObstacleMaps(messageData);
                configModified = cfgOM != _config.DisableObstacleMaps;
                break;

            case "POSITIONAL":
                var cfgPositional = _config.DesiredPositional;
                HandlePositionalCommand(messageData);
                configModified = cfgPositional != _config.DesiredPositional;
                break;
            case "MAXDISTANCETARGET":
                var cfgMDT = _config.MaxDistanceToTarget;
                HandleMaxDistanceTargetCommand(messageData);
                configModified = cfgMDT != _config.MaxDistanceToTarget;
                break;
            case "MAXDISTANCESLOT":
                var cfgMDS = _config.MaxDistanceToSlot;
                HandleMaxDistanceSlotCommand(messageData);
                configModified = cfgMDS != _config.MaxDistanceToSlot;
                break;
            case "MINDISTANCE":
                var cfgMinDT = _config.MinDistance;
                HandleMinDistanceCommand(messageData);
                configModified = cfgMinDT != _config.MinDistance;
                break;
            case "PREFDISTANCE":
                var cfgPrefDS = _config.PreferredDistance;
                HandlePrefDistanceCommand(messageData);
                configModified = cfgPrefDS != _config.PreferredDistance;
                break;
            case "MOVEDELAY":
                var cfgMD = _config.MoveDelay;
                HandleMoveDelayCommand(messageData);
                configModified = cfgMD != _config.MoveDelay;
                break;
            case "SETPRESETNAME":
                if (cmd.Length <= 2)
                {
                    Service.Log("Specify an AI autorotation preset name.");
                    return;
                }
                else
                {
                    var cfgARPreset = _config.AIAutorotPresetName;
                    ParseAIAutorotationSetCommand(messageData);
                    configModified = cfgARPreset != _config.AIAutorotPresetName;
                }
                break;
            default:
                Service.ChatGui.Print($"[AI] Unknown command: {messageData[0]}");
                return;
        }

        if (configModified)
            _config.Modified.Fire();
    }

    /// <summary>
    /// /bmrai on|off 的實作。BossMod.AI.SetEnabled 這個 IPC 端點也走這裡（不複製邏輯），
    /// 所以呼叫端拿到的行為與使用者自己打指令逐字相同 —— 包含 SwitchToIdle() 裡的
    /// Controller.Clear()（把導航目標清成 null，正在走的路一併停下）。
    /// </summary>
    internal void EnableConfig(bool enable)
    {
        if (enable)
            SwitchToFollow(FollowSlot);
        else
            SwitchToIdle();
    }

    private void ToggleConfig()
    {
        if (Beh == null)
            SwitchToFollow(FollowSlot);
        else
            SwitchToIdle();
    }

    private bool ToggleFocusTargetMaster()
    {
        _config.FocusTargetMaster = !_config.FocusTargetMaster;
        return true;
    }

    private void ToggleObstacleMaps(string[] messageData)
    {
        if (messageData.Length == 1)
            _config.DisableObstacleMaps = !_config.DisableObstacleMaps;
        else
        {
            switch (messageData[1].ToUpperInvariant())
            {
                case "ON":
                    _config.DisableObstacleMaps = false;
                    break;
                case "OFF":
                    _config.DisableObstacleMaps = true;
                    break;
                default:
                    Service.ChatGui.Print($"[AI] Unknown obstacle map command: {messageData[1]}");
                    return;
            }
        }
        Service.Log($"[AI] Obstacle maps are now {(_config.DisableObstacleMaps ? "disabled" : "enabled")}");
    }

    private void ToggleIdleWhileMounted(string[] messageData)
    {
        if (messageData.Length == 1)
            _config.ForbidAIMovementMounted = !_config.ForbidAIMovementMounted;
        else
        {
            switch (messageData[1].ToUpperInvariant())
            {
                case "ON":
                    _config.ForbidAIMovementMounted = true;
                    break;
                case "OFF":
                    _config.ForbidAIMovementMounted = false;
                    break;
                default:
                    Service.ChatGui.Print($"[AI] Unknown idle while mounted command: {messageData[1]}");
                    return;
            }
        }
        Service.Log($"[AI] Idle while mounted is now {(_config.ForbidAIMovementMounted ? "enabled" : "disabled")}");
    }

    private void HandleFollowCommand(string[] messageData)
    {
        if (messageData.Length < 2)
        {
            Service.ChatGui.Print("[AI] Missing follow target.");
            return;
        }

        if (messageData[1].StartsWith("Slot", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(messageData[1].AsSpan(4), out var slot) && slot >= 1 && slot <= 8)
        {
            SwitchToFollow(slot - 1);
            _config.FollowSlot = slot - 1;
        }
        else
        {
            var memberIndex = FindPartyMemberByName(string.Join(" ", messageData.Skip(1)));
            if (memberIndex >= 0)
            {
                SwitchToFollow(memberIndex);
                _config.FollowSlot = memberIndex;
            }
            else
                Service.ChatGui.Print($"[AI] Unknown party member: {string.Join(" ", messageData.Skip(1))}");
        }
    }

    private bool ToggleDebugMenu()
    {
        _config.DrawUI = !_config.DrawUI;
        Service.Log($"[AI] AI menu is now {(_config.DrawUI ? "enabled" : "disabled")}");
        return true;
    }

    private void ToggleForbidActions(string[] messageData)
    {
        if (messageData.Length == 1)
            _config.ForbidActions = !_config.ForbidActions;
        else
        {
            switch (messageData[1].ToUpperInvariant())
            {
                case "ON":
                    _config.ForbidActions = true;
                    break;
                case "OFF":
                    _config.ForbidActions = false;
                    break;
                default:
                    Service.ChatGui.Print($"[AI] Unknown forbid actions command: {messageData[1]}");
                    return;
            }
        }
        Service.Log($"[AI] Forbid actions is now {(_config.ForbidActions ? "enabled" : "disabled")}");
    }

    private void ToggleForbidMovement(string[] messageData)
    {
        if (messageData.Length == 1)
            _config.ForbidMovement = !_config.ForbidMovement;
        else
        {
            switch (messageData[1].ToUpperInvariant())
            {
                case "ON":
                    _config.ForbidMovement = true;
                    break;
                case "OFF":
                    _config.ForbidMovement = false;
                    break;
                default:
                    Service.ChatGui.Print($"[AI] Unknown forbid movement command: {messageData[1]}");
                    return;
            }
        }
        Service.Log($"[AI] Forbid movement is now {(_config.ForbidMovement ? "enabled" : "disabled")}");
    }

    private void ToggleFollowOutOfCombat(string[] messageData)
    {
        if (messageData.Length == 1)
            _config.FollowOutOfCombat = !_config.FollowOutOfCombat;
        else
        {
            switch (messageData[1].ToUpperInvariant())
            {
                case "ON":
                    _config.FollowOutOfCombat = true;
                    break;
                case "OFF":
                    _config.FollowOutOfCombat = false;
                    break;
                default:
                    Service.ChatGui.Print($"[AI] Unknown follow out of combat command: {messageData[1]}");
                    return;
            }
        }
        Service.Log($"[AI] Follow out of combat is now {(_config.FollowOutOfCombat ? "enabled" : "disabled")}");
    }

    private void ToggleFollowCombat(string[] messageData)
    {
        if (messageData.Length == 1)
        {
            if (_config.FollowDuringCombat)
            {
                _config.FollowDuringCombat = false;
                _config.FollowDuringActiveBossModule = false;
            }
            else
                _config.FollowDuringCombat = true;
        }
        else
        {
            switch (messageData[1].ToUpperInvariant())
            {
                case "ON":
                    _config.FollowDuringCombat = true;
                    break;
                case "OFF":
                    _config.FollowDuringCombat = false;
                    _config.FollowDuringActiveBossModule = false;
                    break;
                default:
                    Service.ChatGui.Print($"[AI] Unknown follow during combat command: {messageData[1]}");
                    return;
            }
        }
        Service.Log($"[AI] Follow during combat is now {(_config.FollowDuringCombat ? "enabled" : "disabled")}");
        Service.Log($"[AI] Follow during active boss module is now {(_config.FollowDuringActiveBossModule ? "enabled" : "disabled")}");
    }

    private void ToggleFollowModule(string[] messageData)
    {
        if (messageData.Length == 1)
        {
            _config.FollowDuringActiveBossModule = !_config.FollowDuringActiveBossModule;
            if (!_config.FollowDuringCombat)
                _config.FollowDuringCombat = true;
        }
        else
        {
            switch (messageData[1].ToUpperInvariant())
            {
                case "ON":
                    _config.FollowDuringActiveBossModule = true;
                    _config.FollowDuringCombat = true;
                    break;
                case "OFF":
                    _config.FollowDuringActiveBossModule = false;
                    break;
                default:
                    Service.ChatGui.Print($"[AI] Unknown follow during active boss module command: {messageData[1]}");
                    return;
            }
        }
        Service.Log($"[AI] Follow during active boss module is now {(_config.FollowDuringActiveBossModule ? "enabled" : "disabled")}");
        Service.Log($"[AI] Follow during combat is now {(_config.FollowDuringCombat ? "enabled" : "disabled")}");
    }

    private void ToggleFollowTarget(string[] messageData)
    {
        if (messageData.Length == 1)
            _config.FollowTarget = !_config.FollowTarget;
        else
        {
            switch (messageData[1].ToUpperInvariant())
            {
                case "ON":
                    _config.FollowTarget = true;
                    break;
                case "OFF":
                    _config.FollowTarget = false;
                    break;
                default:
                    Service.ChatGui.Print($"[AI] Unknown follow target command: {messageData[1]}");
                    return;
            }
        }
        Service.Log($"[AI] Following targets is now {(_config.FollowTarget ? "enabled" : "disabled")}");
    }

    private void HandlePositionalCommand(string[] messageData)
    {
        if (messageData.Length < 2)
            Service.ChatGui.Print("[AI] Missing positional type.");

        var msg = messageData[1];
        switch (msg.ToUpperInvariant())
        {
            case "ANY":
                _config.DesiredPositional = Positional.Any;
                break;
            case "FLANK":
                _config.DesiredPositional = Positional.Flank;
                break;
            case "REAR":
                _config.DesiredPositional = Positional.Rear;
                break;
            case "FRONT":
                _config.DesiredPositional = Positional.Front;
                break;
            default:
                Service.ChatGui.Print($"[AI] Unknown positional: {msg}");
                return;
        }
        Service.Log($"[AI] Desired positional set to {_config.DesiredPositional}");
    }

    private void HandleMaxDistanceTargetCommand(string[] messageData)
    {
        if (messageData.Length < 2)
        {
            Service.ChatGui.Print("[AI] Missing distance value.");
            return;
        }

        var distanceStr = messageData[1].Replace(',', '.');
        if (!float.TryParse(distanceStr, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var distance))
        {
            Service.ChatGui.Print("[AI] Invalid distance value.");
            return;
        }

        _config.MaxDistanceToTarget = distance;
        Service.Log($"[AI] Max distance to target set to {distance}");
    }

    private void HandleMaxDistanceSlotCommand(string[] messageData)
    {
        if (messageData.Length < 2)
        {
            Service.ChatGui.Print("[AI] Missing distance value.");
            return;
        }

        var distanceStr = messageData[1].Replace(',', '.');
        if (!float.TryParse(distanceStr, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var distance))
        {
            Service.ChatGui.Print("[AI] Invalid distance value.");
            return;
        }

        _config.MaxDistanceToSlot = distance;
        Service.Log($"[AI] Max distance to slot set to {distance}");
    }

    private void HandleMinDistanceCommand(string[] messageData)
    {
        if (messageData.Length < 2)
        {
            Service.ChatGui.Print("[AI] Missing distance value.");
            return;
        }

        var distanceStr = messageData[1].Replace(',', '.');
        if (!float.TryParse(distanceStr, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var distance))
        {
            Service.ChatGui.Print("[AI] Invalid distance value.");
            return;
        }

        _config.MinDistance = distance;
        Service.Log($"[AI] Min distance to slot set to {distance}");
    }

    private void HandlePrefDistanceCommand(string[] messageData)
    {
        if (messageData.Length < 2)
        {
            Service.ChatGui.Print("[AI] Missing distance value.");
            return;
        }

        var distanceStr = messageData[1].Replace(',', '.');
        if (!float.TryParse(distanceStr, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var distance))
        {
            Service.ChatGui.Print("[AI] Invalid distance value.");
            return;
        }

        _config.PreferredDistance = distance;
        Service.Log($"[AI] Preferred distance to slot set to {distance}");
    }

    private void HandleMoveDelayCommand(string[] messageData)
    {
        if (messageData.Length < 2)
        {
            Service.ChatGui.Print("[AI] Missing delay value.");
            return;
        }

        var moveStr = messageData[1].Replace(',', '.');
        if (!float.TryParse(moveStr, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var delay))
        {
            Service.ChatGui.Print("[AI] Invalid delay value.");
            return;
        }

        _config.MoveDelay = delay;
        Service.Log($"[AI] Max distance to target set to {delay}");
    }

    private int FindPartyMemberByName(string name)
    {
        for (var i = 0; i < 8; ++i)
        {
            var member = Autorot.WorldState.Party[i];
            if (member != null && member.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return -1;
    }

    private void ParseAIAutorotationSetCommand(string[] presetName)
    {
        if (presetName.Length < 2)
        {
            Service.Log("No valid preset name provided.");
            return;
        }

        var userInput = string.Join(" ", presetName.Skip(1)).Trim();
        if (userInput == "null" || string.IsNullOrWhiteSpace(userInput))
        {
            SetAIPreset(null);
            Autorot.Preset = null;
            Service.Log("Disabled AI autorotation preset.");
            return;
        }

        var normalizedInput = userInput.ToUpperInvariant();
        // 🔑 preset 名查找統一走 PresetDatabase.NameComparison（單一真值來源）。.Trim() 是本呼叫點的
        //    區域輸入正規化（去掉 preset 名頭尾空白），與大小寫敏感度是兩件事——保留在這裡，不提進
        //    canonical 比較器，以免回頭改動主編輯器／IPC 查重已出貨的語意（讓本來分得開的名字折在一起）。
        var preset = Autorot.Database.Presets.AllPresets
            .FirstOrDefault(p => p.Name.Trim().Equals(normalizedInput, PresetDatabase.NameComparison))
            ?? RotationModuleManager.ForceDisable;

        // 契約：查表只回資料庫裡的 preset 或 null，ForceDisable 是資料庫外的哨兵 ⇒ 參考相同即「查無此名」。
        // 行為刻意不改（仍強制停用），只補提示；名字比對是為了使用者真的輸入哨兵名字時不誤報。
        if (ReferenceEquals(preset, RotationModuleManager.ForceDisable)
            && !userInput.Equals(RotationModuleManager.ForceDisable.Name, PresetDatabase.NameComparison))
            Service.ChatGui.PrintError(string.Format(Loc.T("Could not find preset '{0}' - autorotation has been force-disabled instead."), userInput));

        Service.Log($"Console: Changed preset from '{Beh?.AIPreset?.Name ?? "<n/a>"}' to '{preset?.Name ?? "<n/a>"}'");
        SetAIPreset(preset);
    }
}
