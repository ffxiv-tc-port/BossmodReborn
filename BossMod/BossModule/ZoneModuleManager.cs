namespace BossMod;

public sealed class ZoneModuleManager : IDisposable
{
    public readonly WorldState WorldState;
    public static readonly ZoneModuleConfig Config = Service.Config.Get<ZoneModuleConfig>();
    private readonly EventSubscriptions _subsciptions;

    public ZoneModule? ActiveModule;
    public Event<ZoneModule> ModuleLoaded = new();
    public Event<ZoneModule> ModuleUnloaded = new();

    public ZoneModuleManager(WorldState ws)
    {
        WorldState = ws;
        _subsciptions = new
        (
            WorldState.CurrentZoneChanged.Subscribe(op => OnZoneChanged(op.CFCID))
        );
        OnZoneChanged(ws.CurrentCFCID);
    }

    public void Dispose()
    {
        _subsciptions.Dispose();
        ActiveModule?.Dispose();
    }

    // 同 BossModuleManager.FireIsolated：訂閱者擲例外不可跳過後面的 Dispose／清 ActiveModule，也不可穿回 CurrentZoneChanged 的分發
    private static void FireIsolated(Event<ZoneModule> ev, string name, ZoneModule m)
    {
        try
        {
            ev.Fire(m);
        }
        catch (Exception ex)
        {
            Service.Logger.Error(ex, $"[ZMM] 「{m.GetType().Name}」的 {name} 訂閱者擲出例外，已略過通知，模組照常處理。");
        }
    }

    private bool _yielded;

    /// <summary>其他插件接手區域時卸載深層迷宮模組、結束後照目前區域重新建立；其他區域模組照常。主執行緒每幀呼叫，沒變就返回。</summary>
    public void SetYielded(bool yielded)
    {
        if (_yielded == yielded)
            return;
        _yielded = yielded;
        if (yielded)
        {
            if (ActiveModule is Global.DeepDungeon.AutoClear)
                OnZoneChanged(WorldState.CurrentCFCID);
        }
        else if (ActiveModule == null)
        {
            OnZoneChanged(WorldState.CurrentCFCID);
            (ActiveModule as Global.DeepDungeon.AutoClear)?.AdoptCurrentFloor();
        }
    }

    private void OnZoneChanged(uint cfcid)
    {
        if (ActiveModule != null)
        {
            Service.Log($"[ZMM] Unloading zone module '{ActiveModule.GetType()}'");
            FireIsolated(ModuleUnloaded, nameof(ModuleUnloaded), ActiveModule);
            // AutoClear 等覆寫會在這裡還 vnavmesh／WrathCombo 租約；擲例外也照樣清掉 ActiveModule，否則 Plugin.DrawUI 每幀繼續更新半釋放的模組
            try
            {
                ActiveModule.Dispose();
            }
            catch (Exception ex)
            {
                Service.Logger.Error(ex, $"[ZMM] 「{ActiveModule.GetType().Name}」的 Dispose() 擲出例外,區域模組可能只釋放了一半;照樣把 ActiveModule 清成 null,避免下一幀又對它呼叫 Update()。");
            }
            ActiveModule = null;
        }

        if (_yielded && ZoneModuleRegistry.ModuleType(cfcid)?.IsSubclassOf(typeof(Global.DeepDungeon.AutoClear)) == true)
        {
            Service.Logger.Information($"[ZMM] 其他插件接手區域中：不建立深層迷宮模組（副本 {cfcid}）");
            return;
        }

        var m = ZoneModuleRegistry.CreateModule(WorldState, cfcid, Config.MinMaturity);
        if (m != null)
        {
            Service.Log($"[ZMM] Loading module '{m.GetType()}' for zone {cfcid}");
            ActiveModule = m;
            FireIsolated(ModuleLoaded, nameof(ModuleLoaded), m);
        }
    }
}
