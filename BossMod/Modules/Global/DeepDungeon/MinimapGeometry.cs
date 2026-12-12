namespace BossMod.Global.DeepDungeon;

/// <summary>
/// 深牢小地圖的純幾何：世界座標→格內像素、5×5 網格像素、雷達視圖的換算。
/// </summary>
/// <remarks>
/// 本檔不碰 ImGui、遊戲或 WorldState，探針可以直接編譯它。
/// 「網格像素」＝整張 5×5 地圖在縮放 1 時的像素座標，左上角是 (0,0)、右下角是 (440,440)。
/// </remarks>
public static class MinimapGeometry
{
    public const int GridCells = 5;

    /// <summary>一個房間格子的邊長（像素）。</summary>
    public const float CellPixels = 88f;

    public const float CellHalfPixels = CellPixels * 0.5f;

    public const float GridPixels = CellPixels * GridCells;

    /// <summary>
    /// 房間格子的像素／碼換算。房間中心的實測間距在 55~68y 之間跳，所以這是近似值；
    /// 超出格子的部分由 <see cref="CellOffset"/> 夾在格內——寧可貼邊，也不要溢出到隔壁格讓人以為在別間房。
    /// </summary>
    public const float PixelsPerYalm = CellPixels / 55f;

    /// <summary>一格房間在小地圖上代表的碼數；雷達的世界座標視圖用它換算「橫向幾格房間」。</summary>
    public const float RoomYalms = CellPixels / PixelsPerYalm;

    /// <summary>
    /// 相對房間中心的世界位移（碼）→相對格子中心的像素偏移，夾在 ±<paramref name="limit"/> 內。
    /// 世界 +X＝東＝畫面右、+Z＝南＝畫面下。
    /// </summary>
    /// <param name="clamped">真＝實際位置超出格子、被夾到邊上（畫出來的位置只是近似）。</param>
    public static Vector2 CellOffset(float dx, float dz, float limit, out bool clamped)
    {
        var off = new Vector2(dx * PixelsPerYalm, dz * PixelsPerYalm);
        clamped = MathF.Abs(off.X) > limit || MathF.Abs(off.Y) > limit;
        return Vector2.Clamp(off, new Vector2(-limit), new Vector2(limit));
    }

    /// <summary>
    /// 整張小地圖跟著字級縮放的倍率（出廠字級 16px＝1，GetFontSize 已含 GlobalScale）。取整到格子是整數像素，
    /// 否則 ImGui 換行時的取整會讓逐格排版和 <see cref="MinimapView"/> 的換算差出一兩像素、點擊對不上格子。
    /// </summary>
    public static float PixelScale(float fontSize) => MathF.Max(1f, MathF.Round(CellPixels * fontSize / 16f)) / CellPixels;

    /// <summary>房號＋格內偏移→網格像素。房號＝5×row+col。</summary>
    public static Vector2 GridPoint(int room, Vector2 cellOffset)
        => new Vector2(room % GridCells * CellPixels + CellHalfPixels, room / GridCells * CellPixels + CellHalfPixels) + cellOffset;

    /// <summary>網格像素落在哪一格；在網格外回 -1。</summary>
    public static int RoomAtGridPoint(Vector2 p)
    {
        if (!(p.X >= 0f && p.Y >= 0f && p.X < GridPixels && p.Y < GridPixels))
            return -1;
        return (int)(p.Y / CellPixels) * GridCells + (int)(p.X / CellPixels);
    }

    /// <summary>
    /// 面向角（BMR 慣例：0＝朝南、π/2＝朝東）→畫面上的單位向量。
    /// </summary>
    public static Vector2 FacingOnMap(float rotationRad) => new(MathF.Sin(rotationRad), MathF.Cos(rotationRad));

    /// <summary>
    /// 世界座標（X,Z）最近的房間中心；中心是 NaN 的房間不算，全都超過 <paramref name="maxDistance"/> 回 -1。
    /// </summary>
    public static int NearestRoomCenter(Vector2 world, ReadOnlySpan<Vector2> centers, float maxDistance)
    {
        if (!float.IsFinite(world.X) || !float.IsFinite(world.Y) || !(maxDistance > 0f))
            return -1;
        var best = -1;
        var bestSq = maxDistance * maxDistance;
        for (var i = 0; i < centers.Length; ++i)
        {
            var c = centers[i];
            if (!float.IsFinite(c.X) || !float.IsFinite(c.Y))
                continue;
            var dsq = Vector2.DistanceSquared(c, world);
            if (dsq < bestSq)
            {
                bestSq = dsq;
                best = i;
            }
        }
        return best;
    }

