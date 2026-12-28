using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Ipc.Exceptions;

namespace BossMod.Global.DeepDungeon;

// 本檔假設與契約：
// - 對 MonsterDex（InternalName DeepDungeonDex）的唯讀查詢：MonsterDex.GetMobThreat，Func<uint,int>，參數＝BNpcName（Actor.NameID）。
//   回 1～4＝容易／注意／危險／極度危險，-1＝不知道。名稱與型別是雙方的契約，不可改；要改就開新端點名。
// - 只給內建表 MobThreatData 查不到的怪用（AutoClear.GetThreat）。
// - 只在框架執行緒呼叫（AutoClear 的 CalculateAIHints），所以快取不加鎖。
// - 對方沒載入、端點沒註冊、擲任何例外 ⇒ 回 -1（＝不避開），並退避一段時間不再呼叫。
static class MonsterDexThreatIpc
{
    public const string Endpoint = "MonsterDex.GetMobThreat";
    private const string OwnerInternalName = "DeepDungeonDex";

    private const long PresenceRecheckMs = 5_000;
    private const long UnknownRetryMs = 30_000;
    private const long NotReadyBackoffMs = 5_000;
    private const long FailedBackoffMs = 60_000;

    private static readonly Dictionary<uint, (int Threat, long At)> _cache = [];
    private static ICallGateSubscriber<uint, int>? _gate;
    private static bool _presenceKnown;
    private static bool _present;
    private static long _presenceAt;
    private static long _blockedUntil;
    private static bool _loggedMissing;
    private static bool _loggedFailed;

    /// <summary>查威脅程度；不知道一律回 <see cref="ThreatAvoidRules.Unknown"/>。</summary>
    public static int GetThreat(uint nameId)
    {
        if (nameId == 0)
            return ThreatAvoidRules.Unknown;
        var now = Environment.TickCount64;
        if (_cache.TryGetValue(nameId, out var c) && (c.Threat >= 1 || now - c.At < UnknownRetryMs))
            return c.Threat;
        if (now < _blockedUntil || !IsPresent(now))
            return ThreatAvoidRules.Unknown;

        int threat;
        try
        {
            _gate ??= Service.PluginInterface.GetIpcSubscriber<uint, int>(Endpoint);
            threat = _gate.InvokeFunc(nameId);
        }
        catch (IpcError)
        {
            // 舊版 MonsterDex 沒有這個端點，或剛載入還沒註冊。
            _blockedUntil = now + NotReadyBackoffMs;
            if (!_loggedMissing)
            {
                _loggedMissing = true;
                Service.Logger.Information($"[DD] 深層推進：MonsterDex 已載入但沒有 {Endpoint}（版本較舊或還沒註冊），內建威脅表以外的怪當成「不知道」、照舊開打。");
            }
            return ThreatAvoidRules.Unknown;
        }
        catch (Exception ex)
        {
            _blockedUntil = now + FailedBackoffMs;
            if (!_loggedFailed)
            {
                _loggedFailed = true;
                Service.Logger.Information($"[DD] 深層推進：呼叫 {Endpoint} 失敗，{FailedBackoffMs / 1000} 秒內不再問它，內建威脅表以外的怪照舊開打：{ex.Message}");
            }
            return ThreatAvoidRules.Unknown;
        }

        if (threat is < 1 or > 4)
            threat = ThreatAvoidRules.Unknown;
        if (_cache.Count > 512)
            _cache.Clear();
        _cache[nameId] = (threat, now);
        return threat;
    }

    /// <summary>離開深層迷宮或模組卸載時清掉；MonsterDex 換資料後下一趟重問。</summary>
    public static void Reset()
    {
        _cache.Clear();
        _presenceKnown = false;
        _blockedUntil = 0;
    }

    private static bool IsPresent(long now)
    {
        if (_presenceKnown && now - _presenceAt < PresenceRecheckMs)
            return _present;
        var present = false;
        try
        {
            foreach (var p in Service.PluginInterface.InstalledPlugins)
            {
                if (p.InternalName == OwnerInternalName)
                {
                    present = p.IsLoaded;
                    break;
                }
            }
        }
        catch (Exception)
        {
            present = false;
        }
        if (_presenceKnown && present != _present)
        {
            // 對方中途裝上、卸載或重載：先前的答案（含「不知道」）作廢。
            _cache.Clear();
            _loggedMissing = false;
        }
        if (!_presenceKnown || present != _present)
            Service.Logger.Information(present
                ? "[DD] 深層推進：偵測到 MonsterDex，內建威脅表以外的怪改問它的威脅程度。"
                : "[DD] 深層推進：MonsterDex 沒有載入，內建威脅表以外的怪當成「不知道」、照舊開打。");
        _presenceKnown = true;
        _present = present;
        _presenceAt = now;
        return present;
    }
}
