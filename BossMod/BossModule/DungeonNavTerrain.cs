using BossMod.Global.DeepDungeon;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Ipc;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace BossMod;

// 沒有內建障礙物圖的迷宮挑戰：把 vnavmesh 導航網格在玩家附近點陣化，當通用雷達的地形底圖。只給雷達顯示，不餵給 AI 尋路。
// 契約：Update／Reset／ZoneChanged／Dispose 只在主執行緒；背景工作只拿請求快照、經 _completed 交棒，世代不符就丟；同時最多一個背景工作。
// 貼圖只在主執行緒建立與釋放，背景工作只產像素陣列：卸載或換區時不會留下沒人收的貼圖。
// vnavmesh 的例外經 IPC 到這裡多半是 TargetInvocationException，一律 catch (Exception)。
public sealed class DungeonNavTerrain : IDisposable
{
    public const float PixelSize = 0.5f;
    private const float HalfExtentXZ = 192f;
    private const float HalfExtentY = 30f; // 上下限：多層副本不把上下樓層疊成一張
    private const float ReseedY = 20f;
    private const float SeedRadius = 10f;
    private const int MaxSeeds = 32;
    private const double CheckSeconds = 1, ZoneSettleSeconds = 2, RetrySeconds = 30;

    private sealed record class Request(long Generation, Vector3 Position, string TempPath, RadarOpacity Opacity);

    // Data／Pixels 為 null＝這一輪沒有新地形，Status／Detail 說明原因；Retry＝暫時性失敗，隔一段時間在原地再試
    private sealed record class Result(long Generation, Vector3 Seed, Bitmap? Data, Vector2 Origin, uint[]? Pixels, string Status, string Detail, double Milliseconds, bool Retry, RadarOpacity Opacity = default);

    private ICallGateSubscriber<bool>? _isReady;
    private ICallGateSubscriber<float>? _buildProgress;
    private ICallGateSubscriber<Vector3, float, float, Vector3?>? _nearestPoint;
    private ICallGateSubscriber<Vector3, string, float, Vector3, Vector3, (Vector3, Vector3)>? _buildBitmap;

    private long _generation;
    private int _busy;
    private Result? _completed;
    private static int _tempPruned;

    private Bitmap? _data;
    private Vector3 _seed;
    private IDalamudTextureWrap? _texture;
    private readonly List<Vector3> _tried = [];
    private long _nextCheck;
    private long _retryAt;
    private long _zoneSince;
    private string _lastStatus = "";
    private readonly HashSet<string> _logged = [];

    public IDalamudTextureWrap? Texture => _texture;
    public RadarOpacity Opacity { get; private set; } // 目前貼圖建立時用的不透明度
    public Vector2 Origin { get; private set; }
    public Vector2 Size { get; private set; }

    public void Dispose() => Reset();

    /// <summary>丟掉目前地形與試過的起點；之後的背景結果一律作廢。</summary>
    public void Reset()
    {
        Interlocked.Increment(ref _generation);
        Interlocked.Exchange(ref _completed, null);
        _texture?.Dispose();
        _texture = null;
        _data = null;
        _tried.Clear();
        _retryAt = 0;
        _nextCheck = 0;
    }

    // vnavmesh 換區時先換區域鍵、下一個 tick 才清網格，這段期間 IsReady 仍是真、拿到的是上一區的網格
    public void ZoneChanged()
    {
        Reset();
        _zoneSince = Stopwatch.GetTimestamp();
        _logged.Clear();
        _lastStatus = "";
    }

    /// <summary>
    /// 每幀呼叫（只在雷達要畫地形時）：交棒、玩家走出已建範圍時每秒檢查一次要不要重建；
    /// 不透明度與貼圖不同而且已經停住（<paramref name="settled"/>）時就地重新上色。回傳現在有沒有地形可畫。
    /// </summary>
    public bool Update(Vector3 player, uint cfc, RadarOpacity opacity, bool settled)
    {
        _opacity = opacity;
        Adopt(cfc);
        if (_texture != null && Opacity != opacity && settled)
            Recolor(cfc);
        if (_texture != null && Covers(player))
            return true;
        var now = Stopwatch.GetTimestamp();
        if (now >= _nextCheck)
        {
            _nextCheck = now + (long)(CheckSeconds * Stopwatch.Frequency);
            Check(player, now, cfc);
        }
        return _texture != null;
    }

    private RadarOpacity _opacity = new(100, 100, 100);

    // 主執行緒：只換顏色，點陣與範圍不變；失敗時留著舊貼圖
    private void Recolor(uint cfc)
    {
        var data = _data!;
        var pixels = new uint[data.Width * data.Height];
        TerrainTexels.Fill(data.Pixels, data.Width, data.Height, data.BytesPerRow, pixels);
        _opacity.Apply(pixels);
        try
        {
            var tex = Service.Texture.CreateFromRaw(RawImageSpecification.Rgba32(data.Width, data.Height), MemoryMarshal.AsBytes(pixels.AsSpan()), $"BMR dungeon radar navmesh {cfc}");
            _texture?.Dispose();
            _texture = tex;
        }
        catch (Exception ex)
        {
            SetStatus(cfc, "建貼圖失敗", ex.Message);
        }
        Opacity = _opacity; // 失敗也記下，避免每幀重試
    }

