using BossMod.Pathfinding;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using System.Buffers;

namespace BossMod.Global.DeepDungeon;

// 小地圖的精細圖層（本人位置、怪、走過的路與看過的範圍）。純顯示：這裡不讀也不寫任何自動化決策用的狀態。
public abstract partial class AutoClear
{
    /// <summary>走過的路最多留幾點；滿了隔點抽掉一半並把間距加倍。</summary>
    private const int TrailCapacity = 2048;

    /// <summary>走過的路的取樣間距（碼）。</summary>
    private const float TrailSpacing = 2f;

    /// <summary>兩幀之間跳超過這個距離（碼）就當成傳送、斷開不連線。</summary>
    private const float TrailBreakDistance = 12f;

    private readonly MinimapOverlay _overlay = new(TrailCapacity);
    private readonly TrailRecorder _trail = new(TrailCapacity, TrailSpacing, TrailBreakDistance);
    private (DeepDungeonState.DungeonType Dungeon, byte Floor) _trailFloor;

    // 走過的路已經換算到第幾點、換算時用的是哪一份房間座標；兩者對不上就整份重算
    private int _trailConverted;
    private int _trailConvertedVersion = -1;
    private ulong _trailLayoutSig;

    /// <summary>
    /// 世界座標→小地圖的房號與格內偏移。寶箱、埋藏寶藏、怪、本人與走過的路全走這一支，畫出來才會彼此對得上。
    /// </summary>
    /// <returns>離所有房間都超過 <see cref="RoomTolerance"/>、或那一格沒有中心座標時回 false。</returns>
    private bool TryPlaceOnMinimap(WPos p, float limit, out int room, out Vector2 offset, out bool clamped)
    {
        room = NearestRoom(p, RoomTolerance);
        if (room < 0 || RoomCenters[room] is not WPos center)
        {
            room = -1;
            offset = default;
            clamped = false;
            return false;
        }
        var d = p - center;
        offset = MinimapGeometry.CellOffset(d.X, d.Z, limit, out clamped);
        return true;
    }

    /// <summary>每幀記一次本人位置。只記世界座標、不問房間座標校驗（那一支有副作用，不能在小地圖關著時多跑）。</summary>
    private void RecordTrail()
    {
        if (BetweenFloors || Palace.DungeonId == DeepDungeonState.DungeonType.None || World.Party.Player() is not { } player)
            return;
        var key = (Palace.DungeonId, Palace.Floor);
        if (key != _trailFloor)
        {
            _trailFloor = key;
            ClearTrail();
        }
        _trail.Observe(player.PosRot.X, player.PosRot.Z);
    }

    private void ClearTrail()
    {
        LogTerrainAlignment();
        _trail.Clear();
        _overlay.Fog.Clear();
        _overlay.TrailCount = 0;
        _trailConverted = 0;
        _trailConvertedVersion = -1;
        // 雷達地形跟著走過的路一起換層：貼圖釋放、看過的範圍丟掉，下一幀照新樓層重建
        ReleaseRadarTerrain();
        _terrainStatusLogged = 0;
    }

    /// <summary>重填小地圖精細圖層；座標校驗沒過就整份標成不可用。</summary>
    private MinimapOverlay UpdateMinimapOverlay(Actor player, RoomCoordState coords)
    {
        var o = _overlay;
        o.Valid = coords == RoomCoordState.Ok;
        o.Mobs.Clear();
        o.TerrainStatus = RadarTerrainStatus.Off;
        o.TerrainTexture = null;
        o.TerrainReveal = null;
        if (!o.Valid)
        {
            o.PlayerPlaced = false;
            return o;
        }

        o.PlayerPlaced = TryPlaceOnMinimap(player.Position, Minimap.CellHalfPixels, out o.PlayerRoom, out o.PlayerOffset, out _);
        o.PlayerWorld = new(player.Position.X, player.Position.Z);
        o.Trail = _trail;
        o.RoomTolerance = RoomTolerance;
        for (var i = 0; i < o.RoomCentersWorld.Length; ++i)
            o.RoomCentersWorld[i] = RoomCenters[i] is WPos c ? new(c.X, c.Z) : new(float.NaN);
        if (Config.MinimapRadar)
            UpdateRadarTerrain(player);

        if (Config.MinimapShowMobs)
            CollectMobSpots(player);

        if (Config.MinimapExploredTrail)
            SyncTrail();
        return o;
    }

