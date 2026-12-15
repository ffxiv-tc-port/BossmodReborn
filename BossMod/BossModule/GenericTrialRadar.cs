using BossMod.Global.DeepDungeon;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using System.Buffers;

namespace BossMod;

// 沒有專屬模組的討伐戰與大型任務、以及迷宮挑戰裡沒有模組載入時（首領之間的路上、沒有模組的首領）用的雷達：畫 AI 這一幀用的尋路範圍、敵我位置、AIHintsBuilder 從讀條猜出來的危險區。
// 契約：只讀 AIHints／AIHintsBuilder，不寫回，也不改它們持有的邊界實例（顯示用的邊界自己建）。
// 只在主執行緒、AIHintsBuilder.Update 之後呼叫；Draw 只在 ShouldShow 為 true 的那一幀呼叫。
// 迷宮挑戰底下另畫黑灰地形貼圖（同深層迷宮雷達的 TerrainTexels；副本沒有內建障礙物圖時改用 DungeonNavTerrain），只是顯示、不影響上面任何內容的判定。
// 黑灰地形模式：場地＝雷達外形（圓或方，半徑固定），不畫外框線，雷達外的角色不畫也不夾到邊上；設定關掉＝完全照舊。
public sealed class GenericTrialRadar : IDisposable
{
    private const uint ContentTypeTrial = 4; // ContentFinderCondition.ContentType：討伐殲滅戰
    private const uint ContentTypeRaid = 5; // 大型任務：8 人與 24 人團隊任務都是這一類
    private const uint ContentTypeDungeon = 2; // 迷宮挑戰
    private static readonly BossModuleConfig _config = Service.Config.Get<BossModuleConfig>();
    private static readonly AI.AIConfig _aiConfig = Service.Config.Get<AI.AIConfig>();
    private static readonly List<RelTriangle> _noTriangles = [];

    private sealed class Zone
    {
        public AOEShape? Shape;
        public WPos Origin;
        public WPos End;
        public Angle Rotation;
        public int Generation;
        public int Frame;
        public List<RelTriangle>? Triangles; // null＝這個形狀沒有免配置的畫法，改走 AOEShape.Draw
    }

    private readonly WorldState _ws;
    private readonly AIHints _hints;
    private readonly AIHintsBuilder _builder;
    private readonly MiniArena _arena;
    private readonly Dictionary<ulong, Zone> _zones = []; // 鍵＝施放者；三角化結果留到形狀、位置或場地變了才重算
    private readonly List<WDir> _border = []; // 場地外框各輪廓的頂點（相對顯示中心），依 _borderEnds 分段
    private readonly List<int> _borderEnds = [];

    // 資格快取：副本或成熟度門檻變了才重查
    private ushort _cfc;
    private BossModuleInfo.Maturity _minMaturity;
    private bool _eligible;
    private bool _dungeon; // 資格來自「迷宮挑戰」（看 ShowRadarInDungeonsWithoutModule），否則看 ShowRadarInTrialsWithoutModule
    private bool _faulted;

    // 顯示邊界的來源快照：任何一項變了才重建
    private Bitmap? _srcBitmap;
    private float _srcHalfWidth = -1f;
    private float _srcHalfHeight;
    private Angle _srcRotation;
    private bool _walls; // 外框是障礙物圖的牆（多邊形），不是尋路範圍的方框
    private WDir _centerOffset; // 顯示中心相對尋路中心（捲動模式下是相對顯示視窗中心）
    // 捲動模式：障礙物圖比尋路視窗大（迷宮挑戰的整張圖）時，牆照「顯示視窗」建，視窗中心離尋路視窗中心超過 _scrollStep 格才移過去重建
    private bool _scroll;
    private int _scrollX, _scrollY; // 顯示視窗中心（障礙物圖的格座標）
    private int _scrollStep;
    private float _screenHalfSize;
    private int _generation;
    private int _frame;

    // 地形貼圖：來源障礙物圖換了才重建；建失敗時 _terrainBitmap 留著、貼圖為 null＝這張圖不重試。換區或卸載時釋放。
    private readonly EventSubscription _zoneChanged;
    private Bitmap? _terrainBitmap;
    private IDalamudTextureWrap? _terrainTexture;
    private IDalamudTextureWrap? _drawTexture; // 這一幀要畫的地形（UpdateArena 決定、同一幀的 DrawTerrain 沿用），null＝不畫
    private Vector2 _terrainOrigin;
    private Vector2 _terrainSize;
    private readonly DungeonNavTerrain _nav = new(); // 這個副本沒有內建障礙物圖時改用 vnavmesh 導航網格
    private bool _zoneHasObstacleMap;
    private bool _terrainMode; // 迷宮挑戰＋黑灰地形設定開著（與 _circle 一起屬於「顯示邊界的來源快照」）
    private bool _circle;
    private RadarTerrainView _view; // 這一幀的換算（DrawTerrain 算、DrawContents 沿用）
    // 不透明度：滑桿拖動中不重建貼圖，值停住 OpacitySettleMs 後才照新值重建；畫的時候一律用貼圖建立時那組（背景與擋住像素才一致）
    private const long OpacitySettleMs = 300;
    private RadarOpacity _opacityWanted = new(100, 100, 100);
    private long _opacityChangedAt;
    private RadarOpacity _terrainOpacity;
    private RadarOpacity _drawOpacity;

