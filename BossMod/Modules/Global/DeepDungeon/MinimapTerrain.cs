namespace BossMod.Global.DeepDungeon;

/// <summary>
/// 雷達地形的純計算：障礙圖（1bpp）→貼圖像素、「看過的地形」遮罩。
/// </summary>
/// <remarks>
/// 本檔不碰 ImGui、遊戲或 WorldState，探針可以直接編譯它。
/// 障礙圖慣例沿用 <c>Bitmap</c>：位元 1＝擋住、每列補齊到 4 位元組、最高位元在左；像素 x 往世界 +X、y 往世界 +Z。
/// </remarks>
public static class TerrainTexels
{
    // ABGR（ImGui 的 uint 色、也是 R8G8B8A8 貼圖的記憶體順序）。全部不透明：沒看過的地方靠「不畫」留底色。
    public const uint Blocked = 0xFF262626u;
    public const uint Walkable = 0xFF4A4A4Au;
    public const uint Wall = 0xFFB4B4B4u;

    public static bool IsBlocked(ReadOnlySpan<byte> bits, int bytesPerRow, int x, int y)
        => (bits[y * bytesPerRow + (x >> 3)] & (0x80 >> (x & 7))) != 0;

    /// <summary>
    /// 每個障礙像素換成一個顏色：可走、擋住、牆線（擋住且上下左右有可走的像素）。
    /// 牆線畫在擋住的那一側，通道本身的寬度不被吃掉。
    /// </summary>
    public static void Fill(ReadOnlySpan<byte> bits, int width, int height, int bytesPerRow, Span<uint> dst)
    {
        if (width <= 0 || height <= 0 || bytesPerRow < (width + 7) >> 3 || bits.Length < height * bytesPerRow || dst.Length < width * height)
            throw new ArgumentException("terrain bitmap size mismatch");
        for (var y = 0; y < height; ++y)
        {
            for (var x = 0; x < width; ++x)
            {
                uint c;
                if (!IsBlocked(bits, bytesPerRow, x, y))
                    c = Walkable;
                else if (x > 0 && !IsBlocked(bits, bytesPerRow, x - 1, y)
                    || x + 1 < width && !IsBlocked(bits, bytesPerRow, x + 1, y)
                    || y > 0 && !IsBlocked(bits, bytesPerRow, x, y - 1)
                    || y + 1 < height && !IsBlocked(bits, bytesPerRow, x, y + 1))
                    c = Wall;
                else
                    c = Blocked;
                dst[y * width + x] = c;
            }
        }
    }

    /// <summary>同 <see cref="Fill(ReadOnlySpan{byte}, int, int, int, Span{uint})"/>，但可走與否看 <paramref name="walk"/>（非 0＝可走）。</summary>
    public static void Fill(ReadOnlySpan<byte> walk, int width, int height, Span<uint> dst)
    {
        if (width <= 0 || height <= 0 || walk.Length < width * height || dst.Length < width * height)
            throw new ArgumentException("terrain walk grid size mismatch");
        for (var y = 0; y < height; ++y)
        {
            var row = y * width;
            for (var x = 0; x < width; ++x)
            {
                var i = row + x;
                dst[i] = walk[i] != 0 ? Walkable
                    : x > 0 && walk[i - 1] != 0 || x + 1 < width && walk[i + 1] != 0 || y > 0 && walk[i - width] != 0 || y + 1 < height && walk[i + width] != 0 ? Wall
                    : Blocked;
            }
        }
    }
}