    // 篩選條件與 UpdateRoomEnemies 相同，格子上的數字和點數才會一致
    private void CollectMobSpots(Actor player)
    {
        const float limit = Minimap.CellHalfPixels - 2f;
        var mobs = _overlay.Mobs;
        foreach (var a in World.Actors)
        {
            if (a.Type != ActorType.Enemy || a.IsAlly || !a.IsTargetable || a.IsDeadOrDestroyed)
                continue;
            if (!TryPlaceOnMinimap(a.Position, limit, out var room, out var off, out var clamped))
                continue;
            var engagement = a.TargetID == player.InstanceID ? MobEngagement.TargetingYou
                : a.InCombat || a.AggroPlayer ? MobEngagement.InCombat
                : MobEngagement.Idle;
            mobs.Add(new(room, off, clamped, MobAggroData.Lookup(a.NameID), engagement, a.Rotation.Rad, a.Name, new Vector2(a.Position.X, a.Position.Z)));
        }
    }

    private void SyncTrail()
    {
        var o = _overlay;
        var sig = RoomLayoutSignature();
        if (sig != _trailLayoutSig || _trail.Version != _trailConvertedVersion)
        {
            _trailLayoutSig = sig;
            _trailConvertedVersion = _trail.Version;
            _trailConverted = 0;
            o.Fog.Clear();
        }

        var revealPx = Minimap.FogRevealYalms * MinimapGeometry.PixelsPerYalm;
        var n = Math.Min(_trail.Count, o.TrailGrid.Length);
        for (var i = _trailConverted; i < n; ++i)
        {
            o.TrailBreak[i] = _trail.IsBreak(i);
            if (TryPlaceOnMinimap(new WPos(_trail.X(i), _trail.Z(i)), Minimap.CellHalfPixels, out var room, out var off, out _))
            {
                var g = MinimapGeometry.GridPoint(room, off);
                o.TrailGrid[i] = g;
                o.Fog.Reveal(g, revealPx);
            }
            else
            {
                o.TrailGrid[i] = new Vector2(float.NaN);
            }
        }
        _trailConverted = n;
        o.TrailCount = n;
    }

    #region 雷達地形

    /// <summary>「只畫看過的地形」從走過的路往外亮多遠（碼）：走過房間中央大致亮出整間房與門口，又不會隔著厚牆亮到隔壁通道。</summary>
    private const float RadarRevealYalms = 15f;

    /// <summary>看過範圍遮罩的格子邊長（碼）＝障礙圖 2×2 像素。</summary>
    private const float RadarRevealCell = 1f;

    private ObstacleMapDatabase.Entry? _terrainEntry;
    private Bitmap? _terrainBitmap;
    private IDalamudTextureWrap? _terrainTexture;
    private TerrainRevealMask? _terrainReveal;
    private int _terrainRevealConverted;
    private int _terrainRevealTrailVersion = -1;
    // 本層已經印過哪些「退回房間格子」的原因（位元＝RadarTerrainStatus）
    private int _terrainStatusLogged;

    private void UpdateRadarTerrain(Actor player)
    {
        var o = _overlay;
        o.TerrainStatus = ResolveRadarTerrain(player);
        if (o.TerrainStatus != RadarTerrainStatus.Ready)
        {
            LogTerrainFallback(o.TerrainStatus);
            return;
        }
        o.TerrainTexture = _terrainTexture;
        o.TerrainOrigin = new(_terrainEntry!.Origin.X, _terrainEntry.Origin.Z);
        o.TerrainSize = new Vector2(_terrainBitmap!.Width, _terrainBitmap.Height) * _terrainBitmap.PixelSize;
        if (Config.MinimapRadarSeenOnly)
        {
            SyncTerrainReveal();
            o.TerrainReveal = _terrainReveal;
        }
    }

    private RadarTerrainStatus ResolveRadarTerrain(Actor player)
    {
        var (entry, data) = _obstacles.Find(player.PosRot.XYZ());
        if (entry == null || data == null)
            return RadarTerrainStatus.NoMap;
        if (data.PixelSize != 0.5f)
            return RadarTerrainStatus.WrongResolution;
        if (!ReferenceEquals(entry, _terrainEntry))
        {
            ReleaseRadarTerrain();
            _terrainEntry = entry;
            _terrainBitmap = data;
            _terrainTexture = BuildTerrainTexture(entry, data);
            _terrainReveal = new(new(entry.Origin.X, entry.Origin.Z), new Vector2(data.Width, data.Height) * data.PixelSize, RadarRevealCell);
        }
        return _terrainTexture != null ? RadarTerrainStatus.Ready : RadarTerrainStatus.Failed;
    }