    /// <summary>
    /// 小地圖要當成「地圖上有」的寶箱數＝本層累積看過的數量扣掉本層已開的數量。
    /// </summary>
    /// <remarks>
    /// 已開數另外記、不從累積值裡扣：累積值每幀和遊戲清單取大值，遊戲清單有時開完還列著那一箱，扣掉的下一幀就被補回來。
    /// </remarks>
    public static int ChestsNotOpened(int seen, int opened) => Math.Max(0, seen - Math.Max(0, opened));

    /// <summary>
    /// 開過的寶箱要記在哪一格：開箱者（箱子旁的隊員）在遊戲裡回報的房號優先，認不得才退回最近房間中心；都沒有回 -1。
    /// </summary>
    /// <remarks>
    /// 「地圖上有」的計數用的是遊戲寶箱清單的房號，隊員房號是同一套；最近中心用的是表上的錄製站位，會把箱子算到隔壁格。
    /// 開箱者房號已知時刻意不改扣最近中心那格：那格的計數可能是另一個還沒開的箱，殘留一個標記可以接受、抹掉該有的箱不行。
    /// 房號 0 與四角不可能是房間（遊戲的「不在任何房間」-1 同步時被壓成 0），視同不知道。
    /// </remarks>
    public static int OpenedChestRoom(int openerRoom, int nearestRoom, out bool byOpener)
    {
        byOpener = openerRoom is > 0 and < GridCells * GridCells and not (4 or 20 or 24);
        return byOpener ? openerRoom : nearestRoom;
    }

    /// <summary>金／銀寶箱（寶箱型別槽 1／2）收到的 EObj 動畫是不是「開了」。</summary>
    /// <remarks>
    /// 契約：開出東西的那一刻送一次 (0x10, 0x20)，同時變成不可選取、約 5 秒後消失；魔陶器已滿放回寶箱時不送、箱子照舊可開。
    /// 刻意不收銅寶箱（槽 0）：它是 Treasure 類，有自己的開寶箱封包與已開位元。
    /// </remarks>
    public static bool IsCofferOpenAnimation(int slot, ushort p1, ushort p2) => slot is 1 or 2 && p1 == 0x10 && p2 == 0x20;

    /// <summary>
    /// 存在的房間中心（NaN 不算）外擴 <paramref name="margin"/> 碼的外框；一間都沒有回 false。
    /// </summary>
    public static bool FloorBounds(ReadOnlySpan<Vector2> centers, float margin, out Vector2 min, out Vector2 max)
    {
        min = new(float.MaxValue);
        max = new(float.MinValue);
        var any = false;
        foreach (var c in centers)
        {
            if (!float.IsFinite(c.X) || !float.IsFinite(c.Y))
                continue;
            min = Vector2.Min(min, c);
            max = Vector2.Max(max, c);
            any = true;
        }
        if (!any)
            return false;
        min -= new Vector2(margin);
        max += new Vector2(margin);
        return true;
    }

    /// <summary>
    /// 扇形（面向 <paramref name="rotationRad"/>、半角 <paramref name="halfAngleRad"/>，BMR 慣例 0＝朝南）在小地圖畫面上的弧角範圍，
    /// 給 ImGui <c>PathArcTo</c>（畫面角 0＝右、π/2＝下）。
    /// </summary>
    public static (float Min, float Max) ConeScreenArc(float rotationRad, float halfAngleRad)
    {
        var mid = MathF.PI * 0.5f - rotationRad;
        return (mid - halfAngleRad, mid + halfAngleRad);
    }

    /// <summary>
    /// 從 <paramref name="from"/> 起找下一段可以連成折線的點：連續、都放得上地圖（不是 NaN）、中間沒有斷點，且至少 2 點。
    /// </summary>
    /// <returns>找不到就回 false；<paramref name="from"/> 會推進到這一段之後。</returns>
    public static bool NextTrailRun(ReadOnlySpan<Vector2> points, ReadOnlySpan<bool> breaks, ref int from, out int start, out int count)
    {
        var n = Math.Min(points.Length, breaks.Length);
        while (from < n)
        {
            if (!float.IsFinite(points[from].X))
            {
                ++from;
                continue;
            }
            var end = from + 1;
            while (end < n && float.IsFinite(points[end].X) && !breaks[end])
                ++end;
            start = from;
            count = end - from;
            from = end;
            if (count >= 2)
                return true;
        }
        start = count = 0;
        return false;
    }
}