/// <summary>
/// 雷達地形依本層實際連通裁剪：關著的連通口封起來，從存在的房間中心填色，只有填得到的可走像素算可走。
/// </summary>
/// <remarks>
/// 障礙圖是這組樓層所有可能的通道；這一層實際開了哪些由房間旗標決定。
/// 封口規則 <see cref="CollectSeals(ReadOnlySpan{ushort}, ReadOnlySpan{Door}, ReadOnlySpan{Vector2}, Span{Seal}, bool, out int, out int)"/> 與 AutoClear 的動態牆共用：房間存在（旗標非 0）、沒有連通旗標＝封。
/// 旗標位元沿用遊戲的 RoomFlags（北 1、南 2、西 4、東 8）；本檔不引用 CS，探針可以直接編譯。
/// </remarks>
public static class TerrainConnectivity
{
    public const ushort ConnectionN = 1, ConnectionS = 2, ConnectionW = 4, ConnectionE = 8;

    /// <summary>封口沿牆方向的半寬（碼）＝ AutoClear 動態牆的禁區半寬。</summary>
    public const float SealHalfWidth = 20f;

    /// <summary>房間中心往外找可走像素的半徑（碼）：中心點可能剛好落在柱子或台座上。</summary>
    public const float SnapYalms = 2f;

    /// <summary>門口；<see cref="Depth"/> ≤ 0＝那一側沒有門口資料。</summary>
    public readonly record struct Door(Vector2 Position, float Depth);

    /// <summary><see cref="AlongX"/>＝東西向的門（封口在 X 方向薄、沿 Z 展開 <see cref="HalfWidth"/>）。</summary>
    public readonly record struct Seal(Vector2 Position, float Depth, bool AlongX, float HalfWidth);

    public enum Result : byte
    {
        Ok,
        /// <summary>沒有任何存在的房間（旗標還沒讀到）。</summary>
        NoRooms,
        /// <summary>存在的房間中心附近沒有可走像素、或在障礙圖外。</summary>
        CenterBlocked,
        /// <summary>填色碰到不存在的房間＝封口沒封住，連通資料與障礙圖對不上。</summary>
        Leak,
    }

    /// <summary>門口資料缺的那一側改封兩間房中心連線的中點：厚度與半寬（碼）。</summary>
    public const float MidSealDepth = 0.5f, MidSealHalfWidth = 28f;

    /// <summary>
    /// 依房間旗標列出要封的口。<paramref name="doors"/> 索引＝房號×4＋方向（0 北、1 南、2 西、3 東，同 <c>RoomData</c> 欄位順序）。
    /// 那一側自己沒有門口資料時，依序改用隔壁房對面的門口、兩間房中心連線的中點（LoadedFloors 有些實際存在的走廊沒記門口）。
    /// </summary>
    public static int CollectSeals(ReadOnlySpan<ushort> rooms, ReadOnlySpan<Door> doors, ReadOnlySpan<Vector2> centers, Span<Seal> dst)
        => CollectSeals(rooms, doors, centers, dst, true, out _, out _);

    /// <summary>同上；雷達與 AutoClear 動態牆共用這一份規則。</summary>
    /// <param name="fallback">false＝只封自己有門口資料的那一側（不補隔壁門口與中點）。</param>
    /// <param name="neighborDoors">改用隔壁房對面門口封的口數。</param>
    /// <param name="midpoints">改用兩房中心中點封的口數。</param>
    /// <remarks>只封「房間存在、那一側沒有連通旗標」的口；有連通旗標的那一側永遠不封。</remarks>
    public static int CollectSeals(ReadOnlySpan<ushort> rooms, ReadOnlySpan<Door> doors, ReadOnlySpan<Vector2> centers, Span<Seal> dst,
        bool fallback, out int neighborDoors, out int midpoints)
    {
        neighborDoors = midpoints = 0;
        var n = 0;
        for (var r = 0; r < rooms.Length && r < 25 && r * 4 + 3 < doors.Length; ++r)
        {
            var f = rooms[r];
            if ((byte)f == 0)
                continue;
            for (var side = 0; side < 4; ++side)
            {
                var bit = side switch { 0 => ConnectionN, 1 => ConnectionS, 2 => ConnectionW, _ => ConnectionE };
                if ((f & bit) != 0 || n >= dst.Length)
                    continue;
                var alongX = side >= 2;
                var d = doors[r * 4 + side];
                if (d.Depth > 0f)
                {
                    dst[n++] = new(d.Position, d.Depth, alongX, SealHalfWidth);
                    continue;
                }
                if (!fallback)
                    continue;
                var nb = Neighbor(r, side);
                if (nb >= 0 && nb * 4 + 3 < doors.Length)
                    d = doors[nb * 4 + (side ^ 1)];
                if (d.Depth > 0f)
                {
                    dst[n++] = new(d.Position, d.Depth, alongX, SealHalfWidth);
                    ++neighborDoors;
                }
                else if (nb >= 0 && nb < centers.Length && r < centers.Length && float.IsFinite(centers[r].X + centers[r].Y + centers[nb].X + centers[nb].Y))
                {
                    dst[n++] = new((centers[r] + centers[nb]) * 0.5f, MidSealDepth, alongX, MidSealHalfWidth);
                    ++midpoints;
                }
            }
        }
        return n;
    }