    /// <summary>失敗回 null（記一行 Warning）；同一張圖在這一層不重試，因為 <see cref="_terrainEntry"/> 已經記下了。</summary>
    private static IDalamudTextureWrap? BuildTerrainTexture(ObstacleMapDatabase.Entry entry, Bitmap data)
    {
        var n = data.Width * data.Height;
        var buf = ArrayPool<uint>.Shared.Rent(n);
        try
        {
            TerrainTexels.Fill(data.Pixels, data.Width, data.Height, data.BytesPerRow, buf.AsSpan(0, n));
            var tex = Service.Texture.CreateFromRaw(RawImageSpecification.Rgba32(data.Width, data.Height), MemoryMarshal.AsBytes(buf.AsSpan(0, n)), $"BMR DD radar {entry.Filename}");
            Service.Logger.Information($"[DD] 雷達地形圖：載入 {entry.Filename}（{data.Width}×{data.Height} 像素、每像素 {data.PixelSize} 碼）");
            return tex;
        }
        catch (Exception ex)
        {
            Service.Logger.Warning($"[DD] 雷達地形圖：{entry.Filename} 建貼圖失敗，這一層雷達改用房間格子畫法：{ex.Message}");
            return null;
        }
        finally
        {
            ArrayPool<uint>.Shared.Return(buf);
        }
    }

    // 遮罩只會變大：抽稀或清空後從頭重掃一次即可（清空時遮罩本身已經整份丟掉）
    private void SyncTerrainReveal()
    {
        var mask = _terrainReveal!;
        if (_trail.Version != _terrainRevealTrailVersion)
        {
            _terrainRevealTrailVersion = _trail.Version;
            _terrainRevealConverted = 0;
        }
        var n = _trail.Count;
        for (var i = _terrainRevealConverted; i < n; ++i)
            mask.Reveal(new Vector2(_trail.X(i), _trail.Z(i)), RadarRevealYalms);
        _terrainRevealConverted = n;
    }

    private void ReleaseRadarTerrain()
    {
        _terrainTexture?.Dispose();
        _terrainTexture = null;
        _terrainEntry = null;
        _terrainBitmap = null;
        _terrainReveal = null;
        _terrainRevealConverted = 0;
        _terrainRevealTrailVersion = -1;
        _overlay.TerrainTexture = null;
        _overlay.TerrainReveal = null;
        _overlay.TerrainStatus = RadarTerrainStatus.Off;
    }

    private void LogTerrainFallback(RadarTerrainStatus status)
    {
        var bit = 1 << (int)status;
        if ((_terrainStatusLogged & bit) != 0)
            return;
        _terrainStatusLogged |= bit;
        var (entry, data) = _obstacles.Find(World.Party.Player()?.PosRot.XYZ() ?? default);
        Service.Logger.Information($"[DD] 雷達地形圖：樓層 {Palace.Floor} 退回房間格子畫法（{status}）、區域 {World.CurrentZone}.{World.CurrentCFCID}、圖 {entry?.Filename ?? "無"}、每像素 {data?.PixelSize.ToString("f2") ?? "-"} 碼");
    }

    /// <summary>
    /// 換層時記一行：本層走過的路有幾點落在障礙圖的「擋住」像素上。障礙圖是國際服資料，
    /// 這一行是台服版面對不對得上的實機證據（對得上時應該接近 0）。
    /// </summary>
    private void LogTerrainAlignment()
    {
        if (_terrainBitmap is not { } data || _terrainEntry is not { } entry || _trail.Count < 10)
            return;
        int inside = 0, blocked = 0;
        for (var i = 0; i < _trail.Count; ++i)
        {
            var x = (int)MathF.Floor((_trail.X(i) - entry.Origin.X) / data.PixelSize);
            var y = (int)MathF.Floor((_trail.Z(i) - entry.Origin.Z) / data.PixelSize);
            if ((uint)x >= (uint)data.Width || (uint)y >= (uint)data.Height)
                continue;
            ++inside;
            if (data[x, y])
                ++blocked;
        }
        Service.Logger.Information($"[DD] 雷達地形對位（剛清掉的那一層）：圖 {entry.Filename}，走過的路 {_trail.Count} 點、在圖內 {inside} 點、落在擋住的像素上 {blocked} 點");
    }

    #endregion

    /// <summary>目前房間座標（含歸屬容許誤差）的指紋；換面或重載時會變，走過的路就要整份重算。</summary>
    private ulong RoomLayoutSignature()
    {
        var h = 14695981039346656037ul;
        for (var i = 0; i < RoomCenters.Length; ++i)
        {
            if (RoomCenters[i] is WPos c)
            {
                h = (h ^ BitConverter.SingleToUInt32Bits(c.X)) * 1099511628211ul;
                h = (h ^ BitConverter.SingleToUInt32Bits(c.Z)) * 1099511628211ul;
            }
            else
            {
                h = (h ^ 0xFFFFFFFFu) * 1099511628211ul;
            }
        }
        return (h ^ BitConverter.SingleToUInt32Bits(RoomTolerance)) * 1099511628211ul;
    }
}
