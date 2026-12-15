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
        _overlay.Cairns.Clear();
        _overlay.Traps.Clear();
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
        o.TerrainConnectivity = RadarConnectivity.Off;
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
        {
            UpdateRadarTerrain(player);
            if (o.TerrainStatus == RadarTerrainStatus.Ready)
                CollectRadarSpots();
        }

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
        var inPotd = Palace.DungeonId == DeepDungeonState.DungeonType.POTD;
        foreach (var a in World.Actors)
        {
            if (a.Type != ActorType.Enemy || a.IsAlly || !a.IsTargetable || a.IsDeadOrDestroyed)
                continue;
            if (!TryPlaceOnMinimap(a.Position, limit, out var room, out var off, out var clamped))
                continue;
            var engagement = a.TargetID == player.InstanceID ? MobEngagement.TargetingYou
                : a.InCombat || a.AggroPlayer ? MobEngagement.InCombat
                : MobEngagement.Idle;
            // 偵測範圍與繞怪同一個半徑（AggroShapeRadius）；已進戰鬥的不畫
            var shapeR = AggroShapeRadius(a, Config.AggroAvoidRadius, inPotd, out var kind, out _, out _);
            var detect = engagement == MobEngagement.Idle ? shapeR : 0f;
            float nearR = 0f, nearHalf = 0f;
            if (detect > 0f && kind == MobAggroKind.Sight && SightNearCone(a, detect, out var nr, out var nh))
                (nearR, nearHalf) = (nr, nh.Rad);
            mobs.Add(new(room, off, clamped, kind, engagement, a.Rotation.Rad, a.Name, new Vector2(a.Position.X, a.Position.Z), detect, nearR, nearHalf));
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
        o.TerrainConnectivity = _connStatus;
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
            _terrainReveal = new(new(entry.Origin.X, entry.Origin.Z), new Vector2(data.Width, data.Height) * data.PixelSize, RadarRevealCell);
        }
        // 連通（房間旗標、版面）變了才重建貼圖；同一個鍵建失敗就不重試
        if (UpdateConnectivityKey())
            RebuildTerrainTexture(_terrainEntry!, _terrainBitmap!);
        return _terrainTexture != null ? RadarTerrainStatus.Ready : RadarTerrainStatus.Failed;
    }

    #region 雷達地形：依本層連通裁剪

    // 每間房：不存在＝0，存在＝0x100｜四向連通位元；揭開房間（Revealed）不影響裁剪，不算進來
    private readonly ushort[] _connKey = new ushort[DeepDungeonState.NumRooms];
    private int _connKeyFace = int.MinValue;
    private RadarConnectivity _connStatus = RadarConnectivity.Off;

    /// <summary>算這一幀的連通鍵；跟上次不同（或還沒建過）回 true 並記下。不配置。</summary>
    private bool UpdateConnectivityKey()
    {
        var face = _hallMode ? -2 : _activeFace;
        var changed = face != _connKeyFace;
        _connKeyFace = face;
        for (var i = 0; i < _connKey.Length; ++i)
        {
            var f = (ushort)Palace.Rooms[i];
            var k = (byte)f == 0 ? (ushort)0 : (ushort)(0x100 | f & 0xF);
            if (k != _connKey[i])
            {
                _connKey[i] = k;
                changed = true;
            }
        }
        return changed;
    }

    private void RebuildTerrainTexture(ObstacleMapDatabase.Entry entry, Bitmap data)
    {
        _terrainTexture?.Dispose();
        _terrainTexture = null;
        var n = data.Width * data.Height;
        var walk = ArrayPool<byte>.Shared.Rent(n);
        var work = ArrayPool<byte>.Shared.Rent(n);
        var queue = ArrayPool<int>.Shared.Rent(n);
        var dist = ArrayPool<int>.Shared.Rent(n);
        try
        {
            _connStatus = ComputeConnectivity(entry, data, walk.AsSpan(0, n), work.AsSpan(0, n), queue.AsSpan(0, n), dist.AsSpan(0, n),
                out var seals, out var room, out var result, out var moved, out var stayed, out var trimOn);
            var applied = _connStatus == RadarConnectivity.Applied;
            _terrainTexture = BuildTerrainTexture(entry, data, applied ? walk.AsSpan(0, n) : default, applied);
            var kept = 0;
            if (applied)
                foreach (var v in walk.AsSpan(0, n))
                    kept += v;
            Service.Logger.Information($"[DD] 雷達地形連通：樓層 {Palace.Floor}、版面 {FaceName()}、{_connStatus}（{result}，房號 {room}）、封口 {seals}（補封：{(trimOn ? $"移到門口 {moved}、維持原樣 {stayed}" : $"維持原樣 {stayed}（此迷宮未啟用收口）")}）、保留可走像素 {(applied ? kept.ToString() : "-")}／{n}");
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(walk);
            ArrayPool<byte>.Shared.Return(work);
            ArrayPool<int>.Shared.Return(queue);
            ArrayPool<int>.Shared.Return(dist);
        }
    }

    // 補封的口（沒記自己門口的那一側）收到房間的門口只在雷達做；AutoClear 動態牆照舊用 CollectSeals 的原位置。
    // 只在死者宮殿收：天之御柱、正統優雷卡校準時有少數口會切進房間，沒錄影能驗之前照畫殘段
    private RadarConnectivity ComputeConnectivity(ObstacleMapDatabase.Entry entry, Bitmap data, Span<byte> walk, Span<byte> work, Span<int> queue, Span<int> dist,
        out int sealCount, out int room, out TerrainConnectivity.Result result, out int moved, out int stayed, out bool trimOn)
    {
        sealCount = 0;
        room = -1;
        moved = stayed = 0;
        trimOn = Palace.DungeonId == DeepDungeonState.DungeonType.POTD;
        result = TerrainConnectivity.Result.Ok;
        if (_hallMode)
            return RadarConnectivity.Hall;
        var face = ActiveFace;
        if (face == null)
            return RadarConnectivity.Mismatch;
        Span<ushort> rooms = stackalloc ushort[DeepDungeonState.NumRooms];
        Span<Vector2> centers = stackalloc Vector2[DeepDungeonState.NumRooms];
        Span<TerrainConnectivity.Door> doors = stackalloc TerrainConnectivity.Door[DeepDungeonState.NumRooms * 4];
        Span<TerrainConnectivity.Seal> seals = stackalloc TerrainConnectivity.Seal[DeepDungeonState.NumRooms * 4];
        Span<TerrainConnectivity.SealSource> sources = stackalloc TerrainConnectivity.SealSource[DeepDungeonState.NumRooms * 4];
        FillSealInputs(face, rooms, centers, doors);
        sealCount = TerrainConnectivity.CollectSeals(rooms, doors, centers, seals, true, out _, out _, sources);
        var origin = new Vector2(entry.Origin.X, entry.Origin.Z);
        if (trimOn)
        {
            result = TerrainConnectivity.ComputeTrimmed(data.Pixels, data.Width, data.Height, data.BytesPerRow, origin, data.PixelSize,
                seals[..sealCount], sources[..sealCount], rooms, centers, walk, work, queue, dist, out room, out moved, out stayed);
        }
        else
        {
            result = TerrainConnectivity.Compute(data.Pixels, data.Width, data.Height, data.BytesPerRow, origin, data.PixelSize, seals[..sealCount], rooms, centers, walk, queue, out room);
            foreach (var src in sources[..sealCount])
                stayed += src.Fallback ? 1 : 0;
        }
        return result switch
        {
            TerrainConnectivity.Result.Ok => RadarConnectivity.Applied,
            TerrainConnectivity.Result.NoRooms => RadarConnectivity.NoRoomFlags,
            _ => RadarConnectivity.Mismatch,
        };
    }

    #endregion

    #region 雷達上的石塚與陷阱

    // 再生石塚／燈籠／裝置（EObj 2007187、2009506、2013286、2014755；台服 EObjName 前三列＝再生石塚、再生燈籠、再生裝置）
    private static readonly HashSet<uint> RadarReturnOIDs = [0x1EA093, 0x1EA9A2, 0x1EB866, 0x1EBE23];

    /// <summary>
    /// 物件表裡看到的傳送／再生石塚與全景照出的陷阱，換層前都記住（物件離開物件表後仍畫在記下的位置）；踩過的陷阱每幀照抄。
    /// </summary>
    /// <remarks>只抄世界座標，不留任何 Actor 參考。天之御柱的假傳送燈籠（<see cref="_fakeExits"/>）不畫。</remarks>
    private void CollectRadarSpots()
    {
        var o = _overlay;
        foreach (var a in World.Actors)
        {
            var oid = a.OID;
            var isPassage = oid is (uint)OID.CairnPalace or (uint)OID.BeaconHoH or (uint)OID.PylonEO or (uint)OID.PylonPT;
            var isReturn = !isPassage && RadarReturnOIDs.Contains(oid);
            if (isPassage || isReturn)
            {
                if (!_fakeExits.Contains(a.InstanceID))
                    RememberSpot(o.Cairns, new(a.Position.X, a.Position.Z), oid, isReturn, 2f);
            }
            else if (RevealedTrapOIDs.Contains(oid))
            {
                RememberSpot(o.Traps, new(a.Position.X, a.Position.Z), oid, false, 1f);
            }
        }
        o.SpentTraps.Clear();
        foreach (var t in _triggeredTraps)
            o.SpentTraps.Add(new(t.X, t.Z));
    }

    private static void RememberSpot(List<RadarSpot> list, Vector2 pos, uint oid, bool flag, float sameWithin)
    {
        foreach (var s in list)
            if (s.Oid == oid && Vector2.DistanceSquared(s.World, pos) <= sameWithin * sameWithin)
                return;
        if (list.Count < 64)
            list.Add(new(pos, oid, flag));
    }

    #endregion

    /// <summary>失敗回 null（記一行 Warning）；同一張圖在這一層不重試，因為 <see cref="_terrainEntry"/> 已經記下了。</summary>
    /// <param name="walk">裁剪後的可走格（<paramref name="filtered"/> 為真時才用）。</param>
    private static IDalamudTextureWrap? BuildTerrainTexture(ObstacleMapDatabase.Entry entry, Bitmap data, ReadOnlySpan<byte> walk, bool filtered)
    {
        var n = data.Width * data.Height;
        var buf = ArrayPool<uint>.Shared.Rent(n);
        try
        {
            if (filtered)
                TerrainTexels.Fill(walk, data.Width, data.Height, buf.AsSpan(0, n));
            else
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
        _connKeyFace = int.MinValue;
        _connStatus = RadarConnectivity.Off;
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