    /// <summary>5×5 格上某一側的隔壁房號，出界回 -1。</summary>
    public static int Neighbor(int room, int side) => side switch
    {
        0 => room >= 5 ? room - 5 : -1,
        1 => room + 5 < 25 ? room + 5 : -1,
        2 => room % 5 > 0 ? room - 1 : -1,
        _ => room % 5 < 4 ? room + 1 : -1,
    };

    /// <summary>
    /// 算出 <paramref name="walk"/>：1＝可走且從存在的房間連得到，0＝其餘。<paramref name="queue"/> 是工作區，長度至少像素數。
    /// </summary>
    /// <param name="centers">各房中心世界座標（X,Z），不知道的是 NaN。</param>
    /// <param name="room">失敗時是出事的房號，成功時是 -1。</param>
    public static Result Compute(ReadOnlySpan<byte> bits, int width, int height, int bytesPerRow, Vector2 origin, float pixelSize,
        ReadOnlySpan<Seal> seals, ReadOnlySpan<ushort> rooms, ReadOnlySpan<Vector2> centers, Span<byte> walk, Span<int> queue, out int room)
    {
        var n = width * height;
        if (width <= 0 || height <= 0 || !(pixelSize > 0f) || bytesPerRow < (width + 7) >> 3 || bits.Length < height * bytesPerRow || walk.Length < n || queue.Length < n)
            throw new ArgumentException("terrain bitmap size mismatch");
        room = -1;
        for (var y = 0; y < height; ++y)
            for (var x = 0; x < width; ++x)
                walk[y * width + x] = TerrainTexels.IsBlocked(bits, bytesPerRow, x, y) ? (byte)0 : (byte)1;
        foreach (var s in seals)
        {
            var half = s.AlongX ? new Vector2(s.Depth, s.HalfWidth) : new Vector2(s.HalfWidth, s.Depth);
            var (x0, y0) = PixelOf(s.Position - half, origin, pixelSize);
            var (x1, y1) = PixelOf(s.Position + half, origin, pixelSize);
            for (var y = Math.Max(y0, 0); y <= Math.Min(y1, height - 1); ++y)
                for (var x = Math.Max(x0, 0); x <= Math.Min(x1, width - 1); ++x)
                    walk[y * width + x] = 0;
        }

        // 2＝已填到
        var tail = 0;
        var any = false;
        for (var r = 0; r < rooms.Length && r < centers.Length; ++r)
        {
            if ((byte)rooms[r] == 0 || !float.IsFinite(centers[r].X) || !float.IsFinite(centers[r].Y))
                continue;
            any = true;
            var seed = Snap(walk, width, height, centers[r], origin, pixelSize, 1, 2);
            if (seed < 0)
            {
                room = r;
                return Result.CenterBlocked;
            }
            if (walk[seed] == 1)
            {
                walk[seed] = 2;
                queue[tail++] = seed;
            }
        }
        if (!any)
            return Result.NoRooms;
        for (var head = 0; head < tail; ++head)
        {
            var i = queue[head];
            var x = i % width;
            if (x > 0 && walk[i - 1] == 1)
                queue[tail++] = Mark(walk, i - 1);
            if (x + 1 < width && walk[i + 1] == 1)
                queue[tail++] = Mark(walk, i + 1);
            if (i >= width && walk[i - width] == 1)
                queue[tail++] = Mark(walk, i - width);
            if (i + width < n && walk[i + width] == 1)
                queue[tail++] = Mark(walk, i + width);
        }

        for (var r = 0; r < rooms.Length && r < centers.Length; ++r)
        {
            if ((byte)rooms[r] != 0 || !float.IsFinite(centers[r].X) || !float.IsFinite(centers[r].Y))
                continue;
            if (Snap(walk, width, height, centers[r], origin, pixelSize, 2, 2) >= 0)
            {
                room = r;
                return Result.Leak;
            }
        }
        for (var i = 0; i < n; ++i)
            walk[i] = walk[i] == 2 ? (byte)1 : (byte)0;
        return Result.Ok;
    }