    public GenericTrialRadar(WorldState ws, AIHints hints, AIHintsBuilder builder)
    {
        _ws = ws;
        _hints = hints;
        _builder = builder;
        _arena = new(default, new ArenaBoundsSquare(1f));
        _zoneChanged = ws.CurrentZoneChanged.Subscribe(_ =>
        {
            ReleaseTerrain();
            _nav.ZoneChanged();
        });
    }

    public void Dispose()
    {
        _zoneChanged.Dispose();
        ReleaseTerrain();
        _nav.Dispose();
    }

    // 在討伐戰或大型任務裡、這個副本沒有會載入的模組，或在迷宮挑戰裡（有沒有模組由呼叫端看「現在有沒有模組載入」），
    // 而且還有東西可看（戰鬥中或場上有敵人）
    public bool ShouldShow()
    {
        var cfc = _ws.CurrentCFCID;
        var minMaturity = _config.MinMaturity;
        if (cfc != _cfc || minMaturity != _minMaturity)
        {
            _cfc = cfc;
            _minMaturity = minMaturity;
            _faulted = false;
            _dungeon = cfc != 0 && IsDungeon(cfc);
            _eligible = _dungeon || cfc != 0 && IsTrialWithoutModule(cfc, minMaturity);
            var obstacles = _builder.Obstacles;
            _zoneHasObstacleMap = obstacles.Database.Entries.ContainsKey(obstacles.CurrentKey());
            if (_dungeon)
                Service.Logger.Information($"[GenericTrialRadar] 副本 {cfc} 是迷宮挑戰：沒有首領模組載入、場上有敵人或戰鬥中時顯示通用雷達（設定「迷宮挑戰沒有模組載入時也顯示雷達」）。");
            else if (_eligible)
                Service.Logger.Information($"[GenericTrialRadar] 副本 {cfc} 是討伐戰或大型任務而且沒有會載入的模組：場上有敵人或戰鬥中時顯示通用雷達。");
        }
        if (!_eligible || _faulted || !(_dungeon ? _config.ShowRadarInDungeonsWithoutModule : _config.ShowRadarInTrialsWithoutModule))
            return false;
        var player = _ws.Party.Player();
        return player != null && (player.InCombat || _hints.PotentialTargets.Count != 0);
    }

    public static bool IsTrialWithoutModule(uint cfc, BossModuleInfo.Maturity minMaturity)
    {
        try
        {
            var type = Service.LuminaRow<Lumina.Excel.Sheets.ContentFinderCondition>(cfc)?.ContentType.RowId;
            if (type is not (ContentTypeTrial or ContentTypeRaid))
                return false;
            // 以副本為單位：多首領的團隊任務只要有一個首領有會載入的模組，整個副本都不開通用雷達（刻意保守：不在既有模組的副本裡多開視窗）
            foreach (var info in BossModuleRegistry.RegisteredModules.Values)
                if (info.GroupID == cfc && info.Maturity >= minMaturity && info.GroupType is BossModuleInfo.GroupType.CFC or BossModuleInfo.GroupType.RemovedUnreal
                    && !info.ModuleType.IsSubclassOf(typeof(UnverifiedOidTrialModule))) // 推錯的 OID 永遠不載入，不能因此讓位；推對時模組載入就會蓋過通用雷達
                    return false;
            return true;
        }
        catch (Exception ex)
        {
            Service.Logger.Error(ex, $"[GenericTrialRadar] 查不到副本 {cfc} 的類型，這個副本不顯示通用雷達。");
            return false;
        }
    }

    public static bool IsDungeon(uint cfc)
    {
        try
        {
            return Service.LuminaRow<Lumina.Excel.Sheets.ContentFinderCondition>(cfc)?.ContentType.RowId == ContentTypeDungeon;
        }
        catch (Exception ex)
        {
            Service.Logger.Error(ex, $"[GenericTrialRadar] 查不到副本 {cfc} 的類型，當成不是迷宮挑戰。");
            return false;
        }
    }

