namespace BossMod;

// class that creates and manages instances of proper boss modules in response to world state changes
public sealed class BossModuleManager : IDisposable
{
    public readonly WorldState WorldState;
    public readonly RaidCooldowns RaidCooldowns;
    public static readonly BossModuleConfig Config = Service.Config.Get<BossModuleConfig>();
    private readonly EventSubscriptions _subsciptions;

    public readonly List<BossModule> LoadedModules = [];
    public Event<BossModule> ModuleLoaded = new();
    public Event<BossModule> ModuleUnloaded = new();
    public Event<BossModule> ModuleActivated = new();
    public Event<BossModule> ModuleDeactivated = new();

    // drawn module among loaded modules; this can be changed explicitly if needed
    // usually we don't have multiple concurrently active modules, since this prevents meaningful cd planning, raid cooldown tracking, etc.
    // but it can theoretically happen e.g. around checkpoints and in typically trivial outdoor content
    private BossModule? _activeModule;
    private bool _activeModuleOverridden;
    public BossModule? ActiveModule
    {
        get => _activeModule;
        set
        {
            Service.Log($"[BMM] Active module override: from {_activeModule?.GetType().FullName ?? "<n/a>"} (manual-override={_activeModuleOverridden}) to {value?.GetType().FullName ?? "<n/a>"}");
            _activeModule = value;
            _activeModuleOverridden = true;
        }
    }

    // 主視窗與提示視窗共用。停用後不再畫這個模組，所以每次停用只會提示一次；刻意不自動恢復，避免每幀重複擲例外。
    public void DisableActiveModuleAfterDrawError(Exception ex)
    {
        if (_activeModule is not { } m)
            return;
        ActiveModule = null;
        Service.Logger.Warning($"[BMM] 首領模組 {m.GetType().Name} 繪製時擲出例外，已停用到本場結束：{ex}");
        Service.ChatGui.PrintError($"[BMR] 首領模組「{m.PrimaryActor.Name}」繪製時發生錯誤，已停用到本場結束，雷達與提示不會再顯示。");
    }

    public BossModuleManager(WorldState ws)
    {
        WorldState = ws;
        RaidCooldowns = new(ws);
        _subsciptions = new
        (
            WorldState.Actors.Added.Subscribe(ActorAdded),
            Config.Modified.ExecuteAndSubscribe(ConfigChanged)
        );

        foreach (var a in WorldState.Actors)
            ActorAdded(a);
    }

    public void Dispose()
    {
        _activeModule = null;
        foreach (var m in LoadedModules)
            m.Dispose();
        LoadedModules.Clear();

        _subsciptions.Dispose();
        RaidCooldowns.Dispose();
    }

    public void Update()
    {
        // update all loaded modules, handle activation/deactivation
        var bestPriority = 0;
        BossModule? bestModule = null;
        var anyModuleActivated = false;
        for (var i = 0; i < LoadedModules.Count; ++i)
        {
            var m = LoadedModules[i];
            var wasActive = m.StateMachine.ActiveState != null;
            var allowUpdate = wasActive || !AnyActiveOfType(m.GetType()); // hack: forbid activating multiple modules of the same type
            bool isActive;
            try
            {
                if (allowUpdate)
                    m.Update();
                isActive = m.StateMachine.ActiveState != null;
            }
            catch (Exception ex)
            {
                // 這場剩下的時間都沒有模組了 ⇒ 要讓回報看得到（Warning 一行），完整堆疊照舊走 Debug
                var st = m.StateMachine.ActiveState;
                Service.Logger.Warning($"[BMM] 首領模組 {m.GetType().Name} 更新時擲出例外（{ex.GetType().Name}: {ex.Message}），已強制卸載；當時狀態 {(st != null ? $"0x{st.ID:X} 「{st.Name}」" : "未啟動")}");
                Service.Log($"Boss module {m.GetType()} crashed: {ex}");
                wasActive = true; // force unload if exception happened before activation
                isActive = false;
            }

            // if module was activated or deactivated, notify listeners
            if (isActive != wasActive)
                FireIsolated(isActive ? ModuleActivated : ModuleDeactivated, isActive ? nameof(ModuleActivated) : nameof(ModuleDeactivated), m);

            // unload module either if it became deactivated or its primary actor disappeared without ever activating
            if (!isActive && (wasActive || m.PrimaryActor.IsDestroyed))
            {
                UnloadModule(i--);
                continue;
            }

            // if module is active and wants to be reset, oblige
            if (isActive && m.CheckReset())
            {
                FireIsolated(ModuleDeactivated, nameof(ModuleDeactivated), m);
                var actor = m.PrimaryActor;
                UnloadModule(i--);
                if (!actor.IsDestroyed)
                    ActorAdded(actor);
                continue;
            }

            // module remains loaded
            var priority = ModuleDisplayPriority(m);
            if (priority > bestPriority)
            {
                bestPriority = priority;
                bestModule = m;
            }

            if (!wasActive && isActive)
            {
                Service.Log($"[BMM] Boss module '{m.GetType()}' for actor {m.PrimaryActor.InstanceID:X} ({m.PrimaryActor.OID:X}) '{m.PrimaryActor.Name}' activated");
                anyModuleActivated |= true;
            }
        }

        var curPriority = ModuleDisplayPriority(_activeModule);
        if (bestPriority > curPriority && (anyModuleActivated || !_activeModuleOverridden))
        {
            Service.Log($"[BMM] Active module change: from {_activeModule?.GetType().FullName ?? "<n/a>"} (prio {curPriority}, manual-override={_activeModuleOverridden}) to {bestModule?.GetType().FullName ?? "<n/a>"} (prio {bestPriority})");
            _activeModule = bestModule;
            _activeModuleOverridden = false;
        }
    }