    private static int Mark(Span<byte> walk, int i)
    {
        walk[i] = 2;
        return i;
    }

    private static (int X, int Y) PixelOf(Vector2 world, Vector2 origin, float pixelSize)
    {
        var p = (world - origin) / pixelSize;
        return ((int)MathF.Floor(p.X), (int)MathF.Floor(p.Y));
    }

    // SnapYalms 內最近一個值是 a 或 b 的像素索引，沒有回 -1
    private static int Snap(ReadOnlySpan<byte> walk, int width, int height, Vector2 world, Vector2 origin, float pixelSize, byte a, byte b)
    {
        var (cx, cy) = PixelOf(world, origin, pixelSize);
        var r = (int)MathF.Ceiling(SnapYalms / pixelSize);
        var best = -1;
        var bestD = int.MaxValue;
        for (var y = Math.Max(cy - r, 0); y <= Math.Min(cy + r, height - 1); ++y)
        {
            for (var x = Math.Max(cx - r, 0); x <= Math.Min(cx + r, width - 1); ++x)
            {
                var d = (x - cx) * (x - cx) + (y - cy) * (y - cy);
                var v = walk[y * width + x];
                if (d <= r * r && d < bestD && (v == a || v == b))
                {
                    bestD = d;
                    best = y * width + x;
                }
            }
        }
        return best;
    }
}

/// <summary>
/// 「看過的地形」：世界座標上每 <see cref="CellYalms"/> 碼一格的位元遮罩，走過的路半徑內標成看過。
/// </summary>
/// <remarks>只會變大；換層由呼叫端整份丟掉重建或 <see cref="Clear"/>。</remarks>
public sealed class TerrainRevealMask
{
    public readonly Vector2 Origin;
    public readonly float CellYalms;
    public readonly int Width;
    public readonly int Height;
    private readonly int _words;
    private readonly ulong[] _bits;

    public TerrainRevealMask(Vector2 origin, Vector2 sizeYalms, float cellYalms)
    {
        if (!(cellYalms > 0f) || !(sizeYalms.X > 0f) || !(sizeYalms.Y > 0f) || !float.IsFinite(origin.X) || !float.IsFinite(origin.Y))
            throw new ArgumentOutOfRangeException(nameof(sizeYalms));
        Origin = origin;
        CellYalms = cellYalms;
        Width = (int)MathF.Ceiling(sizeYalms.X / cellYalms);
        Height = (int)MathF.Ceiling(sizeYalms.Y / cellYalms);
        _words = (Width + 63) >> 6;
        _bits = new ulong[_words * Height];
    }

    /// <summary>內容變了就加一（清空或多亮了至少一格）。</summary>
    public int Version { get; private set; }