    public void Draw(Angle cameraAzimuth)
    {
        var pc = _ws.Party.Player();
        if (pc == null || _faulted)
            return;
        try
        {
            UpdateArena();
        }
        catch (Exception ex)
        {
            Fault(ex);
            return;
        }
        _arena.Begin(cameraAzimuth, !_terrainMode);
        try
        {
            DrawTerrain(cameraAzimuth);
            DrawContents(pc);
        }
        catch (Exception ex)
        {
            ImGui.GetWindowDrawList().PathClear();
            Fault(ex);
        }
        finally
        {
            MiniArena.End();
        }
    }

    // 畫壞一次就整個副本不再畫（ShouldShow 回 false、視窗關掉），換副本才重試
    private void Fault(Exception ex)
    {
        _faulted = true;
        Service.Logger.Error(ex, $"[GenericTrialRadar] 副本 {_cfc} 的通用雷達繪製失敗，這個副本不再顯示。");
    }

    private void UpdateArena()
    {
        var src = _hints.PathfindMapBounds;
        var obstacles = _hints.PathfindMapObstacles;
        var view = obstacles.Rect;
        var bitmap = _aiConfig.DisableObstacleMaps ? null : obstacles.Bitmap;
        // 整張圖都在尋路視窗裡＝視窗不捲動，牆照尋路視窗建一次；圖比視窗大：迷宮挑戰走捲動模式（牆照顯示視窗建，走出 _scrollStep 格才重建），
        // 討伐戰與大型任務照舊只畫方框（刻意不動既有行為）
        var scroll = bitmap != null && (view.Left > 0 || view.Top > 0 || view.Right < bitmap.Width || view.Bottom < bitmap.Height);
        if (scroll && !_dungeon)
        {
            bitmap = null;
            scroll = false;
        }
        var viewX = (view.Left + view.Right) >> 1;
        var viewY = (view.Top + view.Bottom) >> 1;
        var rect = src as ArenaBoundsRect;
        var halfWidth = rect?.HalfWidth ?? src.Radius;
        var halfHeight = rect?.HalfHeight ?? src.Radius;
        var rotation = rect?.Rotation ?? default;
        var moved = scroll && (!_scroll || Math.Abs(viewX - _scrollX) > _scrollStep || Math.Abs(viewY - _scrollY) > _scrollStep);
        var terrainMode = _dungeon && _config.GenericDungeonRadarTerrain;
        var circle = terrainMode && _config.GenericDungeonRadarCircle;
        if (moved && !terrainMode || scroll != _scroll || !ReferenceEquals(bitmap, _srcBitmap) || halfWidth != _srcHalfWidth || halfHeight != _srcHalfHeight || rotation != _srcRotation
            || terrainMode != _terrainMode || circle != _circle)
        {
            _terrainMode = terrainMode;
            _circle = circle;
            _srcBitmap = bitmap;
            _srcHalfWidth = halfWidth;
            _srcHalfHeight = halfHeight;
            _srcRotation = rotation;
            _scroll = scroll;
            if (scroll)
            {
                _scrollX = viewX;
                _scrollY = viewY;
                _scrollStep = Math.Max(view.Right - view.Left, view.Bottom - view.Top) / 6;
            }
            RebuildBounds(bitmap, view, src.MapResolution);
        }
        var pfc = _hints.PathfindMapCenter;
        // 黑灰地形模式：中心跟著玩家（量化步長內不動，危險區只在跨格那一幀重算），捲動不參與
        var dc = _terrainMode && _ws.Party.Player() is { } player
            ? RadarTerrainView.PlayerCenter(new(player.Position.X, player.Position.Z), RadarTerrainView.PlayerCenterStep)
            : RadarTerrainView.DisplayCenter(new(pfc.X, pfc.Z), new(_centerOffset.X, _centerOffset.Z), _scroll, _scrollX, _scrollY, viewX, viewY, src.MapResolution);
        var center = new WPos(dc.X, dc.Y);
        if (_arena.Center != center)
        {
            _arena.Center = center;
            ++_generation;
        }
        if (_screenHalfSize != _arena.ScreenHalfSize)
        {
            _screenHalfSize = _arena.ScreenHalfSize;
            ++_generation;
        }
        UpdateTerrain(bitmap, view);
    }