    private bool Covers(Vector3 p)
    {
        if (_data is not { } d || MathF.Abs(p.Y - _seed.Y) > ReseedY)
            return false;
        var cx = (int)MathF.Floor((p.X - Origin.X) / PixelSize);
        var cy = (int)MathF.Floor((p.Z - Origin.Y) / PixelSize);
        for (var y = cy - 2; y <= cy + 2; ++y)
            for (var x = cx - 2; x <= cx + 2; ++x)
                if (x >= 0 && y >= 0 && x < d.Width && y < d.Height && !d[x, y])
                    return true;
        return false;
    }

    private void Check(Vector3 player, long now, uint cfc)
    {
        if (Volatile.Read(ref _busy) != 0 || now < _retryAt)
            return;
        if (!VnavmeshLoaded())
        {
            SetStatus(cfc, "沒有載入 vnavmesh", "");
            return;
        }
        bool ready;
        float progress;
        try
        {
            _isReady ??= Service.PluginInterface.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady");
            _buildProgress ??= Service.PluginInterface.GetIpcSubscriber<float>("vnavmesh.Nav.BuildProgress");
            _nearestPoint ??= Service.PluginInterface.GetIpcSubscriber<Vector3, float, float, Vector3?>("vnavmesh.Query.Mesh.NearestPoint");
            _buildBitmap ??= Service.PluginInterface.GetIpcSubscriber<Vector3, string, float, Vector3, Vector3, (Vector3, Vector3)>("vnavmesh.Nav.BuildBitmapBounded");
            ready = _isReady.InvokeFunc();
            progress = _buildProgress.InvokeFunc();
        }
        catch (Exception ex)
        {
            SetStatus(cfc, "查詢 vnavmesh 狀態失敗", $"{ex.GetType().Name}: {ex.InnerException?.Message ?? ex.Message}");
            return;
        }
        if (progress >= 0f || !ready)
        {
            SetStatus(cfc, progress >= 0f ? "vnavmesh 建網格中" : "vnavmesh 還沒載入導航網格", "");
            return;
        }
        if ((now - _zoneSince) < (long)(ZoneSettleSeconds * Stopwatch.Frequency))
            return;
        // 同一處試過（不在網格上、或建好後那格仍不可走）就不再試，人走開才再試
        foreach (var t in _tried)
            if (MathF.Abs(t.Y - player.Y) < ReseedY && new Vector2(t.X - player.X, t.Z - player.Z).LengthSquared() < SeedRadius * SeedRadius)
                return;
        if (_tried.Count >= MaxSeeds)
            _tried.RemoveAt(0);
        _tried.Add(player);
        string temp;
        try
        {
            temp = Path.Combine(Service.PluginInterface.ConfigDirectory.FullName, $"navterrain_{Guid.NewGuid():N}.tmp");
        }
        catch (Exception ex)
        {
            SetStatus(cfc, "取不到插件設定目錄", ex.Message);
            return;
        }
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
            return;
        Queue(new(Volatile.Read(ref _generation), player, temp, _opacity));
    }

    // 閉包放在這裡而不是呼叫端：捕獲呼叫端區域變數的閉包會在方法一進來就配置
    private void Queue(Request request) => Task.Run(() => Run(request));

    private void Run(Request request)
    {
        Result result;
        try
        {
            result = Build(request);
        }
        catch (Exception ex)
        {
            result = new(request.Generation, request.Position, null, default, null, "建圖失敗", $"{ex.GetType().Name}: {ex.InnerException?.Message ?? ex.Message}", 0, true);
        }
        try
        {
            if (Volatile.Read(ref _generation) == result.Generation)
                Interlocked.Exchange(ref _completed, result);
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }
    }

