using BossMod.Autorotation;
using Dalamud.Common;
using Dalamud.Game;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;

namespace BossMod;

public sealed class Plugin : IDalamudPlugin
{
    public string Name => "BossMod Reborn";

    private readonly ICommandManager CommandManager;

    private readonly RotationDatabase _rotationDB;
    private readonly WorldState _ws;
    private readonly AIHints _hints;
    private readonly BossModuleManager _bossmod;
    private readonly ZoneModuleManager _zonemod;
    private readonly AIHintsBuilder _hintsBuilder;
    private readonly MovementOverride _movementOverride;
    private readonly ActionManagerEx _amex;
    private readonly WorldStateGameSync _wsSync;
    // 載入時全部遊戲函式都掛上時是 null（正常情況）。
    private readonly DegradedLoadNotice? _degradedNotice;
    private readonly RotationModuleManager _rotation;
    private readonly AI.AIManager _ai;
    private readonly AI.Broadcast _broadcast;
    private readonly AI.SquadronCommander _squadron;
    private readonly IPCProvider _ipc;
    private readonly DTRProvider _dtr;
    // 「不需掛 preset 的方位提示」的遲滯狀態。與 GoToPositional 模組各持一份、互不干擾。
    private readonly Autorotation.MiscAI.AutoPositional.Hysteresis _positionalHintAuto = new();
    private readonly AI.MovementJitterLog _jitterLog = new();
    // 「不需掛 preset 的預測減傷」用的模組實例與它的預設策略值,見 UpdatePredictiveMitigationWithoutPreset。
    // 🔴 實例綁在某一個 Actor 上(RotationModule.Player 是 readonly),所以玩家換人就要重建 —— 不是每幀 new。
    private Autorotation.MiscAI.PredictiveMitigation? _predictiveMitAuto;
    private Autorotation.StrategyValues? _predictiveMitAutoStrategy;
    private TimeSpan _prevUpdateTime;
    private DateTime _throttleJump;
    private DateTime _throttleInteract;

    // 多開解鎖:目前實際「已經解鎖過了嗎」,用來只在翻轉時動作(見建構式)
    private readonly ConfigListener<MiscConfig> _multibox;
    private bool _multiboxUnlocked;

    // 設定存檔去抖動與失敗重試(見 ConfigSaveScheduler)
    private readonly FileInfo _configFile;
    private readonly ConfigSaveScheduler _configSave;

    // windows
    private readonly ConfigUI _configUI; // TODO: should be a proper window!
    private readonly BossModuleMainWindow _wndBossmod;
    private readonly BossModuleHintsWindow _wndBossmodHints;
    private readonly ZoneModuleWindow _wndZone;
    private readonly ReplayManagementWindow _wndReplay;
    private readonly UIRotationWindow _wndRotation;
    private readonly MainDebugWindow _wndDebug;
    private readonly ConfigChangelogWindow _wndChangelog;
    private readonly RotationSolverRebornModule _rsr;