    private void UpdateTerrain(Bitmap? bitmap, Bitmap.Rect view)
    {
        _drawTexture = null;
        if (!_dungeon || !_config.GenericDungeonRadarTerrain)
        {
            ReleaseTerrain();
            _nav.Reset();
            return;
        }
        var want = new RadarOpacity(_config.GenericDungeonRadarBackgroundOpacity, _config.GenericDungeonRadarFloorOpacity, _config.GenericDungeonRadarWallOpacity);
        var now = Environment.TickCount64;
        if (want != _opacityWanted)
        {
            _opacityWanted = want;
            _opacityChangedAt = now;
        }
        var settled = now - _opacityChangedAt >= OpacitySettleMs;
        _drawOpacity = want;
        // 暫時沒有圖（站在多層副本各層的範圍之間）時貼圖留著，換區才丟；整個副本都沒有內建圖才問 vnavmesh
        if (bitmap == null)
        {
            if (!_zoneHasObstacleMap && _ws.Party.Player() is { } player && _nav.Update(player.PosRot.XYZ(), _cfc, want, settled))
            {
                _drawTexture = _nav.Texture;
                _drawOpacity = _nav.Opacity;
                _terrainOrigin = _nav.Origin;
                _terrainSize = _nav.Size;
            }
            return;
        }
        if (!ReferenceEquals(bitmap, _terrainBitmap))
        {
            ReleaseTerrain();
            _terrainBitmap = bitmap;
            _terrainTexture = BuildTerrainTexture(bitmap, want);
        }
        else if (_terrainTexture != null && _terrainOpacity != want && settled)
        {
            _terrainTexture.Dispose();
            _terrainTexture = BuildTerrainTexture(bitmap, want);
        }
        if (_terrainTexture == null)
            return;
        _drawOpacity = _terrainOpacity;
        var pfc = _hints.PathfindMapCenter;
        _terrainOrigin = RadarTerrainView.BitmapOrigin(new(pfc.X, pfc.Z), view.Left, view.Top, view.Right, view.Bottom, bitmap.PixelSize);
        _terrainSize = new Vector2(bitmap.Width, bitmap.Height) * bitmap.PixelSize;
        _drawTexture = _terrainTexture;
    }

    private IDalamudTextureWrap? BuildTerrainTexture(Bitmap data, RadarOpacity opacity)
    {
        _terrainOpacity = opacity;
        var n = data.Width * data.Height;
        var buf = ArrayPool<uint>.Shared.Rent(n);
        try
        {
            TerrainTexels.Fill(data.Pixels, data.Width, data.Height, data.BytesPerRow, buf.AsSpan(0, n));
            opacity.Apply(buf.AsSpan(0, n));
            var tex = Service.Texture.CreateFromRaw(RawImageSpecification.Rgba32(data.Width, data.Height), MemoryMarshal.AsBytes(buf.AsSpan(0, n)), $"BMR dungeon radar {_cfc}");
            Service.Logger.Information($"[GenericTrialRadar] 副本 {_cfc} 雷達地形圖：{data.Width}×{data.Height} 像素、每像素 {data.PixelSize} 碼、不透明度 背景 {opacity.Background}%／地面 {opacity.Floor}%／牆線 {opacity.Wall}%");
            return tex;
        }
        catch (Exception ex)
        {
            Service.Logger.Warning($"[GenericTrialRadar] 副本 {_cfc} 雷達地形圖建貼圖失敗，這張圖改用只畫外框的舊畫法：{ex.Message}");
            return null;
        }
        finally
        {
            ArrayPool<uint>.Shared.Return(buf);
        }
    }

    private void ReleaseTerrain()
    {
        _terrainTexture?.Dispose();
        _terrainTexture = null;
        _terrainBitmap = null;
        _drawTexture = null;
    }

    // 黑灰地形模式：先鋪雷達外形的背景（透明度可調），貼圖只畫與外形相交的那一塊；換算與 MiniArena 相同，見 RadarTerrainView
    private void DrawTerrain(Angle cameraAzimuth)
    {
        if (!_terrainMode)
            return;
        var dl = ImGui.GetWindowDrawList();
        var c = _arena.Center;
        _view = new RadarTerrainView(_arena.ScreenCenter, new(c.X, c.Z), _arena.ScreenHalfSize / _arena.Bounds.Radius, cameraAzimuth.Rad, _terrainOrigin, _terrainSize);
        Span<Vector2> shape = stackalloc Vector2[RadarTerrainView.CircleSegments];
        var n = RadarShape(shape);
        var bg = _drawOpacity.BackgroundColor;
        if (_drawTexture is not { } tex)
        {
            if (_circle)
                dl.AddCircleFilled(_arena.ScreenCenter, _arena.ScreenHalfSize, bg, RadarTerrainView.CircleSegments);
            else
                dl.AddQuadFilled(shape[0], shape[1], shape[2], shape[3], bg);
            return;
        }
        // 地面與牆線底下不墊背景：貼圖那塊只畫貼圖（擋住像素自帶背景色與透明度），背景只鋪在外形落在貼圖範圍外的 4 塊
        Span<Vector2> screen = stackalloc Vector2[RadarTerrainView.CircleSegments + 4];
        Span<Vector2> uv = stackalloc Vector2[RadarTerrainView.CircleSegments + 4];
        var m = _view.ClipScreenPolygon(shape[..n], screen, uv);
        // 凸多邊形扇形切成四邊形（ImGui 照 0-1-2、0-2-3 拆兩個三角形）；奇數個頂點時最後一塊重複末點
        for (var i = 1; i + 1 < m; i += 2)
        {
            var j = Math.Min(i + 2, m - 1);
            dl.AddImageQuad(tex.Handle, screen[0], screen[i], screen[i + 1], screen[j], uv[0], uv[i], uv[i + 1], uv[j]);
        }
        if ((bg >> 24) == 0)
            return;
        // 關掉填色反鋸齒：否則各塊與貼圖相接處會多一條半透明細線
        ref var flags = ref dl.Flags;
        var saved = flags;
        flags &= ~ImDrawListFlags.AntiAliasedFill;
        try
        {
            for (var piece = 0; piece < 4; ++piece)
            {
                var k = _view.ClipOutsideTexture(shape[..n], piece, screen);
                if (k >= 3)
                    dl.AddConvexPolyFilled(ref screen[0], k, bg);
            }
        }
        finally
        {
            flags = saved;
        }
    }