    public void Clear()
    {
        Array.Clear(_bits);
        ++Version;
    }

    public bool IsRevealed(int x, int y)
        => (uint)x < (uint)Width && (uint)y < (uint)Height && (_bits[y * _words + (x >> 6)] & (1ul << (x & 63))) != 0;

    /// <summary>把中心落在 <paramref name="world"/> 半徑 <paramref name="radius"/> 內的格子標成看過。</summary>
    public void Reveal(Vector2 world, float radius)
    {
        if (!float.IsFinite(world.X) || !float.IsFinite(world.Y) || !(radius > 0f))
            return;
        var p = (world - Origin) / CellYalms;
        var r = radius / CellYalms;
        var x0 = Math.Max(0, (int)MathF.Floor(p.X - r));
        var x1 = Math.Min(Width - 1, (int)MathF.Floor(p.X + r));
        var y0 = Math.Max(0, (int)MathF.Floor(p.Y - r));
        var y1 = Math.Min(Height - 1, (int)MathF.Floor(p.Y + r));
        var r2 = r * r;
        var changed = false;
        for (var y = y0; y <= y1; ++y)
        {
            var dy = y + 0.5f - p.Y;
            for (var x = x0; x <= x1; ++x)
            {
                var dx = x + 0.5f - p.X;
                if (dx * dx + dy * dy > r2)
                    continue;
                ref var w = ref _bits[y * _words + (x >> 6)];
                var m = 1ul << (x & 63);
                if ((w & m) == 0)
                {
                    w |= m;
                    changed = true;
                }
            }
        }
        if (changed)
            ++Version;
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

    /// <summary>世界座標矩形覆蓋到的格子範圍（結尾不含），已夾在遮罩內；可能是空的。</summary>
    public (int X0, int Y0, int X1, int Y1) CellRange(Vector2 worldMin, Vector2 worldMax)
    {
        var a = (worldMin - Origin) / CellYalms;
        var b = (worldMax - Origin) / CellYalms;
        if (!float.IsFinite(a.X) || !float.IsFinite(a.Y) || !float.IsFinite(b.X) || !float.IsFinite(b.Y))
            return (0, 0, 0, 0);
        return (Math.Clamp((int)MathF.Floor(a.X), 0, Width), Math.Clamp((int)MathF.Floor(a.Y), 0, Height),
            Math.Clamp((int)MathF.Ceiling(b.X), 0, Width), Math.Clamp((int)MathF.Ceiling(b.Y), 0, Height));
    }

    /// <summary>第 <paramref name="y"/> 列從 <paramref name="x"/> 起（到 <paramref name="xEnd"/> 前）的下一段連續看過的格子；<paramref name="x"/> 推進到該段之後。</summary>
    public bool NextRun(int y, ref int x, int xEnd, out int start, out int end)
    {
        xEnd = Math.Min(xEnd, Width);
        x = Math.Max(x, 0);
        if ((uint)y < (uint)Height && x < xEnd)
        {
            var row = y * _words;
            var s = FindBit(row, x, xEnd, true);
            if (s < xEnd)
            {
                start = s;
                end = x = FindBit(row, s, xEnd, false);
                return true;
            }
            x = xEnd;
        }
        start = end = 0;
        return false;
    }

    // 從 x 起第一個值等於 set 的位元，找不到回 xEnd；整個字一次跳過。最後一個字超出 Width 的位元恆為 0。
    private int FindBit(int row, int x, int xEnd, bool set)
    {
        while (x < xEnd)
        {
            var w = _bits[row + (x >> 6)];
            if (!set)
                w = ~w;
            w &= ~0ul << (x & 63);
            if (w != 0)
                return Math.Min(xEnd, (x & ~63) + System.Numerics.BitOperations.TrailingZeroCount(w));
            x = (x & ~63) + 64;
        }
        return xEnd;
    }
}