    // 執行緒池上：只用請求快照與已建好的 IPC 訂閱，不碰 WorldState、ImGui、物件表
    private Result Build(Request request)
    {
        var pos = request.Position;
        Result Fail(string status, string detail, bool retry = true) => new(request.Generation, pos, null, default, null, status, detail, 0, retry);
        PruneTempFiles(Path.GetDirectoryName(request.TempPath));

        // 起點不在網格上時 vnavmesh 不擲例外，而是寫出界線顛倒的退化檔
        if (_nearestPoint!.InvokeFunc(pos, 5f, 5f) is null)
            return Fail("你不在導航網格上，走動後再試", $"({pos.X:f1}, {pos.Y:f1}, {pos.Z:f1}) 附近 5 碼沒有網格", false);
        var min = pos - new Vector3(HalfExtentXZ, HalfExtentY, HalfExtentXZ);
        var max = pos + new Vector3(HalfExtentXZ, HalfExtentY, HalfExtentXZ);
        var start = Stopwatch.GetTimestamp();
        byte[] file;
        (Vector3 Min, Vector3 Max) bounds;
        try
        {
            bounds = _buildBitmap!.InvokeFunc(pos, request.TempPath, PixelSize, min, max);
            file = File.ReadAllBytes(request.TempPath);
        }
        finally
        {
            TryDelete(request.TempPath);
        }
        var ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        var origin = new Vector2(bounds.Min.X, bounds.Min.Z);
        var failure = RadarNavBitmap.Validate(file, PixelSize, origin, new(bounds.Max.X, bounds.Max.Z), new(pos.X, pos.Z), out var width, out var height);
        if (failure.Length > 0)
            return Fail("結果不合格", failure);
        // 建圖途中 vnavmesh 換了網格（換區或重建）：這張圖可能屬於別的網格
        if (!_isReady!.InvokeFunc() || _buildProgress!.InvokeFunc() >= 0f)
            return Fail("結果不合格", "建圖途中 vnavmesh 開始換網格");
        var data = new Bitmap(new MemoryStream(file));
        if (data.Width != width || data.Height != height)
            return Fail("結果不合格", $"點陣 {data.Width}×{data.Height} 與檔頭 {width}×{height} 不符");
        var pixels = new uint[width * height];
        TerrainTexels.Fill(data.Pixels, width, height, data.BytesPerRow, pixels);
        request.Opacity.Apply(pixels);
        return new(request.Generation, pos, data, origin, pixels, "", "", ms, false, request.Opacity);
    }

    private void Adopt(uint cfc)
    {
        if (Volatile.Read(ref _completed) == null)
            return;
        var done = Interlocked.Exchange(ref _completed, null);
        if (done == null || done.Generation != Volatile.Read(ref _generation))
            return;
        _nextCheck = 0;
        if (done.Data is not { } data || done.Pixels is not { } pixels)
        {
            if (done.Retry && _tried.Count > 0)
            {
                _tried.RemoveAt(_tried.Count - 1);
                _retryAt = Stopwatch.GetTimestamp() + (long)(RetrySeconds * Stopwatch.Frequency);
            }
            SetStatus(cfc, done.Status, done.Detail);
            return;
        }
        IDalamudTextureWrap tex;
        try
        {
            tex = Service.Texture.CreateFromRaw(RawImageSpecification.Rgba32(data.Width, data.Height), MemoryMarshal.AsBytes(pixels.AsSpan()), $"BMR dungeon radar navmesh {cfc}");
        }
        catch (Exception ex)
        {
            _retryAt = Stopwatch.GetTimestamp() + (long)(RetrySeconds * Stopwatch.Frequency);
            SetStatus(cfc, "建貼圖失敗", ex.Message);
            return;
        }
        _texture?.Dispose();
        _texture = tex;
        _data = data;
        Opacity = done.Opacity;
        _seed = done.Seed;
        Origin = done.Origin;
        Size = new Vector2(data.Width, data.Height) * PixelSize;
        _lastStatus = "";
        Service.Logger.Information($"[GenericTrialRadar] 副本 {cfc} 沒有內建障礙物圖，雷達地形改用 vnavmesh 導航網格：從 ({done.Seed.X:f0}, {done.Seed.Y:f0}, {done.Seed.Z:f0}) 建圖 {data.Width}×{data.Height} 像素、{done.Milliseconds:f0} ms。");
    }

    // 同一副本同一原因只記一次（Information：要使用者回報的診斷）
    private void SetStatus(uint cfc, string status, string detail)
    {
        if (status == _lastStatus)
            return;
        _lastStatus = status;
        if (_logged.Add(status))
            Service.Logger.Information($"[GenericTrialRadar] 副本 {cfc} 沒有內建障礙物圖，vnavmesh 地形暫時畫不出來：{status}{(detail.Length > 0 ? "（" + detail + "）" : "")}；雷達照舊只畫尋路範圍方框。");
    }

    private static bool VnavmeshLoaded()
    {
        foreach (var p in Service.PluginInterface.InstalledPlugins)
            if (p.InternalName == "vnavmesh" && p.IsLoaded)
                return true;
        return false;
    }

    // 每次載入插件只做一次：刪掉中斷（崩潰、強制結束）留下的暫存檔，只動本類別自己命名的檔
    private static void PruneTempFiles(string? directory)
    {
        if (directory == null || Interlocked.Exchange(ref _tempPruned, 1) != 0)
            return;
        try
        {
            foreach (var path in Directory.EnumerateFiles(directory, "navterrain_*.tmp"))
                TryDelete(path);
        }
        catch (Exception)
        {
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception)
        {
        }
    }
}