/// <summary>
/// 地圖座標→螢幕座標。整張地圖模式＝原點對齊；雷達模式＝以 <see cref="Focus"/> 為中心放大。
/// </summary>
/// <param name="Zoom">地圖座標→螢幕像素的倍率（已含 <paramref name="Scale"/>）。</param>
/// <param name="Scale">字級倍率：圖示、線寬、文字偏移乘它；雷達放大不影響它。</param>
/// <param name="IsWorld">
/// 真＝地圖座標是世界座標（X,Z），<see cref="Zoom"/> 是螢幕像素／碼；假＝網格像素。
/// 兩種座標不可混用：世界視圖裡沒有「格子」，格內偏移換出來的點會畫錯位置。
/// </param>
public readonly record struct MinimapView(Vector2 Origin, Vector2 Size, Vector2 Focus, float Zoom, float Scale, bool IsWorld = false)
{
    public static MinimapView Whole(Vector2 origin, float scale)
    {
        scale = scale > 0f ? scale : 1f;
        return new(origin, new Vector2(MinimapGeometry.GridPixels * scale), new Vector2(MinimapGeometry.GridPixels * 0.5f), scale, scale);
    }

    /// <param name="visibleRooms">視窗寬度內要看得到幾格房間（2..5）。</param>
    public static MinimapView Radar(Vector2 origin, Vector2 focus, float visibleRooms, float scale)
    {
        scale = scale > 0f ? scale : 1f;
        return new(origin, new Vector2(MinimapGeometry.GridPixels * scale), focus, scale * MinimapGeometry.GridCells / Math.Clamp(visibleRooms, 2f, 5f), scale);
    }

    /// <summary>以本人世界座標為中心的雷達；比例與 <see cref="Radar"/> 相同（一格房間＝<see cref="MinimapGeometry.RoomYalms"/> 碼）。</summary>
    public static MinimapView RadarWorld(Vector2 origin, Vector2 focusWorld, float visibleRooms, float scale)
    {
        scale = scale > 0f ? scale : 1f;
        return new(origin, new Vector2(MinimapGeometry.GridPixels * scale), focusWorld,
            scale * MinimapGeometry.GridCells / Math.Clamp(visibleRooms, 2f, 5f) * MinimapGeometry.PixelsPerYalm, scale, true);
    }

    /// <summary>
    /// 固定不動、把世界座標矩形 <paramref name="worldMin"/>～<paramref name="worldMax"/> 整個放進視圖的雷達（本人在圖上移動）。
    /// 倍率不超過 <paramref name="maxVisibleRooms"/> 格房間的跟隨雷達，房間很少的樓層才不會放得過大。
    /// </summary>
    public static MinimapView FloorWorld(Vector2 origin, Vector2 worldMin, Vector2 worldMax, float maxVisibleRooms, float scale)
    {
        scale = scale > 0f ? scale : 1f;
        var size = MinimapGeometry.GridPixels * scale;
        var extent = MathF.Max(MathF.Max(worldMax.X - worldMin.X, worldMax.Y - worldMin.Y), Math.Clamp(maxVisibleRooms, 2f, 5f) * MinimapGeometry.RoomYalms);
        return new(origin, new Vector2(size), (worldMin + worldMax) * 0.5f, size / extent, scale, true);
    }

    public Vector2 ToScreen(Vector2 grid) => Origin + Size * 0.5f + (grid - Focus) * Zoom;

    public Vector2 ToGrid(Vector2 screen) => Focus + (screen - Origin - Size * 0.5f) / Zoom;
}

/// <summary>
/// 本層走過的路：每隔一段距離取一點，滿了就隔點抽掉一半並把取樣間距加倍。
/// </summary>
/// <remarks>
/// 存的是世界座標，換成小地圖像素在繪製端做——房間座標表在同一層裡可能換面，存像素會跟著過時。
/// 兩幀之間跳超過 <c>breakDistance</c>（傳送、復活）就斷開，不畫出穿牆的直線。
/// </remarks>
public sealed class TrailRecorder
{
    private readonly float[] _x;
    private readonly float[] _z;
    private readonly bool[] _break;
    private readonly float _baseSpacing;
    private readonly float _breakDistance;
    private float _spacing;
    private bool _hasLast;
    private float _lastX, _lastZ;

    public TrailRecorder(int capacity, float spacing, float breakDistance)
    {
        if (capacity < 4)
            throw new ArgumentOutOfRangeException(nameof(capacity));
        _x = new float[capacity];
        _z = new float[capacity];
        _break = new bool[capacity];
        _baseSpacing = _spacing = spacing;
        _breakDistance = breakDistance;
    }

    public int Capacity => _x.Length;
    public int Count { get; private set; }

    /// <summary>清空或抽稀時加一；只往後追加時不變（繪製端據此決定要不要整份重算）。</summary>
    public int Version { get; private set; }