    // 等同 LoadedModules.Any(other => other.StateMachine.ActiveState != null && other.GetType() == type)；寫成 lambda 會讓 Update 每個模組每幀配置閉包與委派。
    private bool AnyActiveOfType(Type type)
    {
        foreach (var other in LoadedModules)
            if (other.StateMachine.ActiveState != null && other.GetType() == type)
                return true;
        return false;
    }

    private void LoadModule(BossModule m)
    {
        LoadedModules.Add(m);
        Service.Log($"[BMM] Boss module '{m.GetType()}' loaded for actor {m.PrimaryActor}");
        FireIsolated(ModuleLoaded, nameof(ModuleLoaded), m);
    }

    private void UnloadModule(int index)
    {
        var m = LoadedModules[index];
        Service.Log($"[BMM] Boss module '{m.GetType()}' unloaded for actor {m.PrimaryActor}");
        // 通知要在釋放之前：ReplayBuilder 的訂閱會讀 PrimaryActor 把那場戰鬥收尾
        FireIsolated(ModuleUnloaded, nameof(ModuleUnloaded), m);
        if (_activeModule == m)
        {
            _activeModule = null;
            _activeModuleOverridden = false;
        }
        // Dispose 可被各模組覆寫；擲例外也照樣從清單移除，否則下一幀 Update 又會碰到半釋放的模組
        try
        {
            m.Dispose();
        }
        catch (Exception ex)
        {
            Service.Logger.Error(ex, $"[UnloadModule] 「{m.GetType().Name}」的 Dispose() 擲出例外,模組可能只釋放了一半;照樣把它從 LoadedModules 移除,避免下一幀又碰到它。");
        }
        LoadedModules.RemoveAt(index);
    }

    // Event<T>.Fire 沒有防護：一個訂閱者擲例外（重播錄製會做檔案讀寫）不可以中斷後面模組的更新、重載與釋放，也不可以穿回 Actors.Added／Config.Modified 的分發
    private static void FireIsolated(Event<BossModule> ev, string name, BossModule m)
    {
        try
        {
            ev.Fire(m);
        }
        catch (Exception ex)
        {
            Service.Logger.Error(ex, $"[BMM] 「{m.GetType().Name}」的 {name} 訂閱者擲出例外，已略過通知，模組照常處理。");
        }
    }

    private static int ModuleDisplayPriority(BossModule? m)
    {
        if (m == null)
            return 0;
        if (m.StateMachine.ActiveState != null)
            return 4;
        if (m.PrimaryActor.InstanceID == 0)
            return 2; // demo module
        if (!m.PrimaryActor.IsDestroyed && !m.PrimaryActor.IsDead && m.PrimaryActor.IsTargetable)
            return 3;
        return 1;
    }

    private DemoModule CreateDemoModule() => new(WorldState, new(0, 0, -1, 0, "", 0, ActorType.None, Class.None, 0, default));

    private void ActorAdded(Actor actor)
    {
        // 傳送（例：永恆黑暗的監牢）會讓同一個實體 id 換成新的 Actor 物件：改指到新物件，不另建第二個模組，
        // 否則啟用中的模組一直拿已銷毀的舊物件（死亡判定、血量、雷達位置都停在換之前）。
        // 先比對再建構：建出來又丟掉的模組不會 Dispose。
        var oid = actor.OID;
        var iid = actor.InstanceID;
        for (var i = 0; i < LoadedModules.Count; ++i)
        {
            var loaded = LoadedModules[i];
            if (loaded.PrimaryActor.OID == oid && loaded.PrimaryActor.InstanceID == iid)
            {
                loaded.PrimaryActor = actor;
                return;
            }
        }
        var m = BossModuleRegistry.CreateModuleForActor(WorldState, actor, Config.MinMaturity);
        if (m != null)
        {
            LoadModule(m);
        }
    }

    private void ConfigChanged()
    {
        var demoIndex = LoadedModules.FindIndex(m => m is DemoModule);
        if (Config.ShowDemo && demoIndex < 0)
            LoadModule(CreateDemoModule());
        else if (!Config.ShowDemo && demoIndex >= 0)
            UnloadModule(demoIndex);
    }
}
