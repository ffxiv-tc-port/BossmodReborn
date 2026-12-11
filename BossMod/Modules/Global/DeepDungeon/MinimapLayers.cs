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
        _trail.Clear();
        _overlay.Fog.Clear();
        _overlay.TrailCount = 0;
        _trailConverted = 0;
        _trailConvertedVersion = -1;
    }

    /// <summary>重填小地圖精細圖層；座標校驗沒過就整份標成不可用。</summary>
    private MinimapOverlay UpdateMinimapOverlay(Actor player, RoomCoordState coords)
    {
        var o = _overlay;
        o.Valid = coords == RoomCoordState.Ok;
        o.Mobs.Clear();
        if (!o.Valid)
        {
            o.PlayerPlaced = false;
            return o;
        }

        o.PlayerPlaced = TryPlaceOnMinimap(player.Position, Minimap.CellHalfPixels, out o.PlayerRoom, out o.PlayerOffset, out _);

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
            mobs.Add(new(room, off, clamped, MobAggroData.Lookup(a.NameID), engagement, a.Rotation.Rad, a.Name));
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