    // 雷達外形的螢幕頂點：圓＝與 AddCircleFilled 同一組頂點；方＝場地正方形四角（世界軸向，跟著相機旋轉）。回頂點數。
    private int RadarShape(Span<Vector2> dst)
    {
        if (_circle)
        {
            RadarTerrainView.CirclePolygon(_arena.ScreenCenter, _arena.ScreenHalfSize, dst);
            return dst.Length;
        }
        var r = _arena.Bounds.Radius;
        var c = _view.Center;
        dst[0] = _view.WorldToScreen(c + new Vector2(-r, -r));
        dst[1] = _view.WorldToScreen(c + new Vector2(r, -r));
        dst[2] = _view.WorldToScreen(c + new Vector2(r, r));
        dst[3] = _view.WorldToScreen(c + new Vector2(-r, r));
        return 4;
    }

    // 平常沒有任何邊線；站在猜出來的危險區或面向凝視時沿雷達外緣畫一圈（取代舊畫法外框的危險色）
    private void DrawRadarEdge(uint color)
    {
        var dl = ImGui.GetWindowDrawList();
        var thickness = 2f * _config.ThicknessScale;
        if (_circle)
        {
            dl.AddCircle(_arena.ScreenCenter, _arena.ScreenHalfSize, color, RadarTerrainView.CircleSegments, thickness);
            return;
        }
        Span<Vector2> shape = stackalloc Vector2[4];
        RadarShape(shape);
        dl.AddQuad(shape[0], shape[1], shape[2], shape[3], color, thickness);
    }

    // 與 MiniArena.CardinalNames 相同，但字落在雷達外緣內側（黑灰地形模式沒有外圈邊距可放字）
    private void CardinalNamesInside()
    {
        var font = _config.CardinalsFontSize;
        var off = _arena.ScreenHalfSize - _arena.ScreenMarginSize * 0.5f - Math.Max(0f, font - 17f);
        var center = _arena.ScreenCenter;
        var offS = _arena.RotatedCoords(new(default, off));
        var offE = _arena.RotatedCoords(new(off, default));
        _arena.TextScreen(center - offS, "N", Colors.CardinalN, font);
        _arena.TextScreen(center + offS, "S", Colors.CardinalS, font);
        _arena.TextScreen(center + offE, "E", Colors.CardinalE, font);
        _arena.TextScreen(center - offE, "W", Colors.CardinalW, font);
    }

    private void RebuildBounds(Bitmap? bitmap, Bitmap.Rect view, float resolution)
    {
        ++_generation;
        _border.Clear();
        _borderEnds.Clear();
        if (_scroll)
        {
            // 顯示視窗與尋路視窗同大小、中心在 (_scrollX, _scrollY)；圖外的格子照樣算可走（與 AIHints.InitPathfindMap 一致）
            var halfW = (view.Right - view.Left) >> 1;
            var halfH = (view.Bottom - view.Top) >> 1;
            view = new(_scrollX - halfW, _scrollY - halfH, _scrollX + halfW, _scrollY + halfH);
        }
        if (_terrainMode)
        {
            // 半徑固定＝顯示範圍的一半：不跟著可走範圍變，比例不會在重建時忽大忽小
            _walls = false;
            _centerOffset = default;
            var r = Math.Max(_srcHalfWidth, _srcHalfHeight);
            _arena.Bounds = _circle ? new ArenaBoundsCircle(r) : new ArenaBoundsSquare(r);
            return;
        }
        if (bitmap != null && _srcRotation == default && BuildWalkableArea(bitmap, view, resolution) is (var poly, var radius, var offset))
        {
            _walls = true;
            _centerOffset = offset;
            _arena.Bounds = new ArenaBoundsCustom(radius, poly);
            var parts = poly.Parts;
            for (var i = 0; i < parts.Count; ++i)
            {
                var part = parts[i];
                AddBorderContour(part.Exterior);
                var holes = part.Holes;
                for (var j = 0; j < holes.Length; ++j)
                    AddBorderContour(part.Interior(holes[j]));
            }
            return;
        }
        _walls = false;
        _centerOffset = default;
        var bounds = new ArenaBoundsRect(_srcHalfWidth, _srcHalfHeight, _srcRotation);
        _arena.Bounds = bounds;
        AddBorderContour(CurveApprox.Rect(bounds.Orientation, _srcHalfWidth, _srcHalfHeight));
    }