    public unsafe Plugin(IDalamudPluginInterface dalamud, ICommandManager commandManager, ISigScanner sigScanner, IDataManager dataManager)
    {
        if (!dalamud.ConfigDirectory.Exists)
            dalamud.ConfigDirectory.Create();
        var dalamudRoot = dalamud.GetType().Assembly.
                GetType("Dalamud.Service`1", true)!.MakeGenericType(dalamud.GetType().Assembly.GetType("Dalamud.Dalamud", true)!).
                GetMethod("Get")!.Invoke(null, BindingFlags.Default, null, [], null);
        var dalamudStartInfo = dalamudRoot?.GetType().GetProperty("StartInfo", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(dalamudRoot) as DalamudStartInfo;
        var gameVersion = dalamudStartInfo?.GameVersion?.ToString() ?? "unknown";
#if CUSTOMCS
        // 🔴 只有自帶 CS 副本(CustomCS=true)時才由我們初始化 Resolver。
        // 預設吃 Dalamud/lib 那份 FFXIVClientStructs.dll,Dalamud 本體在載入外掛之前
        // 就已經 Setup + Resolve 過同一個單例了;在這裡再跑一次等於對「已解析的單例」
        // 重跑解析,不是無害的重入。
        InteropGenerator.Runtime.Resolver.GetInstance.Setup(sigScanner.SearchBase, gameVersion, new(dalamud.ConfigDirectory.FullName + "/cs.json"));
        FFXIVClientStructs.Interop.Generated.Addresses.Register();
        InteropGenerator.Runtime.Resolver.GetInstance.Resolve();
#endif

        dalamud.Create<Service>();
        // 要在任何 hook 掛上之前：推導／驗證 CS 沒有的原生版面，對不上就擲例外＝插件載入失敗。
        NativeLayoutGate.Resolve();
        Loc.Load("tw");
        HintText.Load("tw");
        Service.LogHandlerDebug = msg => Service.Logger.Debug(msg);
        Service.LogHandlerVerbose = msg => Service.Logger.Verbose(msg);
        Service.LuminaGameData = dataManager.GameData;
        Service.WindowSystem = new("bmr");
        //Service.Device = pluginInterface.UiBuilder.Device;
        Service.Condition.ConditionChange += OnConditionChanged;
        Camera.Instance = new();

        // 「設定檔在載入之前存不存在」必須在 LoadFromFile 之前問,而且要立刻存成 bool
        // (FileInfo.Exists 第一次讀之後就快取住了)。ConfigChangelogWindow 靠它分辨
        // 「全新安裝」與「既有使用者第一次升上來」——這兩者的設定檔裡都沒有 LastSeenVersion。
        var hadExistingConfig = dalamud.ConfigFile.Exists;
        Service.Config.Initialize();
        Service.Config.LoadFromFile(dalamud.ConfigFile);
        _configFile = dalamud.ConfigFile;
        _configSave = new(() => Service.Config.TrySaveToFile(_configFile));
        Service.Config.Modified.Subscribe(RequestConfigSave);

        // 🔴 多開解鎖刻意放在設定載入「之後」才跑:更早的時間點設定還讀不到,掛不上開關。它做的是關掉本行程的單一實例互斥鎖
        //    (handle 一關就是整個遊戲行程活著的期間都有效),晚幾行執行對結果沒有任何差別。
        // 📌 預設關,而且只在「翻轉成開」時才動作、才印診斷。
        _multibox = Service.Config.GetAndSubscribe<MiscConfig>(cfg =>
        {
            if (cfg.UnlockMultibox == _multiboxUnlocked)
                return;
            _multiboxUnlocked = cfg.UnlockMultibox;
            if (_multiboxUnlocked)
            {
                Service.Logger.Information("[Multibox] 多開解鎖已開啟:開始列舉本行程的控制代碼,關閉遊戲的單一實例互斥鎖(名稱以 _ffxiv_game0 結尾)。");
                MultiboxUnlock.Exec();
            }
            else
            {
                Service.Logger.Information("[Multibox] 多開解鎖已關閉:這一刻起不再做任何事。已經被關掉的互斥鎖控制代碼要重開遊戲才會回來。");
            }
        });

        CommandManager = commandManager;
        CommandManager.AddHandler("/bmr", new CommandInfo(OnCommand) { HelpMessage = "Show boss mod settings UI" });

        ActionDefinitions.Instance.UnlockCheck = QuestUnlocked; // ensure action definitions are initialized and set unlock check functor (we don't really store the quest progress in clientstate, for now at least)

        // 🔴 Framework.Instance() 是 [StaticAddress(…, isPointer: true)]，回傳全域指標槽的**內容**，合法可為 null。
        // 這裡是外掛建構子（載入路徑）：qpf 是世界狀態所有時間戳的**除數**，沒有中性值可退（退 0 會讓每個時間戳變成 Infinity／NaN）
        // ⇒ 擲明確的受管理例外，Dalamud 記成「外掛載入失敗」並顯示原因，遊戲照常跑。
        var framework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance();
        if (framework == null)
            throw new InvalidOperationException("Client::System::Framework::Framework 尚未建立，無法取得效能計數器頻率，BossModReborn 無法初始化。");
        var qpf = (ulong)framework->PerformanceCounterFrequency;
        _rotationDB = new(new(dalamud.ConfigDirectory.FullName + "/autorot"), new(dalamud.AssemblyLocation.DirectoryName! + "/DefaultRotationPresets.json"));
        _ws = new(qpf, gameVersion);
        WorldState.Live = _ws;
        _rsr = new(dalamud);
        _hints = new();
        _bossmod = new(_ws);
        _zonemod = new(_ws);
        _hintsBuilder = new(_ws, _bossmod, _zonemod, _rsr);
        _movementOverride = new(dalamud);
        _amex = new(_ws, _hints, _movementOverride);
        _wsSync = new(_ws, _amex);
        _degradedNotice = DegradedLoadNotice.Create(_wsSync.DegradedFeatures);
        _rotation = new(_rotationDB, _bossmod, _hints);
        _ai = new(_rotation, _amex, _movementOverride);
        _broadcast = new();
        var aiConfig = Service.Config.Get<AI.AIConfig>();
        _squadron = new(_ws, _bossmod, _hints, AI.SquadronCommander.ReadNativeGate, target => _amex.UseSquadronCommand(AI.SquadronCommander.CommandEngage, target),
            msg => Service.Logger.Information(msg), () => aiConfig.SquadronCommands && !ExternalZoneYield.Effective, () => Service.Framework.IsInFrameworkUpdateThread);
        _ipc = new(_bossmod, _hints, _rotation, _amex, _movementOverride, _ai);
        _dtr = new(_rotation, _ai, () => OpenConfigUI());
        _wndBossmod = new(_bossmod, _zonemod, _hints, _hintsBuilder, () => OpenConfigUI());
        _wndBossmodHints = new(_bossmod, _zonemod, () => OpenConfigUI());
        _wndZone = new(_zonemod);
        var config = Service.Config.Get<ReplayManagementConfig>();
        var replayDir = string.IsNullOrEmpty(config.ReplayFolder) ? dalamud.ConfigDirectory.FullName + "/replays" : config.ReplayFolder;
        _wndReplay = new ReplayManagementWindow(_ws, _bossmod, _rotationDB, new DirectoryInfo(replayDir));
        _configUI = new(Service.Config, _ws, new DirectoryInfo(replayDir), _rotationDB);
        config.Modified.ExecuteAndSubscribe(() => _wndReplay.UpdateLogDirectory());
        _wndRotation = new(_rotation, _amex, () => OpenConfigUI("Autorotation presets"));
        _wndDebug = new(_ws, _rotation, _zonemod, _amex, _movementOverride, _hintsBuilder, dalamud);
        // 版本升級後第一次載入時自己開起來;沒有可列的內容就整個不開(見 ConfigChangelogWindow 建構式)
        _wndChangelog = new(hadExistingConfig);

        dalamud.UiBuilder.DisableAutomaticUiHide = true;
        UpdateRadarFontRatio();
        dalamud.UiBuilder.DefaultFontChanged += UpdateRadarFontRatio;
        dalamud.UiBuilder.Draw += DrawUI;
        dalamud.UiBuilder.OpenMainUi += () => OpenConfigUI();
        dalamud.UiBuilder.OpenConfigUi += () => OpenConfigUI();
    }

    public void Dispose()
    {
        // 逐一隔離每一步拆除:任何一步擲出受管理例外時只記一行,然後繼續下一步(後面還有解除原生 hook、退訂 Condition 事件、交回 vnavmesh 的移動租約、沖設定存檔)。
        // Dispose 只要擲一次例外,Dalamud 就把外掛標成 UnloadError,此後這個遊戲行程裡就再也不能卸載/重載它;
        // 而 loader 照樣會被釋放 —— 沒解除的 hook 就留在原生碼上指向已卸載的組件。
        // 這**不是** AccessViolationException 的防護,處理的只有受管理例外。
        // 🔴 順序不要重排 —— 後面的子系統可能還在讀前面的狀態。
        SafeTeardown("Condition.ConditionChange", () => { Service.Condition.ConditionChange -= OnConditionChanged; });
        SafeTeardown("UiBuilder.DefaultFontChanged", () => { Service.PluginInterface.UiBuilder.DefaultFontChanged -= UpdateRadarFontRatio; });
        SafeTeardown("_multibox", () => _multibox.Dispose());
        SafeTeardown("_wndChangelog", () => _wndChangelog.Dispose());
        SafeTeardown("_wndDebug", () => _wndDebug.Dispose());
        SafeTeardown("_wndRotation", () => _wndRotation.Dispose());
        SafeTeardown("_wndReplay", () => _wndReplay.Dispose());
        SafeTeardown("_wndZone", () => _wndZone.Dispose());
        SafeTeardown("_wndBossmodHints", () => _wndBossmodHints.Dispose());
        SafeTeardown("_wndBossmod", () => _wndBossmod.Dispose());
        SafeTeardown("_configUI", () => _configUI.Dispose());
        SafeTeardown("_dtr", () => _dtr.Dispose());
        SafeTeardown("_ipc", () => _ipc.Dispose());
        SafeTeardown("_ai", () => _ai.Dispose());
        SafeTeardown("_rotation", () => _rotation.Dispose());
        SafeTeardown("_degradedNotice", () => _degradedNotice?.Dispose());
        SafeTeardown("_wsSync", () => _wsSync.Dispose());
        SafeTeardown("_amex", () => _amex.Dispose());
        SafeTeardown("_movementOverride", () => _movementOverride.Dispose());
        SafeTeardown("_hintsBuilder", () => _hintsBuilder.Dispose());
        SafeTeardown("_zonemod", () => _zonemod.Dispose());
        SafeTeardown("_bossmod", () => _bossmod.Dispose());
        SafeTeardown("ActionDefinitions.Instance", () => ActionDefinitions.Instance.Dispose());
        SafeTeardown("CommandManager /bmr", () => CommandManager.RemoveHandler("/bmr"));
        SafeTeardown("FlushPendingPresetSave", () => _rotationDB.Presets.FlushPendingSave(TimeSpan.FromSeconds(2))); // UI／IPC／循環都已拆完，不會再有新的預設存檔
        SafeTeardown("WorldState.Live", () => { if (WorldState.Live == _ws) WorldState.Live = null; });
        SafeTeardown("FlushPendingConfigSave", FlushPendingConfigSave); // 放在最後,連拆除過程中(例如回放清單)產生的改動也一併寫出去
        // 刻意不在卸載時強制 GC:Dalamud 此刻還握著本外掛實例,回收不到本外掛自己的物件圖,本外掛也沒有要靠 finalizer 才放開的資源;
        // 而這裡跑在框架執行緒上,兩次阻塞式 full GC 會讓遊戲整個停住。
    }

    // DefaultFontSpec is unscaled px (global scale is applied separately); a bad value falls back to the stock size.
    private static void UpdateRadarFontRatio()
    {
        var px = Service.PluginInterface.UiBuilder.DefaultFontSpec.SizePx;
        MiniArena.DefaultFontSizeRatio = float.IsFinite(px) && px > 0 ? px / MiniArena.StockDefaultFontSizePx : 1f;
    }

    // 拆除用的逐步隔離:一步失敗就記一行並繼續下一步,絕不讓例外傳出 Dispose。
    // 🔴 只對受管理例外有效 —— AccessViolationException 是 corrupted-state exception,
    //    catch(Exception) 攔不到,不要把這個 helper 當成原生層的防護。
    // 診斷寫 Error:拆除失敗是真的故障,而且要能在使用者那份幾十萬行 Debug 的 log 裡看得見。
    private static void SafeTeardown(string what, Action step)
    {
        try
        {
            step();
        }
        catch (Exception e)
        {
            try
            {
                Service.Logger.Error(e, $"[Dispose] 拆除「{what}」時擲出例外，已略過這一步、繼續釋放其餘子系統。");
            }
            catch
            {
                // 連寫 log 都失敗時也不能中斷拆除 —— 這裡已經沒有別的地方可以回報了。
            }
        }
    }

    // 設定 UI 的 DragFloat/DragInt/ColorEdit 在「拖曳期間每一幀」都會觸發 Modified ⇒ 去抖動後才寫(見 ConfigSaveScheduler)
    private void RequestConfigSave() => _configSave.Request(DateTime.UtcNow);

    // 每幀檢查一次:待寫入的改動安靜夠久了就真的存檔,且同一時間只允許一個存檔在跑
    private void UpdatePendingConfigSave() => _configSave.Update(DateTime.UtcNow);

    // 卸載外掛/關遊戲時同步沖掉待寫入的改動(含上次失敗沒補上的),避免使用者最後一次調整遺失
    private void FlushPendingConfigSave() => _configSave.Flush(TimeSpan.FromSeconds(5d));

    private void OnCommand(string cmd, string args)
    {
        Service.Log($"OnCommand: {cmd} {args}");
        var split = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (split.Length == 0)
        {
            OpenConfigUI();
            return;
        }

        switch (split[0].ToUpperInvariant())
        {
            case "D":
                _wndDebug.IsOpen = true;
                _wndDebug.BringToFront();
                break;
            case "CFG":
                var output = Service.Config.ConsoleCommand(new ArraySegment<string>(split, 1, split.Length - 1));
                _ai.NoteState(AI.AIManager.SrcCommandCfg);
                foreach (var msg in output)
                    Service.ChatGui.Print(msg);
                break;
            case "GC":
                GarbageCollection();
                break;
            case "R":
                HandleReplayCommand(split);
                break;
            case "AR":
                ParseAutorotationCommands(split);
                break;
            case "RESETCOLORS":
                ResetColors();
                break;
            case "RESTOREROTATION":
                ToggleRestoreRotation();
                break;
            case "TOGGLEANTICHEAT":
                ToggleAnticheat();
                break;
            case "RADAR":
                ToggleRadar(split);
                break;
        }
    }

    private bool HandleReplayCommand(string[] messageData)
    {
        if (messageData.Length == 1)
            _wndReplay.SetVisible(!_wndReplay.IsOpen);
        else
        {
            switch (messageData[1].ToUpperInvariant())
            {
                case "ON":
                    _wndReplay.StartRecording("");
                    break;
                case "OFF":
                    _wndReplay.StopRecording();
                    break;
                default:
                    Service.ChatGui.Print($"[BMR] Unknown replay command: {messageData[1]}");
                    break;
            }
        }
        return false;
    }

    private static void ResetColors()
    {
        var defaultConfig = ColorConfig.DefaultConfig;
        var currentConfig = Service.Config.Get<ColorConfig>();
        var fields = typeof(ColorConfig).GetFields(BindingFlags.Public | BindingFlags.Instance);

        for (var i = 0; i < fields.Length; ++i)
        {
            ref var field = ref fields[i];
            var value = field.GetValue(defaultConfig);
            if (value is Color or Color[])
                field.SetValue(currentConfig, value);
        }

        currentConfig.Modified.Fire();
        Service.Log("Colors have been reset to default values.");
    }

    private static bool ToggleAnticheat()
    {
        var config = Service.Config.Get<ActionTweaksConfig>();
        config.ActivateAnticheat = !config.ActivateAnticheat;
        config.Modified.Fire();
        Service.Log($"The animation lock anticheat is now {(config.ActivateAnticheat ? "enabled" : "disabled")}");
        return true;
    }

    private static bool ToggleRestoreRotation()
    {
        var config = Service.Config.Get<ActionTweaksConfig>();
        config.RestoreRotation = !config.RestoreRotation;
        config.Modified.Fire();
        Service.Log($"Restore character orientation after action use is now {(config.RestoreRotation ? "enabled" : "disabled")}");
        return true;
    }

    private const string ConfigWindowName = "BossModReborn";

    private void OpenConfigUI(string showTab = "")
    {
        // ⚠️ 不能只 new 一個 UISimpleWindow 當成「開關」：UIWindow 的建構式在同名視窗
        // 已存在時只會做 IsOpen = true 與 BringToFront()（見 UIWindow.cs 的 detached 分支），
        // 永遠不會關閉，所以 DTR 右鍵按第二次沒有任何反應。這裡自己找既有視窗來開關。
        var existing = Service.WindowSystem?.Windows.FirstOrDefault(w => w.WindowName == ConfigWindowName);
        if (existing != null)
        {
            existing.IsOpen = !existing.IsOpen;
            if (existing.IsOpen)
            {
                _configUI.ShowTab(showTab);
                existing.BringToFront();
            }
            return;
        }

        _configUI.ShowTab(showTab);
        _ = new UISimpleWindow(ConfigWindowName, _configUI.Draw, true, new(300, 300));
    }

    // DrawUI 逐步隔離：任何一步擲出受管理例外只跳過那一步，同一幀後面的照常跑（節流記一行 Error）。
    // 不隔離的話 Dalamud 只會每幀噴一行 Error、後面的技能佇列／AI／疊加層整段不執行，看起來像半死不活。
    private void DrawUI()
    {
        var tsStart = DateTime.Now;
        // 分段計時（卡頓診斷）見 DrawStepTimer；BeginFrame 的段名會立刻被第一步的 Next 換掉。
        DrawStepTimer.BeginFrame("DrawUI");

        // 要在所有輸出點之前：它們這一幀讀的都是這裡發布的快照。
        DrawStep("ExternalZoneYield.UpdateFrame", static p => p.UpdateExternalZoneYield());
        // 失敗退回 false＝照常移動與閃避。
        var externalHold = DrawStep("ExternalMovementHold.UpdateFrame", static p => p.UpdateExternalMovementHold());
        // 要在循環模組與 AI 之前：它們這一幀加目標區時讀的是這裡選出的租約。
        _externalHoldThisFrame = externalHold;
        DrawStep("ExternalApproachRequest.UpdateFrame", static p => ExternalApproachRequest.UpdateFrame(Environment.TickCount64, AI.AIManager.Instance?.Beh != null && !ExternalZoneYield.Effective,
            Service.Config.Get<AI.AIConfig>().ExternalApproachRequests, p._externalHoldThisFrame, static s => Service.Logger.Information(s)));
        // 每幀在這裡拍一次「暫停自動移動」鍵的快照;MovementOverride 的移動 detour 只讀這份快照(理由見 MovementOverride.AutoMovementPaused)。
        DrawStepTimer.Next("MovementOverride.UpdateAutoMovementPause");
        try
        {
            _movementOverride.UpdateAutoMovementPause(_ws.CurrentTime, externalHold);
        }
        catch (Exception ex)
        {
            LogDrawStepFailure("MovementOverride.UpdateAutoMovementPause", ex);
        }
        // 失敗退回 false＝沒有移動意圖：AIHintsBuilder 只是少壓一次 MaxCastTime，不會多下任何指令。
        var moveImminent = DrawStep("MovementOverride.IsMoveRequested/IsForceUnblocked",
            static p => p._movementOverride.IsMoveRequested() && (!ActionManagerEx.Config.PreventMovingWhileCasting || p._movementOverride.IsForceUnblocked()));

        DrawStep("DTRProvider.Update", static p => p._dtr.Update());
        DrawStep("Camera.Update", static _ => Camera.Instance?.Update());
        DrawStep("WorldStateGameSync.Update", static p => p._wsSync.Update(p._prevUpdateTime));
        // 失敗時沿用上一幀的判斷（換區那一幀才會查表）。
        DrawStep("MovementOverride.UpdatePvPZone", static p => p._movementOverride.UpdatePvPZone(p._ws.CurrentZone));
        DrawStep("DegradedLoadNotice.Update", static p => p._degradedNotice?.Update());
        DrawStep("BossModuleManager.Update", static p => p._bossmod.Update());
        DrawStep("ZoneModule.Update", static p => p._zonemod.ActiveModule?.Update());

        // _hints 是下面每一步共用的資料。失敗時只填到一半＝會拿半套危險區下真的走位與技能決策 ⇒ 清空，
        // 讓這一幀變成「完全沒有意見」（疊加層這一幀也不畫，刻意的）。
        DrawStepTimer.Next("AIHintsBuilder.Update");
        try
        {
            _hintsBuilder.Update(_hints, PartyState.PlayerSlot, moveImminent);
        }
        catch (Exception ex)
        {
            LogDrawStepFailure("AIHintsBuilder.Update", ex);
            DrawStep("AIHints.Clear(退回保守值)", static p => p._hints.Clear());
        }
        // 讓位中清兩次：這裡清模組與區域寫的（免得循環拿 ForcedTarget 當目標），AI 之後再清循環模組與 AI 寫的。
        if (ExternalZoneYield.Effective)
            _hints.ClearControl();
        // 位移攔截的快照要對上剛建好的這一份危險區。失敗時不退回：沿用上一幀的快照繼續攔（fail-closed），
        // 多攔的下一幀就放行；清掉快照才危險。
        DrawStep("ActionManagerEx.UpdateDashIntercept", static p => p._amex.UpdateDashIntercept(p._movementOverride.IsForceUnblocked()));
        DrawStep("ActionManagerEx.QueueManualActions", static p => p._amex.QueueManualActions());
        DrawStep("RotationModuleManager.Update", static p => p._rotation.Update(p._amex.AnimationLockDelayEstimate, p._movementOverride.IsMoving()));
        // 順序不可動：在 _hintsBuilder.Update 之後（它會清 _hints）、WindowSystem.Draw 之前（疊加層要讀到這一幀的值）、
        // _rotation.Update 之後（循環自己給了方位建議就讓給它）。
        DrawStep("UpdatePositionalHintDisplay", static p => p.UpdatePositionalHintDisplay());
        // 同上，另外必須在 FinishActionGather 之前：它推進 Hints.ActionsToExecute 的技能由那一步消費。
        DrawStep("UpdatePredictiveMitigationWithoutPreset", static p => p.UpdatePredictiveMitigationWithoutPreset());
        DrawStep("AIManager.Update", static p => p._ai.Update());
        if (ExternalZoneYield.Effective)
            _hints.ClearControl();
        DrawStep("Broadcast.Update", static p => p._broadcast.Update());
        // 第一行就清 AutoQueue，中途失敗＝這一幀不送技能。
        DrawStep("ActionManagerEx.FinishActionGather", static p => p._amex.FinishActionGather());

        // 失敗退回 false＝視窗照畫；退回 true 會把全部視窗靜默關掉，看起來像插件掛了。
        var uiHidden = DrawStep("GameUiHidden/Condition", static _ => Service.GameGui.GameUiHidden || Service.Condition[ConditionFlag.OccupiedInCutSceneEvent] || Service.Condition[ConditionFlag.WatchingCutscene78] || Service.Condition[ConditionFlag.WatchingCutscene]);
        if (!uiHidden)
        {
            // 唯一刻意不隔離的一步：視窗內容擲例外時 Dalamud 會顯示錯誤面板並自動重試；在這裡接住則會讓後面的
            // ImGui 指令接在不平衡的 ID／視窗堆疊上。
            DrawStepTimer.Next("WindowSystem.Draw");
            Service.WindowSystem?.Draw();
            DrawStep("ActionManagerEx.DrawSlidecastMarker", static p => p._amex.DrawSlidecastMarker()); // overlay anchored to the game's cast bar, so it has to follow the same hidden-UI rule as the rest of the HUD
        }

        DrawStep("ExecuteHints", static p => p.ExecuteHints());
        // 分隊號令：讀這一幀剛建好的 _hints。
        DrawStep("SquadronCommander.Update", static p => p._squadron.Update());
        DrawStep("MovementJitterLog", static p => p.UpdateMovementJitterLog());
        DrawStep("Camera.DrawWorldPrimitives", static _ => Camera.Instance?.DrawWorldPrimitives());
        // 設定存檔的去抖動寫入器：前面任何一步每幀失敗時也一定要輪得到，否則剛改的設定不落地。
        DrawStep("UpdatePendingConfigSave", static p => p.UpdatePendingConfigSave());
        DrawStepTimer.EndFrame();
        _prevUpdateTime = DateTime.Now - tsStart;
    }

    // step 一律寫 static lambda：捕捉變數會每幀配置委派。
    private void DrawStep(string name, Action<Plugin> step)
    {
        DrawStepTimer.Next(name);
        try
        {
            step(this);
        }
        catch (Exception ex)
        {
            LogDrawStepFailure(name, ex);
        }
    }

    // 失敗回 false；呼叫端要確認 false 是那一步的保守值。
    private bool DrawStep(string name, Func<Plugin, bool> step)
    {
        DrawStepTimer.Next(name);
        try
        {
            return step(this);
        }
        catch (Exception ex)
        {
            LogDrawStepFailure(name, ex);
            return false;
        }
    }

    // 同一步的失敗最快每 10 秒記一則。只有繪製執行緒會碰；鍵是上面寫死的步驟名，不會長大。
    private static readonly Dictionary<string, DateTime> _drawStepLastLog = [];
    private static readonly TimeSpan DrawStepLogThrottle = TimeSpan.FromSeconds(10d);

    // 時間軸用牆鐘而不是 World.CurrentTime：後者在回放視窗會跳來跳去。
    // 最外層的 catch 不可拿掉：例外從呼叫端的 catch 區塊飛出去就等於沒隔離。
    private static void LogDrawStepFailure(string step, Exception ex)
    {
        try
        {
            var now = DateTime.UtcNow;
            if (_drawStepLastLog.TryGetValue(step, out var last) && now - last < DrawStepLogThrottle)
                return;
            _drawStepLastLog[step] = now;
            Service.Logger.Error(ex, $"[Draw] 「{step}」擲出例外,這一幀只跳過它一步,DrawUI 後面的處理照常執行。相同的失敗最多每 {DrawStepLogThrottle.TotalSeconds:f0} 秒記一次。");
        }
        catch
        {
        }
    }

    /// <summary>
    /// 不需啟用 preset 也能顯示的方位提示。**純顯示**,寫的是 <see cref="AIHints.PositionalHintDisplayOnly"/>。
    /// </summary>
    /// <remarks>
    /// 🔴 這裡**絕不**寫 <see cref="AIHints.RecommendedPositional"/>:
    /// <c>AI.AIBehaviour.SelectPrimaryTarget</c> 會把那個欄位讀去設 <c>Targeting.PreferredPosition</c>,
    /// 也就是「AI 請繞到目標側背」。使用者要的是看得到提示,不是角色自己跑起來 ——
    /// 顯示與走位在這裡必須維持解耦,所以另立了一個沒有任何 AI 消費端的欄位。
    /// <para>
    /// 目標一律沿用玩家當前的硬目標,**不自己選怪**(選怪是行為不是顯示)。
    /// 推不出方位就什麼都不寫,那一幀維持 <c>default</c> ⇒ 疊加層不畫。
    /// </para>
    /// </remarks>
    private void UpdatePositionalHintDisplay()
    {
        var config = Autorotation.RotationModuleManager.Config;
        // 🔴 旗標先判:關閉時連一次推導都不跑。這就是「預設 false ＝ 對既有使用者零開銷」的來源。
        //    也一併看 ShowPositionals —— 疊加層總開關關著的話算了也沒人畫。
        if (!config.ShowPositionalsWithoutPreset || !config.ShowPositionals)
            return;

        // 循環模組自己已經給了方位建議(使用者有掛提供方位的 preset)就整段讓開:
        // 既有使用者看到的東西逐位元組不變,兩邊也不會互相打架。
        if (_hints.RecommendedPositional.Target != null)
        {
            _positionalHintAuto.Reset();
            return;
        }

        var player = _rotation.Player;
        // 戰鬥外不畫:方位推導看的是連段/量表,不在戰鬥時那些值多半是殘留的,畫出來只會誤導。
        if (player == null || !player.InCombat)
        {
            _positionalHintAuto.Reset();
            return;
        }

        // 真北期間所有方位需求自動滿足,再畫錐純粹是噪音
        if (player.FindStatus((uint)ClassShared.SID.TrueNorth) != null)
        {
            _positionalHintAuto.Reset();
            return;
        }

        var target = _rotation.WorldState.Actors.Find(player.TargetID);
        // Omnidirectional(無方位判定的敵人)無條件過濾 —— 與 UIRotationWindow.DrawPositional 同一條規則
        if (target == null || target.IsAlly || target.IsDeadOrDestroyed || !target.IsTargetable || target.Omnidirectional)
        {
            _positionalHintAuto.Reset();
            return;
        }

        var positional = _positionalHintAuto.Update(_rotation.WorldState, player, _hints, target);
        if (positional is not (Positional.Flank or Positional.Rear))
            return; // 判不出來 ⇒ 這一幀什麼都不寫

        // correct 的算式與 GoToPositional.Execute 逐字相同(那裡抄自 Basexan.UpdatePositionals)
        var toPlayer = (player.Position - target.Position).Normalized();
        var facing = target.Rotation.ToDirection();
        var correct = positional == Positional.Flank
            ? MathF.Abs(facing.Dot(toPlayer)) < 0.7071067f
            : facing.Dot(toPlayer) < -0.7071068f;

        // Imminent 固定 true,與 GoToPositional 寫 RecommendedPositional 時的做法一致
        //(我們沒有循環規劃,無從得知方位技「還有幾個 GCD」)。
        _hints.PositionalHintDisplayOnly = (target, positional, true, correct);
    }

    /// <summary>
    /// 不需掛 preset 也執行 <see cref="Autorotation.MiscAI.PredictiveMitigation"/>。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 <b>這一條會真的按技能</b>（模組往 <c>Hints.ActionsToExecute</c> 推減傷，
    /// 而 <c>_amex.FinishActionGather()</c> 每幀無條件消費那個佇列、不看 AI 的 ForbidActions）。
    /// 所以預設 false，UI 標籤本身就寫明會按技能，細節放 tooltip。
    /// </para>
    /// <para>
    /// <b>為什麼需要這個</b>：那個模組是「BMR 只按減傷、輸出交給外部循環外掛」的完成品，
    /// 但它只在掛了 preset 時才會被 <c>RotationModuleManager</c> 執行，而 preset 不持久化 ——
    /// 實務上等於整份程式碼在休眠。這裡把它接到與方位提示同一條「無 preset」路徑上。
    /// </para>
    /// <para>
    /// 🔑 直接用模組公開的 <c>Execute</c> 進入點，配上「模組自己宣告的預設策略值」，
    /// 所以掛 preset 的那條路徑與這條跑的是同一份邏輯。
    /// </para>
    /// <para>
    /// ⚠️ 掛著 preset 或有計畫在跑時整段讓開，由原本的 <c>RotationModuleManager</c> 路徑負責 ——
    /// 否則同一幀會有兩個地方推同一批減傷。強制停用（<c>ForceDisable</c>）也是 <c>Preset != null</c>，
    /// 所以一併被這條擋掉，符合「強制停用就該全部停」的直覺。
    /// </para>
    /// </remarks>
    private void UpdatePredictiveMitigationWithoutPreset()
    {
        // 🔴 旗標先判:關閉時連查詢都不做。這就是「預設 false ＝ 對既有使用者零開銷」的來源。
        if (!Autorotation.RotationModuleManager.Config.RunPredictiveMitigationWithoutPreset)
        {
            _predictiveMitAuto = null;
            _predictiveMitAutoStrategy = null;
            return;
        }

        // 掛了 preset／有計畫在跑 ⇒ 讓給 RotationModuleManager，避免同一幀推兩次。
        if (_rotation.Preset != null || _rotation.Planner?.Plan != null)
            return;

        var player = _rotation.Player;
        if (player == null)
        {
            _predictiveMitAuto = null;
            return;
        }

        // RotationModule.Player 是 readonly 且綁定建構當下那個 Actor 物件，
        // 所以玩家換人（換區、重登、換角）時必須重建，不能沿用舊實例。
        if (_predictiveMitAuto == null || _predictiveMitAuto.Player != player)
        {
            if (!Autorotation.RotationModuleRegistry.Modules.TryGetValue(typeof(Autorotation.MiscAI.PredictiveMitigation), out var entry))
                return; // 模組沒註冊成功（理論上不會發生）⇒ 什麼都不做，不擲例外
            _predictiveMitAuto = new(_rotation, player);
            // 策略值＝模組自己宣告的預設：StrategyValues 的每一格是 StrategyConfig.CreateEmpty()，
            // 也就是軌道的第 0 個選項與 DefineFloat 的 defaultValue（RaidwideLead 5s／TankbusterLead 4s／
            // EmergencyHP 30%／UnknownSchool=Skip）。與使用者在 preset 裡「沒動過任何一條軌」拿到的完全相同。
            _predictiveMitAutoStrategy = new(entry.Definition.Configs);
        }

        // 目標解析與 RotationModuleManager.Update 裡那一行逐字相同。
        var target = _hints.ForcedTarget ?? _rotation.WorldState.Actors.Find(player.TargetID);
        _predictiveMitAuto.Execute(_predictiveMitAutoStrategy!.Value, target, _amex.AnimationLockDelayEstimate, _movementOverride.IsMoving());
    }

    private unsafe bool QuestUnlocked(uint link)
    {
        // see ActionManager.IsActionUnlocked
        var gameMain = FFXIVClientStructs.FFXIV.Client.Game.GameMain.Instance();
        return link == 0
            || Service.LuminaRow<Lumina.Excel.Sheets.TerritoryType>(gameMain->CurrentTerritoryTypeId)?.TerritoryIntendedUse.RowId == 31 // deep dungeons check is hardcoded in game
            || FFXIVClientStructs.FFXIV.Client.Game.UI.UIState.Instance()->IsUnlockLinkUnlockedOrQuestCompleted(link);
    }

    // nameplates stop rendering past 50y, so selecting something farther gives the player an invisible target;
    // only the game-side target write is skipped, ForcedTarget itself is left for rotations
    internal static bool ForcedTargetWithinNameplateRange(Actor? player, Actor target)
        => player != null && (player.PosRot.XYZ() - target.PosRot.XYZ()).LengthSquared() < 2500f;

    private unsafe void ExecuteHints()
    {
        _movementOverride.DesiredDirection = _hints.ForcedMovement;
        _movementOverride.MisdirectionThreshold = _hints.MisdirectionThreshold;
        _movementOverride.DesiredSpinDirection = _hints.SpinDirection;
        // update forced target, if needed (TODO: move outside maybe?)
        if (_hints.ForcedTarget != null && _hints.ForcedTarget.IsTargetable)
        {
            var obj = _hints.ForcedTarget.SpawnIndex >= 0 ? FFXIVClientStructs.FFXIV.Client.Game.Object.GameObjectManager.Instance()->Objects.IndexSorted[_hints.ForcedTarget.SpawnIndex].Value : null;
            if (obj != null && obj->EntityId != _hints.ForcedTarget.InstanceID)
                Service.Log($"[ExecHints] Unexpected new target: expected {_hints.ForcedTarget.InstanceID:X} at #{_hints.ForcedTarget.SpawnIndex}, but found {obj->EntityId:X}");
            if (ForcedTargetWithinNameplateRange(_ws.Party.Player(), _hints.ForcedTarget))
                FFXIVClientStructs.FFXIV.Client.Game.Control.TargetSystem.Instance()->Target = obj;
        }
        foreach (var s in _hints.StatusesToCancel)
        {
            var res = FFXIVClientStructs.FFXIV.Client.Game.StatusManager.ExecuteStatusOff(s.statusId, s.sourceId != 0 ? (uint)s.sourceId : 0xE0000000);
            Service.Log($"[ExecHints] Canceling status {s.statusId} from {s.sourceId:X} -> {res}");
        }
        if (_hints.WantJump && !_movementOverride.PvPNoAutoMove && _ws.CurrentTime > _throttleJump)
        {
            //Service.Log($"[ExecHints] Jumping...");
            FFXIVClientStructs.FFXIV.Client.Game.ActionManager.Instance()->UseAction(FFXIVClientStructs.FFXIV.Client.Game.ActionType.GeneralAction, 2);
            _throttleJump = _ws.FutureTime(0.1d);
        }

        if ((AI.AIManager.Instance?.Beh != null || Autorotation.MiscAI.NormalMovement.Instance != null) && CheckInteractRange(_ws.Party.Player(), _hints.InteractWithTarget))
        {
            // many eventobj interactions "immediately" start some cast animation (delayed by server roundtrip), and if we keep trying to move toward the target after sending the interact request, it will be canceled and force us to start over
            _movementOverride.DesiredDirection = default;

            if (_amex.EffectiveAnimationLock == 0 && _ws.CurrentTime >= _throttleInteract)
            {
                FFXIVClientStructs.FFXIV.Client.Game.Control.TargetSystem.Instance()->InteractWithObject(GetActorObject(_hints.InteractWithTarget), false);
                _throttleInteract = _ws.FutureTime(1.1d);
            }
        }
    }

    private bool _lastZoneYield;
    private string? _lastZoneYieldOwner;
    private long _zoneYieldSinceMs;

    // 每幀一次；只在翻轉或換人時寫 log。
    private void UpdateExternalZoneYield()
    {
        var now = Environment.TickCount64;
        var hadLeases = ExternalZoneYield.HasLeases;
        var active = ExternalZoneYield.UpdateFrame(now, out var owner);
        if (active != _lastZoneYield || owner != _lastZoneYieldOwner)
        {
            var held = (now - _zoneYieldSinceMs) / 1000d;
            Service.Logger.Information(active
                ? $"[讓位] {owner} 接手這個區域：BMR 讓位中，不移動、不選目標、不互動、不做衝刺閃避、不為閃避取消詠唱，深層迷宮模組停用（出招、雷達、提示照常；租約到期或對方釋放就恢復）"
                : $"[讓位] {_lastZoneYieldOwner} 的接手結束（{(hadLeases ? "租約到期" : "對方已釋放或已卸載")}，維持 {held:f1} 秒），BMR 恢復");
            if (active != _lastZoneYield)
                _zoneYieldSinceMs = now;
            _lastZoneYield = active;
            _lastZoneYieldOwner = owner;
        }
        _zonemod.SetYielded(active);
    }

    private bool _externalHoldThisFrame;
    private ExternalMovementHold.State _lastExternalHoldState;
    private string? _lastExternalHoldOwner;
    private long _externalHoldSinceMs;

    // 每幀一次；只在狀態翻轉時寫 log。沒有任何租約且上一幀也沒生效時只讀一個欄位就返回。
    private bool UpdateExternalMovementHold()
    {
        if (_lastExternalHoldState == ExternalMovementHold.State.None && !ExternalMovementHold.HasLeases)
            return false;
        var player = _ws.Party.Player();
        var hpRatio = player != null && player.HPMP.MaxHP > 0 ? player.HPRatio : float.NaN;
        var now = Environment.TickCount64;
        var state = ExternalMovementHold.UpdateFrame(now, player != null && !player.IsDead, hpRatio, out var owner);
        if (state != _lastExternalHoldState)
        {
            var prev = _lastExternalHoldState;
            var held = (now - _externalHoldSinceMs) / 1000d;
            _lastExternalHoldState = state;
            _externalHoldSinceMs = now;
            Service.Logger.Information(state switch
            {
                ExternalMovementHold.State.Active => $"[MovementOverride] {owner} 暫停 BMR 自動移動與閃避：開始（出招與減傷照常；租約到期或對方釋放就恢復，血量 {hpRatio:p0}）",
                ExternalMovementHold.State.YieldLowHp => $"[MovementOverride] {owner} 要求暫停自動移動，但血量 {hpRatio:p0} 低於對方給的門檻：照常移動與閃避",
                _ => $"[MovementOverride] {_lastExternalHoldOwner} 的暫停自動移動：結束（{(ExternalMovementHold.HasLeases ? "租約到期或角色無法行動" : "對方已釋放")}；前一狀態 {prev} 維持 {held:f1} 秒），恢復自動移動與閃避",
            });
        }
        if (owner != null)
            _lastExternalHoldOwner = owner;
        else if (state == ExternalMovementHold.State.None)
            ExternalMovementHold.PruneExpired(now);
        return state == ExternalMovementHold.State.Active;
    }

    // 只在 AI 或自動移動模組在跑時觀察；讀的是 ExecuteHints 剛寫好的最終移動輸出
    private void UpdateMovementJitterLog()
    {
        var player = _ws.Party.Player();
        if (player == null || player.IsDead || AI.AIManager.Instance?.Beh == null && Autorotation.MiscAI.NormalMovement.Instance == null)
        {
            _jitterLog.Reset(_ws.CurrentTime);
            return;
        }
        var suppressed = _movementOverride.AutoMovementPaused || _movementOverride.PvPNoAutoMove || _movementOverride.IsMoveRequested() || _movementOverride.YieldingToFollowPath;
        _jitterLog.Update(_ws.CurrentTime, player.Position, player.InCombat, _movementOverride.DesiredDirection, suppressed, AI.AIManager.Instance?.Beh?.FreezingWander ?? false);
    }

    private unsafe bool CheckInteractRange(Actor? player, Actor? target)
    {
        var playerObj = GetActorObject(player);
        var targetObj = GetActorObject(target);
        if (playerObj == null || targetObj == null)
            return false;

        // treasure chests have no client-side interact range check at all; just assume they use the standard "small" range, seems to be accurate from testing
        if (targetObj->ObjectKind is FFXIVClientStructs.FFXIV.Client.Game.Object.ObjectKind.Treasure)
            return player?.DistanceToHitbox(target) <= 2.09f;

        // 🔴 EventFramework.Instance() 是 [StaticAddress(…, isPointer: true)]，合法可為 null。
        //    fail-closed：拿不到就回 false＝「不在互動範圍內」，於是這幀不會送出互動請求
        //    （回 true 才危險：那會讓自動互動在不該互動時送封包）。
        var eventFramework = EventFramework.Instance();
        return eventFramework != null && eventFramework->CheckInteractRange(playerObj, targetObj, 1, false);
    }

    private unsafe FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject* GetActorObject(Actor? actor)
    {
        if (actor == null)
            return null;

        var obj = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObjectManager.Instance()->Objects.IndexSorted[actor.SpawnIndex].Value;
        if (obj == null || obj->GetGameObjectId() != actor.InstanceID)
            return null;

        return obj;
    }

    private void ParseAutorotationCommands(string[] cmd)
    {
        switch (cmd.Length > 1 ? cmd[1].ToUpperInvariant() : "")
        {
            case "CLEAR":
                Service.Log($"Console: clearing autorotation preset '{_rotation.Preset?.Name ?? "<n/a>"}'");
                _rotation.Preset = null;
                break;
            case "DISABLE":
                Service.Log($"Console: force-disabling from preset '{_rotation.Preset?.Name ?? "<n/a>"}'");
                _rotation.Preset = RotationModuleManager.ForceDisable;
                break;
            case "SET":
                if (cmd.Length <= 2)
                    Service.Log("Specify an autorotation preset name.");
                else
                    ParseAutorotationSetCommand([.. cmd.Skip(1)], false);
                break;
            case "TOGGLE":
                ParseAutorotationSetCommand(cmd.Length > 2 ? [.. cmd.Skip(1)] : [""], true);
                break;
            case "UI":
                _wndRotation.SetVisible(!_wndRotation.IsOpen);
                break;
        }
    }

    private void ParseAutorotationSetCommand(string[] presetName, bool toggle)
    {
        if (presetName.Length < 2)
        {
            Service.Log("No valid preset name provided.");
            return;
        }

        var userInput = string.Join(" ", presetName.Skip(1)).Trim();
        if (userInput == "null" || string.IsNullOrWhiteSpace(userInput))
        {
            _rotation.Preset = null;
            Service.Log("Disabled AI autorotation preset.");
            return;
        }
        var normalizedInput = userInput.ToUpperInvariant();
        // 🔑 preset 名查找統一走 PresetDatabase.NameComparison（單一真值來源）。.Trim() 是本呼叫點的
        //    區域輸入正規化，與大小寫敏感度是兩件事——保留在這裡，不提進 canonical 比較器。
        var preset = _rotation.Database.Presets.AllPresets
            .FirstOrDefault(p => p.Name.Trim().Equals(normalizedInput, PresetDatabase.NameComparison))
            ?? RotationModuleManager.ForceDisable;
        // 契約：查表只回資料庫裡的 preset 或 null，ForceDisable 是資料庫外的哨兵 ⇒ 參考相同即「查無此名」。
        // 行為刻意不改（仍強制停用），只補提示；名字比對是為了使用者真的輸入哨兵名字時不誤報。
        if (ReferenceEquals(preset, RotationModuleManager.ForceDisable)
            && !userInput.Equals(RotationModuleManager.ForceDisable.Name, PresetDatabase.NameComparison))
            Service.ChatGui.PrintError(string.Format(Loc.T("Could not find preset '{0}' - autorotation has been force-disabled instead."), userInput));
        var newPreset = toggle && _rotation.Preset == preset ? null : preset;
        Service.Log($"Console: {(toggle ? "toggle" : "set")} changes preset from '{_rotation.Preset?.Name ?? "<n/a>"}' to '{newPreset?.Name ?? "<n/a>"}'");
        _rotation.Preset = newPreset;
    }

    private static void OnConditionChanged(ConditionFlag flag, bool value)
    {
        Service.Log($"Condition change: {flag}={value}");
    }

    public static void GarbageCollection()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    // 回放卸載按鈕用:只是讓大塊回放資料的記憶體早點還回去(回放全是受管理陣列、不靠 finalizer),
    // 所以用背景(非阻塞)回收;阻塞式 full GC 不論在哪條執行緒發起都會停住遊戲主執行緒。
    public static void GarbageCollectionAsync() => Task.Run(static () => GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: false));

    private static bool ToggleRadar(string[] messageData)
    {
        var config = Service.Config.Get<BossModuleConfig>();

        if (messageData.Length == 1)
            config.Enable = !config.Enable;
        else
        {
            switch (messageData[1].ToUpperInvariant())
            {
                case "ON":
                    config.Enable = true;
                    break;
                case "OFF":
                    config.Enable = false;
                    break;
                default:
                    Service.ChatGui.Print($"[BMR] Unknown radar command: {messageData[1]}");
                    return false;
            }
        }

        config.Modified.Fire();
        Service.Log($"Radar is now {(config.Enable ? "enabled" : "disabled")}");
        return true;
    }
}
