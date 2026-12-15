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

    private void OnZoneChanged(uint cfcid)
    {
        if (ActiveModule != null)
        {
            Service.Log($"[ZMM] Unloading zone module '{ActiveModule.GetType()}'");
            ModuleUnloaded.Fire(ActiveModule);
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

        var m = ZoneModuleRegistry.CreateModule(WorldState, cfcid, Config.MinMaturity);
        if (m != null)
        {
            Service.Log($"[ZMM] Loading module '{m.GetType()}' for zone {cfcid}");
            ActiveModule = m;
            ModuleLoaded.Fire(m);
        }
    }
}