    private void AddBorderContour(ReadOnlySpan<WDir> contour)
    {
        _border.AddRange(contour);
        _borderEnds.Add(_border.Count);
    }

    // 尋路視窗裡沒被障礙物圖擋住的格子 → 多邊形（相對於這些格子外接矩形的中心）。圖外的格子可走，與 AIHints.InitPathfindMap 一致。
    // 視窗裡沒有被擋的格子、或全部被擋時回 null（退回畫方框）。
    private static (RelSimplifiedComplexPolygon poly, float radius, WDir offset)? BuildWalkableArea(Bitmap bitmap, Bitmap.Rect view, float resolution)
    {
        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        var blocked = false;
        for (var y = view.Top; y < view.Bottom; ++y)
        {
            for (var x = view.Left; x < view.Right; ++x)
            {
                if (Blocked(bitmap, x, y))
                {
                    blocked = true;
                    continue;
                }
                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y);
                maxY = Math.Max(maxY, y);
            }
        }
        if (!blocked || maxX < minX)
            return null;

        // 每一列的每一段連續可走格各加一個矩形，交給 clipper 聯集
        var originX = (minX + maxX + 1) * 0.5f;
        var originY = (minY + maxY + 1) * 0.5f;
        var operand = new PolygonClipper.Operand();
        Span<WDir> quad = stackalloc WDir[4];
        for (var y = minY; y <= maxY; ++y)
        {
            var z0 = (y - originY) * resolution;
            var z1 = z0 + resolution;
            for (var x = minX; x <= maxX; ++x)
            {
                if (Blocked(bitmap, x, y))
                    continue;
                var start = x;
                while (x < maxX && !Blocked(bitmap, x + 1, y))
                    ++x;
                var x0 = (start - originX) * resolution;
                var x1 = (x + 1 - originX) * resolution;
                quad[0] = new(x0, z0);
                quad[1] = new(x1, z0);
                quad[2] = new(x1, z1);
                quad[3] = new(x0, z1);
                operand.AddContour((ReadOnlySpan<WDir>)quad);
            }
        }
        var poly = new PolygonClipper().Simplify(operand);
        if (poly.Parts.Count == 0)
            return null;
        var radius = Math.Max(maxX - minX + 1, maxY - minY + 1) * 0.5f * resolution;
        var viewCenterX = (view.Left + view.Right) * 0.5f;
        var viewCenterY = (view.Top + view.Bottom) * 0.5f;
        return (poly, radius, new WDir(originX - viewCenterX, originY - viewCenterY) * resolution);
    }

    private static bool Blocked(Bitmap bitmap, int x, int y) => x >= 0 && y >= 0 && x < bitmap.Width && y < bitmap.Height && bitmap[x, y];

    private void DrawContents(Actor pc)
    {
        ++_frame;
        var risk = DrawGuessedAOEs(pc);
        foreach (var gaze in _builder.GuessedGazes)
            risk |= GazeState(pc, gaze.Caster, gaze.Target, gaze.Shape, out _) == GazeFacing;

        if (_config.ShowBorder && !_terrainMode)
            DrawBorder(risk && _config.ShowBorderRisk ? Colors.Enemy : Colors.Border);
        else if (_config.ShowBorder && risk && _config.ShowBorderRisk)
            DrawRadarEdge(Colors.Enemy);
        if (_config.ShowCardinals && _terrainMode)
            CardinalNamesInside();
        else if (_config.ShowCardinals)
            _arena.CardinalNames();
        if (_config.ShowWaymarks)
            BossModule.DrawWaymarks(_arena, _ws, _terrainMode);

        DrawPartyMembers();

        foreach (var gaze in _builder.GuessedGazes)
        {
            var state = GazeState(pc, gaze.Caster, gaze.Target, gaze.Shape, out var eye);
            if (state == GazeNone)
                continue;
            // 與模組的凝視畫法（Components.GenericGaze）相同：眼睛圖示，玩家在範圍內時再畫出玩家面向的那一段弧
            Components.GenericGaze.DrawEye(EyeScreenPos(eye), state == GazeFacing);
            if (state == GazeOutOfRange)
                continue;
            _arena.PathArcTo(pc.Position, 1f, (pc.Rotation - 45f.Degrees()).Rad, (pc.Rotation + 45f.Degrees()).Rad);
            MiniArena.PathStroke(false, Colors.Enemy);
        }

        var targets = _hints.PotentialTargets;
        var count = targets.Count;
        if (_config.ShowMeleeRangeIndicator && _config.MeleeRangeIndicatorOnTarget)
            BossModule.DrawMeleeRangeOnTarget(_arena, _ws, pc, _terrainMode);
        else if (_config.ShowMeleeRangeIndicator)
        {
            for (var i = 0; i < count; ++i)
            {
                var a = targets[i].Actor;
                if (a.InCombat)
                {
                    _arena.ZoneDonut(a.Position, a.HitboxRadius + 2.6f, a.HitboxRadius + 2.9f, Colors.MeleeRangeIndicator);
                    break;
                }
            }
        }
        for (var i = 0; i < count; ++i)
            DrawActor(targets[i].Actor, Colors.Enemy, false);
        DrawActor(pc, Colors.PC, true);
    }

    // 回傳玩家是否站在任何一個猜出來的範圍裡。形狀與位置的取法逐項對齊 AIHintsBuilder.CalculateAutoHints。
    private bool DrawGuessedAOEs(Actor pc)
    {
        var risk = false;
        var live = 0;
        foreach (var aoe in _builder.GuessedAOEs)
        {
            if (aoe.Caster.CastInfo is not { } cast)
                continue;
            ++live;
            var isCharge = aoe.IsCharge;
            var origin = isCharge ? aoe.Caster.Position.Quantized() : cast.LocXZ;
            var end = isCharge ? cast.LocXZ : default;
            var rotation = cast.Rotation;
            ref var zone = ref CollectionsMarshal.GetValueRefOrAddDefault(_zones, aoe.Caster.InstanceID, out _);
            zone ??= new();
            if (zone.Generation != _generation || !ReferenceEquals(zone.Shape, aoe.Shape) || zone.Origin != origin || zone.End != end || zone.Rotation != rotation)
            {
                zone.Shape = aoe.Shape;
                zone.Origin = origin;
                zone.End = end;
                zone.Rotation = rotation;
                zone.Generation = _generation;
                zone.Triangles = Triangulate(aoe.Shape, origin, end, rotation, isCharge);
            }
            zone.Frame = _frame;
            if (zone.Triangles != null)
                _arena.Zone(zone.Triangles);
            else
                aoe.Shape.Draw(_arena, origin, rotation);
            risk |= isCharge ? pc.Position.InRect(origin, end, ((AOEShapeRect)aoe.Shape).HalfWidth) : aoe.Shape.Check(pc.Position, origin, rotation);
        }
        if (_zones.Count > live)
            foreach (var (id, zone) in _zones)
                if (zone.Frame != _frame)
                    _zones.Remove(id);
        return risk;
    }

    private List<RelTriangle>? Triangulate(AOEShape shape, WPos origin, WPos end, Angle rotation, bool isCharge)
    {
        var bounds = _arena.Bounds;
        var offset = origin - _arena.Center;
        if (isCharge)
            return (end - origin).LengthSq() < 0.01f ? _noTriangles : bounds.ClipAndTriangulateRect(offset, end - _arena.Center, ((AOEShapeRect)shape).HalfWidth);
        return shape switch
        {
            AOEShapeCircle s => bounds.ClipAndTriangulateCircle(offset, s.Radius),
            AOEShapeCone s => bounds.ClipAndTriangulateCone(offset, default, s.Radius, rotation + s.DirectionOffset, s.HalfAngle),
            AOEShapeDonut s => bounds.ClipAndTriangulateDonut(offset, s.InnerRadius, s.OuterRadius),
            AOEShapeRect s => bounds.ClipAndTriangulateRect(offset, rotation + s.DirectionOffset, s.LengthFront, s.LengthBack, s.HalfWidth),
            AOEShapeCross s => TriangulateCross(bounds, offset, (rotation + s.DirectionOffset).ToDirection(), s.Length, s.HalfWidth),
            _ => null
        };
    }

    // 十字的 12 個頂點，順序與 AOEShapeCross 的輪廓相同
    private static List<RelTriangle> TriangulateCross(ArenaBounds bounds, WDir offset, WDir dx, float length, float halfWidth)
    {
        var dy = dx.OrthoL();
        WDir xl = dx * length, xw = dx * halfWidth, yl = dy * length, yw = dy * halfWidth;
        Span<WDir> contour =
        [
            offset + xl - yw, offset + xw - yw, offset + xw - yl, offset - xw - yl, offset - xw - yw, offset - xl - yw,
            offset - xl + yw, offset - xw + yw, offset - xw + yl, offset + xw + yl, offset + xw + yw, offset + xl + yw
        ];
        return bounds.ClipAndTriangulate((ReadOnlySpan<WDir>)contour);
    }

    private const int GazeNone = 0, GazeOutOfRange = 1, GazeInRange = 2, GazeFacing = 3;

    // 眼睛位置與「在不在範圍內」的判定和 CalculateAutoHints 加禁止面向的條件相同；GazeNone＝讀條已結束
    private static int GazeState(Actor pc, Actor caster, Actor? target, AOEShape shape, out WPos eye)
    {
        eye = default;
        if (caster.CastInfo is not { } cast)
            return GazeNone;
        eye = target?.Position ?? cast.LocXZ;
        if (!shape.Check(pc.Position, eye, cast.Rotation))
            return GazeOutOfRange;
        return Components.GenericGaze.HitByEye(ref pc, new(eye)) ? GazeFacing : GazeInRange;
    }

    private Vector2 EyeScreenPos(WPos eye)
    {
        if (_arena.InBounds(eye))
            return _arena.WorldPositionToScreenPosition(eye);
        var dir = (eye - _arena.Center).Normalized();
        // 黑灰地形模式沒有外圈邊距：眼睛貼在外緣內側
        var radius = _terrainMode ? _arena.ScreenHalfSize - _arena.ScreenMarginSize * 0.5f : _arena.ScreenHalfSize + _arena.ScreenMarginSize * 0.5f;
        return _arena.ScreenCenter + _arena.RotatedCoords(dir.ToVec2()) * radius;
    }

    private void DrawBorder(uint color)
    {
        var dl = ImGui.GetWindowDrawList();
        var center = _arena.Center;
        var start = 0;
        var contours = _borderEnds.Count;
        for (var i = 0; i < contours; ++i)
        {
            var end = _borderEnds[i];
            for (var j = start; j < end; ++j)
                dl.PathLineTo(_arena.WorldPositionToScreenPosition(center + _border[j]));
            dl.PathStroke(color, ImDrawFlags.Closed, 2f);
            start = end;
        }
    }

    // 沒有元件能判斷誰和機制有關，所以隊友一律照「無關」處理：只在設定要求顯示時才畫，顏色規則與模組雷達相同
    private void DrawPartyMembers()
    {
        var showAll = _config.ShowIrrelevantPlayers;
        var focusId = _config.ShowFocusTargetPlayer || showAll ? _ws.Client.FocusTargetId : 0;
        if (!showAll && focusId == 0)
            return;
        for (var slot = 0; slot < PartyState.MaxAllies; ++slot)
        {
            var player = slot != PartyState.PlayerSlot ? _ws.Party[slot] : null;
            if (player == null || player.IsDead)
                continue;
            var isFocus = focusId != 0 && player.InstanceID == focusId;
            if (!showAll && !isFocus)
                continue;
            var color = Colors.PlayerGeneric;
            if (isFocus)
                color = Colors.Focus;
            else if (_config.ColorPlayersBasedOnRole)
                color = player.ClassCategory switch
                {
                    ClassCategory.Tank => Colors.Tank,
                    ClassCategory.Healer => Colors.Healer,
                    ClassCategory.Melee => Colors.Melee,
                    ClassCategory.Caster => Colors.Caster,
                    ClassCategory.PhysRanged => Colors.PhysRanged,
                    _ => color
                };
            DrawActor(player, color, false);
        }
    }

    // 與 MiniArena.Actor 相同，只是牆外的角色貼到最近的外框上時不經過 ArenaBoundsCustom.ClampToBounds（它每次呼叫都會配置）
    private void DrawActor(Actor actor, uint color, bool allowDeadAndUntargetable)
    {
        if (actor.IsDestroyed || !allowDeadAndUntargetable && (!actor.IsTargetable || actor.IsDead))
            return;
        var position = actor.Position;
        var c = _arena.Center;
        var inside = _terrainMode ? RadarTerrainView.InsideShape(new(position.X - c.X, position.Z - c.Z), _arena.Bounds.Radius, _circle) : _arena.InBounds(position);
        if (inside)
            _arena.ActorInsideBounds(position, actor.Rotation, color);
        else if (!_terrainMode) // 黑灰地形模式：雷達外的不畫、不夾到邊上
            _arena.ActorOutsideBounds(_walls ? ClampToBorder(position) : _arena.ClampToBounds(position), actor.Rotation, color);
    }

    private WPos ClampToBorder(WPos position)
    {
        var p = position - _arena.Center;
        var best = p;
        var bestDistSq = float.MaxValue;
        var start = 0;
        var contours = _borderEnds.Count;
        for (var i = 0; i < contours; ++i)
        {
            var end = _borderEnds[i];
            var a = _border[end - 1];
            for (var j = start; j < end; ++j)
            {
                var b = _border[j];
                var ab = b - a;
                var lenSq = ab.LengthSq();
                var t = lenSq > 0f ? Math.Clamp((p - a).Dot(ab) / lenSq, 0f, 1f) : 0f;
                var q = a + t * ab;
                var distSq = (q - p).LengthSq();
                if (distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    best = q;
                }
                a = b;
            }
            start = end;
        }
        return _arena.Center + best;
    }
}