    public float Spacing => _spacing;
    public float X(int i) => _x[i];
    public float Z(int i) => _z[i];

    /// <summary>這一點是不是新的一段的起點（不跟前一點連線）。</summary>
    public bool IsBreak(int i) => _break[i];

    public ReadOnlySpan<bool> Breaks => _break.AsSpan(0, Count);

    public void Clear()
    {
        Count = 0;
        _hasLast = false;
        _spacing = _baseSpacing;
        ++Version;
    }

    /// <summary>每幀餵一次目前位置；有取樣時回真。</summary>
    public bool Observe(float x, float z)
    {
        var jumped = _hasLast && Dist2(_lastX, _lastZ, x, z) > _breakDistance * _breakDistance;
        _hasLast = true;
        _lastX = x;
        _lastZ = z;

        if (Count > 0 && !jumped && Dist2(_x[Count - 1], _z[Count - 1], x, z) < _spacing * _spacing)
            return false;

        if (Count == _x.Length)
            Decimate();

        _x[Count] = x;
        _z[Count] = z;
        _break[Count] = Count == 0 || jumped;
        ++Count;
        return true;
    }

    // 留偶數點；被丟掉的點若是段落起點，斷點移到下一個留下的點，免得兩段被接成一條直線。
    private void Decimate()
    {
        var n = 0;
        var pendingBreak = false;
        for (var i = 0; i < Count; ++i)
        {
            pendingBreak |= _break[i];
            if ((i & 1) != 0 && i != Count - 1)
                continue;
            _x[n] = _x[i];
            _z[n] = _z[i];
            _break[n] = pendingBreak;
            pendingBreak = false;
            ++n;
        }
        Count = n;
        _spacing *= 2f;
        ++Version;
    }

    private static float Dist2(float ax, float az, float bx, float bz)
    {
        var dx = ax - bx;
        var dz = az - bz;
        return dx * dx + dz * dz;
    }
}

/// <summary>
/// 「看過的範圍」：把 5×5 網格再切成每格 8×8 的小方塊，走過的路附近標成已看過。
/// </summary>
public sealed class FogGrid
{
    public const int SubPerCell = 8;
    public const int SubCount = MinimapGeometry.GridCells * SubPerCell;
    public const float SubPixels = MinimapGeometry.CellPixels / SubPerCell;

    // 每個房間一個 ulong，位元＝格內 (sy%8)*8+(sx%8)
    private readonly ulong[] _bits = new ulong[MinimapGeometry.GridCells * MinimapGeometry.GridCells];

    public void Clear() => Array.Clear(_bits);

    public bool IsRevealed(int sx, int sy)
    {
        if ((uint)sx >= SubCount || (uint)sy >= SubCount)
            return false;
        var (room, bit) = Index(sx, sy);
        return (_bits[room] & (1ul << bit)) != 0;
    }

    /// <summary>把中心落在 <paramref name="gridPx"/> 半徑 <paramref name="radiusPx"/> 內的小方塊標成看過。</summary>
    public void Reveal(Vector2 gridPx, float radiusPx)
    {
        if (!float.IsFinite(gridPx.X) || !float.IsFinite(gridPx.Y) || !(radiusPx > 0f))
            return;
        var sx0 = Math.Max(0, (int)MathF.Floor((gridPx.X - radiusPx) / SubPixels));
        var sx1 = Math.Min(SubCount - 1, (int)MathF.Floor((gridPx.X + radiusPx) / SubPixels));
        var sy0 = Math.Max(0, (int)MathF.Floor((gridPx.Y - radiusPx) / SubPixels));
        var sy1 = Math.Min(SubCount - 1, (int)MathF.Floor((gridPx.Y + radiusPx) / SubPixels));
        var r2 = radiusPx * radiusPx;
        for (var sy = sy0; sy <= sy1; ++sy)
        {
            var cy = (sy + 0.5f) * SubPixels - gridPx.Y;
            for (var sx = sx0; sx <= sx1; ++sx)
            {
                var cx = (sx + 0.5f) * SubPixels - gridPx.X;
                if (cx * cx + cy * cy > r2)
                    continue;
                var (room, bit) = Index(sx, sy);
                _bits[room] |= 1ul << bit;
            }
        }
    }

    public int RevealedCount
    {
        get
        {
            var n = 0;
            for (var i = 0; i < _bits.Length; ++i)
                n += System.Numerics.BitOperations.PopCount(_bits[i]);
            return n;
        }
    }

    private static (int Room, int Bit) Index(int sx, int sy)
        => (sy / SubPerCell * MinimapGeometry.GridCells + sx / SubPerCell, sy % SubPerCell * SubPerCell + sx % SubPerCell);
}
