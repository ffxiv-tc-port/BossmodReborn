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
/// 雷達另用 <see cref="ComputeTrimmed"/> 把補封的口收到房間的門口；動態牆不收（照舊封在原位）。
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

    /// <summary>封口屬於哪間房（<see cref="Room"/>）哪一側（<see cref="Side"/>，同門口索引）；<see cref="Fallback"/>＝那一側沒記自己的門口，改封隔壁門口或中點。</summary>
    public readonly record struct SealSource(int Room, int Side, bool Fallback);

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
        => CollectSeals(rooms, doors, centers, dst, fallback, out neighborDoors, out midpoints, default);

    /// <summary>同上，另外把每個封口的來源寫進 <paramref name="sources"/>（與 <paramref name="dst"/> 同索引；超出長度的不寫）。</summary>
    public static int CollectSeals(ReadOnlySpan<ushort> rooms, ReadOnlySpan<Door> doors, ReadOnlySpan<Vector2> centers, Span<Seal> dst,
        bool fallback, out int neighborDoors, out int midpoints, Span<SealSource> sources)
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
                    if (n < sources.Length)
                        sources[n] = new(r, side, false);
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
                    if (n < sources.Length)
                        sources[n] = new(r, side, true);
                    dst[n++] = new(d.Position, d.Depth, alongX, SealHalfWidth);
                    ++neighborDoors;
                }
                else if (nb >= 0 && nb < centers.Length && r < centers.Length && float.IsFinite(centers[r].X + centers[r].Y + centers[nb].X + centers[nb].Y))
                {
                    if (n < sources.Length)
                        sources[n] = new(r, side, true);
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

    /// <summary>房間本體：離牆至少這麼遠（碼）的可走像素＝房間的「核心」；通道比兩倍窄，核心不會伸進通道。</summary>
    public const float DoorwayCoreClearance = 4.5f;

    /// <summary>房間本體：從房間中心找核心起點的半徑、與核心只在中心這麼近（碼）的方框內長。</summary>
    public const float DoorwayCoreSeek = 12f, DoorwayRoomWindow = 45f;

    /// <summary>殘段離任何存在的房間中心不可近於這麼多（碼）：房間本體認錯（例：繞著柱子的環形房間比通道還窄）時，殘段會長進房間裡。</summary>
    public const float DoorwayKeepOut = 8f;

    /// <summary>門口那一排（殘段貼著房間本體的像素）沿牆方向最寬幾碼；再寬＝不像一個門口。</summary>
    public const float DoorwayMaxWidth = 12f;

    /// <summary>門口那一排沿通道方向最厚幾碼；再厚＝殘段不是從單一個門口接出去。</summary>
    public const float DoorwayMaxDepth = 4f;

    /// <summary><see cref="ComputeTrimmed"/> 每個封口的處理結果。</summary>
    public enum TrimOutcome : sbyte
    {
        /// <summary>有記自己的門口，不在補封之列。</summary>
        NotFallback = 0,
        Moved = 1,
        /// <summary>房間中心附近找不到夠寬的地方當房間本體。</summary>
        NoRoomCore = -1,
        /// <summary>封口內側（房間那側）沒有可走像素＝沒有殘段。</summary>
        NoStub = -2,
        /// <summary>殘段超出「房間中心到原封口」的範圍。</summary>
        StubEscapes = -3,
        /// <summary>殘段離存在的房間中心太近（<see cref="DoorwayKeepOut"/>）。</summary>
        StubHasRoom = -4,
        /// <summary>殘段沒貼著房間本體、或貼著的地方太寬／太厚（不像單一個門口）。</summary>
        NoDoorway = -5,
        /// <summary>收完後整批驗證沒過，整批退回。</summary>
        Reverted = -6,
    }

    /// <summary>
    /// 同 <see cref="Compute"/>，再把補封的口收到自己房間的門口：房間本體（離牆夠遠的核心再往外長回牆邊）以外、
    /// 從原封口內側連得到的那截殘段整段不算可走，門口那一排畫成牆線。
    /// </summary>
    /// <param name="sources">各封口的來源，與 <paramref name="seals"/> 同索引。</param>
    /// <param name="work">工作區，長度至少像素數。</param>
    /// <param name="dist">工作區，長度至少像素數。</param>
    /// <param name="moved">收到門口的補封口數；<paramref name="kept"/>＝維持原位的補封口數。</param>
    /// <param name="outcome">選用：各封口的處理結果（與 <paramref name="seals"/> 同索引）。</param>
    /// <param name="doorways">選用：收到門口的封口，門口那一排的範圍（<see cref="Seal.Depth"/>／<see cref="Seal.HalfWidth"/>＝沿通道／沿牆半寬）。</param>
    /// <remarks>
    /// 只拿掉、不多畫：結果必是 <see cref="Compute"/> 結果的子集。殘段要整段落在「房間中心到原封口」的方框內、離存在的房間中心至少 <see cref="DoorwayKeepOut"/>，
    /// 收完後原本連在一起的存在的房間要仍連在一起；任一條不成立，那個口（或整批）維持原位。
    /// </remarks>
    public static Result ComputeTrimmed(ReadOnlySpan<byte> bits, int width, int height, int bytesPerRow, Vector2 origin, float pixelSize,
        ReadOnlySpan<Seal> seals, ReadOnlySpan<SealSource> sources, ReadOnlySpan<ushort> rooms, ReadOnlySpan<Vector2> centers,
        Span<byte> walk, Span<byte> work, Span<int> queue, Span<int> dist, out int room, out int moved, out int kept,
        Span<TrimOutcome> outcome = default, Span<Seal> doorways = default)
    {
        moved = kept = 0;
        outcome[..Math.Min(outcome.Length, seals.Length)].Clear();
        doorways[..Math.Min(doorways.Length, seals.Length)].Clear();
        var res = Compute(bits, width, height, bytesPerRow, origin, pixelSize, seals, rooms, centers, walk, queue, out room);
        var fallbacks = 0;
        for (var i = 0; i < seals.Length && i < sources.Length; ++i)
            if (sources[i].Fallback)
                ++fallbacks;
        kept = fallbacks;
        var n = width * height;
        if (res != Result.Ok || fallbacks == 0 || work.Length < n || dist.Length < n)
            return res;

        Clearance(walk, width, height, dist);
        for (var i = 0; i < n; ++i)
            work[i] = walk[i] != 0 ? InA : (byte)0;
        for (var r = 0; r < 25 && r < centers.Length; ++r)
        {
            var any = false;
            for (var i = 0; i < seals.Length && i < sources.Length; ++i)
                any |= sources[i].Fallback && sources[i].Room == r;
            if (!any)
                continue;
            var core = RoomBody(work, dist, queue, width, height, origin, pixelSize, centers[r]);
            for (var i = 0; i < seals.Length && i < sources.Length; ++i)
            {
                if (!sources[i].Fallback || sources[i].Room != r)
                    continue;
                var door = default(Seal);
                var o = core ? TrimStub(work, queue, width, height, origin, pixelSize, seals[i], centers[r], rooms, centers, out door) : TrimOutcome.NoRoomCore;
                if (o == TrimOutcome.Moved)
                {
                    ++moved;
                    if (i < doorways.Length)
                        doorways[i] = door;
                }
                if (i < outcome.Length)
                    outcome[i] = o;
            }
            for (var i = 0; i < n; ++i)
                work[i] &= unchecked((byte)~InRoom);
        }
        if (moved == 0)
            return res;

        for (var i = 0; i < n; ++i)
            walk[i] = (work[i] & (InA | Removed)) == InA ? (byte)1 : (byte)0;
        Span<int> before = stackalloc int[25];
        Span<int> after = stackalloc int[25];
        for (var i = 0; i < n; ++i)
            dist[i] = work[i] & InA;
        Groups(dist, width, height, origin, pixelSize, rooms, centers, queue, before);
        for (var i = 0; i < n; ++i)
            dist[i] = walk[i];
        Groups(dist, width, height, origin, pixelSize, rooms, centers, queue, after);
        var ok = true;
        for (var a = 0; a < 25 && ok; ++a)
            for (var b = a + 1; b < 25 && ok; ++b)
                ok = !(before[a] != 0 && before[a] == before[b] && after[a] != after[b]);
        if (ok)
        {
            kept = fallbacks - moved;
            return res;
        }
        for (var i = 0; i < n; ++i)
            walk[i] = (byte)(work[i] & InA);
        for (var i = 0; i < seals.Length && i < outcome.Length; ++i)
            if (outcome[i] == TrimOutcome.Moved)
                outcome[i] = TrimOutcome.Reverted;
        doorways[..Math.Min(doorways.Length, seals.Length)].Clear();
        moved = 0;
        return res;
    }

    // work 的位元：Compute 結果可走、目前這間房的本體、目前這截殘段、已拿掉、殘段裡門口那一排往原封口那側
    private const byte InA = 1, InRoom = 2, InStub = 4, Removed = 8, Seen = 16;

    // 3-4 倒角距離：每個可走像素離最近的不可走像素（圖外算不可走）多遠，單位＝1/3 像素
    private static void Clearance(ReadOnlySpan<byte> walk, int width, int height, Span<int> dist)
    {
        for (var y = 0; y < height; ++y)
        {
            for (var x = 0; x < width; ++x)
            {
                var i = y * width + x;
                if (walk[i] == 0)
                {
                    dist[i] = 0;
                    continue;
                }
                var d = Math.Min(x > 0 ? dist[i - 1] + 3 : 3, y > 0 ? dist[i - width] + 3 : 3);
                d = Math.Min(d, x > 0 && y > 0 ? dist[i - width - 1] + 4 : 4);
                dist[i] = Math.Min(d, x + 1 < width && y > 0 ? dist[i - width + 1] + 4 : 4);
            }
        }
        for (var y = height - 1; y >= 0; --y)
        {
            for (var x = width - 1; x >= 0; --x)
            {
                var i = y * width + x;
                if (dist[i] == 0)
                    continue;
                var d = Math.Min(dist[i], x + 1 < width ? dist[i + 1] + 3 : 3);
                d = Math.Min(d, y + 1 < height ? dist[i + width] + 3 : 3);
                d = Math.Min(d, x + 1 < width && y + 1 < height ? dist[i + width + 1] + 4 : 4);
                dist[i] = Math.Min(d, x > 0 && y + 1 < height ? dist[i + width - 1] + 4 : 4);
            }
        }
    }

    // 房間本體（InRoom）：中心 DoorwayCoreSeek 內最近的核心像素起，連成一片的核心，再往外長回 DoorwayCoreClearance；只在中心附近的方框內做
    private static bool RoomBody(Span<byte> work, ReadOnlySpan<int> clearance, Span<int> queue, int width, int height, Vector2 origin, float pixelSize, Vector2 center)
    {
        if (!float.IsFinite(center.X) || !float.IsFinite(center.Y))
            return false;
        var coreMin = (int)MathF.Round(3 * DoorwayCoreClearance / pixelSize);
        var (cx, cy) = PixelOf(center, origin, pixelSize);
        var half = (int)MathF.Ceiling(DoorwayRoomWindow / pixelSize);
        int wx0 = Math.Max(cx - half, 0), wy0 = Math.Max(cy - half, 0), wx1 = Math.Min(cx + half, width - 1), wy1 = Math.Min(cy + half, height - 1);
        if (wx0 > wx1 || wy0 > wy1)
            return false;
        var seek = (int)MathF.Ceiling(DoorwayCoreSeek / pixelSize);
        var seed = -1;
        var bestD = int.MaxValue;
        for (var y = Math.Max(cy - seek, wy0); y <= Math.Min(cy + seek, wy1); ++y)
        {
            for (var x = Math.Max(cx - seek, wx0); x <= Math.Min(cx + seek, wx1); ++x)
            {
                var d = (x - cx) * (x - cx) + (y - cy) * (y - cy);
                if (d <= seek * seek && d < bestD && clearance[y * width + x] >= coreMin)
                {
                    bestD = d;
                    seed = y * width + x;
                }
            }
        }
        if (seed < 0)
            return false;

        // 核心先標 InRoom，再用視窗內的倒角距離往外長
        var tail = 0;
        work[seed] |= InRoom;
        queue[tail++] = seed;
        for (var head = 0; head < tail; ++head)
        {
            var i = queue[head];
            int x = i % width, y = i / width;
            if (x > wx0)
                tail = Grow(work, clearance, queue, tail, i - 1, coreMin);
            if (x < wx1)
                tail = Grow(work, clearance, queue, tail, i + 1, coreMin);
            if (y > wy0)
                tail = Grow(work, clearance, queue, tail, i - width, coreMin);
            if (y < wy1)
                tail = Grow(work, clearance, queue, tail, i + width, coreMin);
        }
        int ww = wx1 - wx0 + 1, wh = wy1 - wy0 + 1;
        var cd = queue[..(ww * wh)];
        const int Far = int.MaxValue / 2;
        for (var y = 0; y < wh; ++y)
            for (var x = 0; x < ww; ++x)
                cd[y * ww + x] = (work[(wy0 + y) * width + wx0 + x] & InRoom) != 0 ? 0 : Far;
        for (var y = 0; y < wh; ++y)
        {
            for (var x = 0; x < ww; ++x)
            {
                var i = y * ww + x;
                var d = cd[i];
                if (x > 0)
                    d = Math.Min(d, cd[i - 1] + 3);
                if (y > 0)
                {
                    d = Math.Min(d, cd[i - ww] + 3);
                    if (x > 0)
                        d = Math.Min(d, cd[i - ww - 1] + 4);
                    if (x + 1 < ww)
                        d = Math.Min(d, cd[i - ww + 1] + 4);
                }
                cd[i] = d;
            }
        }
        for (var y = wh - 1; y >= 0; --y)
        {
            for (var x = ww - 1; x >= 0; --x)
            {
                var i = y * ww + x;
                var d = cd[i];
                if (x + 1 < ww)
                    d = Math.Min(d, cd[i + 1] + 3);
                if (y + 1 < wh)
                {
                    d = Math.Min(d, cd[i + ww] + 3);
                    if (x + 1 < ww)
                        d = Math.Min(d, cd[i + ww + 1] + 4);
                    if (x > 0)
                        d = Math.Min(d, cd[i + ww - 1] + 4);
                }
                cd[i] = d;
            }
        }
        // 多長一像素：倒角距離比真距離最多多約 8%，寧可本體略大（殘段少拿一點）也不要在牆邊留縫
        var grow = coreMin + 3;
        for (var y = 0; y < wh; ++y)
        {
            for (var x = 0; x < ww; ++x)
            {
                var i = (wy0 + y) * width + wx0 + x;
                if ((work[i] & InA) != 0 && cd[y * ww + x] <= grow)
                    work[i] |= InRoom;
            }
        }
        return true;
    }

    private static int Grow(Span<byte> work, ReadOnlySpan<int> clearance, Span<int> queue, int tail, int j, int coreMin)
    {
        if ((work[j] & InRoom) == 0 && clearance[j] >= coreMin)
        {
            work[j] |= InRoom;
            queue[tail++] = j;
        }
        return tail;
    }

    // 從原封口內側長出殘段（InStub），檢查範圍與門口那一排；成立就標 Removed，不成立把 InStub 清掉
    private static TrimOutcome TrimStub(Span<byte> work, Span<int> queue, int width, int height, Vector2 origin, float pixelSize, Seal seal, Vector2 center,
        ReadOnlySpan<ushort> rooms, ReadOnlySpan<Vector2> centers, out Seal door)
    {
        door = default;
        var alongX = seal.AlongX;
        var (a0, a1, l0, l1) = PixelRect(seal, origin, pixelSize);
        var (cx, cy) = PixelOf(center, origin, pixelSize);
        int axisLen = alongX ? width : height, latLen = alongX ? height : width, ca = alongX ? cx : cy;
        var dir = ca < a0 ? -1 : ca > a1 ? 1 : 0;
        var start = dir < 0 ? a0 - 1 : a1 + 1;
        l0 = Math.Max(l0, 0);
        l1 = Math.Min(l1, latLen - 1);
        if (dir == 0 || start < 0 || start >= axisLen || l0 > l1)
            return TrimOutcome.NoStub;
        // 方框：沿通道從房間中心到原封口外緣，沿牆同原封口
        int boxA0 = Math.Min(ca, dir < 0 ? a1 : a0), boxA1 = Math.Max(ca, dir < 0 ? a1 : a0);

        var tail = 0;
        for (var l = l0; l <= l1; ++l)
        {
            var i = alongX ? l * width + start : start * width + l;
            if ((work[i] & (InA | InRoom | InStub | Removed)) == InA)
            {
                work[i] |= InStub;
                queue[tail++] = i;
            }
        }
        if (tail == 0)
            return TrimOutcome.NoStub;
        var escaped = false;
        for (var head = 0; head < tail && !escaped; ++head)
        {
            var i = queue[head];
            int x = i % width, y = i / width;
            int a = alongX ? x : y, l = alongX ? y : x;
            if (a < boxA0 || a > boxA1 || l < l0 || l > l1)
            {
                escaped = true;
                break;
            }
            if (x > 0)
                tail = Spread(work, queue, tail, i - 1);
            if (x + 1 < width)
                tail = Spread(work, queue, tail, i + 1);
            if (y > 0)
                tail = Spread(work, queue, tail, i - width);
            if (y + 1 < height)
                tail = Spread(work, queue, tail, i + width);
        }

        var result = escaped ? TrimOutcome.StubEscapes : TrimOutcome.Moved;
        var split = false;
        for (var r = 0; r < rooms.Length && r < centers.Length && result == TrimOutcome.Moved; ++r)
        {
            if ((byte)rooms[r] == 0 || !float.IsFinite(centers[r].X) || !float.IsFinite(centers[r].Y))
                continue;
            var (rx, ry) = PixelOf(centers[r], origin, pixelSize);
            var rr = (int)MathF.Ceiling(DoorwayKeepOut / pixelSize);
            for (var y = Math.Max(ry - rr, 0); y <= Math.Min(ry + rr, height - 1) && result == TrimOutcome.Moved; ++y)
                for (var x = Math.Max(rx - rr, 0); x <= Math.Min(rx + rr, width - 1); ++x)
                    if ((x - rx) * (x - rx) + (y - ry) * (y - ry) <= rr * rr && (work[y * width + x] & InStub) != 0)
                        result = TrimOutcome.StubHasRoom;
        }

        if (result == TrimOutcome.Moved)
        {
            if (!Interface(work, queue[..tail], width, height, alongX, pixelSize, origin, out door))
                result = TrimOutcome.NoDoorway;
            // 殘段在碰到房間本體前就先兩側一起變寬（門框、房間往外伸的部分）：門口在那裡，只拿掉那一排往原封口那側
            else if (Narrowing(work, width, alongX, axisLen, latLen, start, dir, l0, l1, pixelSize, out var cutA, out var cutLo, out var cutHi) && tail * 2 <= queue.Length)
            {
                split = true;
                if (SplitAt(work, queue, tail, width, height, alongX, start, l0, l1, cutA, cutLo, cutHi))
                {
                    var axis = (cutA + 0.5f) * pixelSize;
                    var lat = (cutLo + cutHi + 1) * 0.5f * pixelSize;
                    door = new(origin + (alongX ? new Vector2(axis, lat) : new Vector2(lat, axis)), pixelSize * 0.5f, alongX, (cutHi - cutLo + 1) * 0.5f * pixelSize);
                }
                else
                    result = TrimOutcome.NoDoorway;
            }
        }

        for (var k = 0; k < tail; ++k)
        {
            var i = queue[k];
            var w = work[i];
            var remove = result == TrimOutcome.Moved && (!split || (w & Seen) != 0);
            work[i] = (byte)(w & ~(InStub | Seen) | (remove ? Removed : 0));
        }
        return result;
    }

    /// <summary>找門口：殘段兩側都比起點寬出這麼多（碼）＝碰到門框或房間的牆（只有一側變寬是拐彎，不算）；起點這麼多碼內不判（隔壁門口的門框比通道窄）。</summary>
    public const float DoorwayWiden = 1f, DoorwayFrameSkip = 3f;

    // 只看殘段像素，從原封口內側那排往房間一排一排走；變寬時回傳變寬前那一排（沿通道座標、沿牆範圍）
    private static bool Narrowing(ReadOnlySpan<byte> work, int width, bool alongX, int axisLen, int latLen, int start, int dir, int l0, int l1, float pixelSize,
        out int cutA, out int cutLo, out int cutHi)
    {
        cutA = cutLo = cutHi = 0;
        int lo = -1, hi = -1;
        for (var l = l0; l <= l1; ++l)
        {
            if ((At(work, width, alongX, start, l) & InStub) == 0)
                continue;
            if (lo >= 0 && l > hi + 1)
                return false;
            if (lo < 0)
                lo = l;
            hi = l;
        }
        if (lo < 0 || lo == l0 || hi == l1 || (hi - lo + 1) * pixelSize > DoorwayMaxWidth)
            return false;
        var skip = (int)MathF.Ceiling(DoorwayFrameSkip / pixelSize);
        var widen = (int)MathF.Ceiling(DoorwayWiden / pixelSize);
        int refLo = int.MinValue / 2, refHi = int.MaxValue / 2;
        for (int a = start, k = 1; ; ++k)
        {
            var next = a + dir;
            if (next < 0 || next >= axisLen)
                return false;
            int nlo = int.MaxValue, nhi = -1;
            for (var l = lo; l <= hi; ++l)
            {
                if ((At(work, width, alongX, next, l) & InStub) != 0)
                {
                    nlo = Math.Min(nlo, l);
                    nhi = l;
                }
            }
            if (nhi < 0)
                return false;
            while (nlo > 0 && (At(work, width, alongX, next, nlo - 1) & InStub) != 0)
                --nlo;
            while (nhi < latLen - 1 && (At(work, width, alongX, next, nhi + 1) & InStub) != 0)
                ++nhi;
            if (k == skip)
            {
                refLo = nlo;
                refHi = nhi;
            }
            else if (k > skip && nlo <= refLo - widen && nhi >= refHi + widen)
            {
                cutA = a;
                cutLo = lo;
                cutHi = hi;
                return true;
            }
            a = next;
            lo = nlo;
            hi = nhi;
        }
    }

    // 門口那一排＝殘段裡上下左右貼著房間本體的像素：沿牆不超過 DoorwayMaxWidth、沿通道不超過 DoorwayMaxDepth
    private static bool Interface(ReadOnlySpan<byte> work, ReadOnlySpan<int> stub, int width, int height, bool alongX, float pixelSize, Vector2 origin, out Seal door)
    {
        door = default;
        int dA0 = int.MaxValue, dA1 = int.MinValue, dL0 = int.MaxValue, dL1 = int.MinValue;
        foreach (var i in stub)
        {
            int x = i % width, y = i / width;
            var touches = x > 0 && (work[i - 1] & InRoom) != 0 || x + 1 < width && (work[i + 1] & InRoom) != 0
                || y > 0 && (work[i - width] & InRoom) != 0 || y + 1 < height && (work[i + width] & InRoom) != 0;
            if (!touches)
                continue;
            int a = alongX ? x : y, l = alongX ? y : x;
            dA0 = Math.Min(dA0, a);
            dA1 = Math.Max(dA1, a);
            dL0 = Math.Min(dL0, l);
            dL1 = Math.Max(dL1, l);
        }
        if (dA1 < 0 || (dL1 - dL0 + 1) * pixelSize > DoorwayMaxWidth || (dA1 - dA0 + 1) * pixelSize > DoorwayMaxDepth)
            return false;
        var axis = (dA0 + dA1 + 1) * 0.5f * pixelSize;
        var lat = (dL0 + dL1 + 1) * 0.5f * pixelSize;
        door = new(origin + (alongX ? new Vector2(axis, lat) : new Vector2(lat, axis)), (dA1 - dA0 + 1) * 0.5f * pixelSize, alongX, (dL1 - dL0 + 1) * 0.5f * pixelSize);
        return true;
    }

    // 從原封口內側沿殘段長、不越過那一排（Seen）；碰到房間本體＝那一排沒把殘段切開，回 false。成立時那一排本身也標 Seen
    private static bool SplitAt(Span<byte> work, Span<int> queue, int tail, int width, int height, bool alongX, int start, int l0, int l1, int cutA, int cutLo, int cutHi)
    {
        var head = tail;
        var end = tail;
        for (var l = l0; l <= l1; ++l)
        {
            var i = alongX ? l * width + start : start * width + l;
            if ((work[i] & (InStub | Seen)) == InStub && !OnLine(i, width, alongX, cutA, cutLo, cutHi))
            {
                work[i] |= Seen;
                queue[end++] = i;
            }
        }
        var ok = true;
        for (; head < end && ok; ++head)
        {
            var i = queue[head];
            int x = i % width, y = i / width;
            for (var d = 0; d < 4 && ok; ++d)
            {
                var j = d switch { 0 => x > 0 ? i - 1 : -1, 1 => x + 1 < width ? i + 1 : -1, 2 => y > 0 ? i - width : -1, _ => y + 1 < height ? i + width : -1 };
                if (j < 0)
                    continue;
                if ((work[j] & InRoom) != 0)
                    ok = false;
                else if ((work[j] & (InStub | Seen)) == InStub && !OnLine(j, width, alongX, cutA, cutLo, cutHi))
                {
                    work[j] |= Seen;
                    queue[end++] = j;
                }
            }
        }
        if (!ok)
            return false;
        for (var l = cutLo; l <= cutHi; ++l)
        {
            var i = alongX ? l * width + cutA : cutA * width + l;
            if ((work[i] & InStub) != 0)
                work[i] |= Seen;
        }
        return true;
    }

    private static byte At(ReadOnlySpan<byte> grid, int width, bool alongX, int axis, int lateral)
        => alongX ? grid[lateral * width + axis] : grid[axis * width + lateral];

    private static bool OnLine(int i, int width, bool alongX, int cutA, int cutLo, int cutHi)
    {
        int a = alongX ? i % width : i / width, l = alongX ? i / width : i % width;
        return a == cutA && l >= cutLo && l <= cutHi;
    }

    private static int Spread(Span<byte> work, Span<int> queue, int tail, int j)
    {
        if ((work[j] & (InA | InRoom | InStub | Removed)) == InA)
        {
            work[j] |= InStub;
            queue[tail++] = j;
        }
        return tail;
    }

    // 就地把可走像素（1）改成片號 2＋房號；回填每間存在的房間所在的片號（0＝不存在或找不到）
    private static void Groups(Span<int> grid, int width, int height, Vector2 origin, float pixelSize, ReadOnlySpan<ushort> rooms, ReadOnlySpan<Vector2> centers, Span<int> queue, Span<int> group)
    {
        var n = width * height;
        group.Clear();
        for (var r = 0; r < rooms.Length && r < centers.Length && r < group.Length; ++r)
        {
            if ((byte)rooms[r] == 0 || !float.IsFinite(centers[r].X) || !float.IsFinite(centers[r].Y))
                continue;
            var seed = SnapNonZero(grid, width, height, centers[r], origin, pixelSize);
            if (seed < 0)
                continue;
            if (grid[seed] != 1)
            {
                group[r] = grid[seed];
                continue;
            }
            var tag = 2 + r;
            group[r] = tag;
            grid[seed] = tag;
            var tail = 0;
            queue[tail++] = seed;
            for (var head = 0; head < tail; ++head)
            {
                var i = queue[head];
                var x = i % width;
                if (x > 0 && grid[i - 1] == 1)
                    queue[tail++] = Tag(grid, i - 1, tag);
                if (x + 1 < width && grid[i + 1] == 1)
                    queue[tail++] = Tag(grid, i + 1, tag);
                if (i >= width && grid[i - width] == 1)
                    queue[tail++] = Tag(grid, i - width, tag);
                if (i + width < n && grid[i + width] == 1)
                    queue[tail++] = Tag(grid, i + width, tag);
            }
        }
    }

    private static int Tag(Span<int> grid, int i, int tag)
    {
        grid[i] = tag;
        return i;
    }

    // 封口在像素上的範圍（同 Compute 的畫法），轉成 (沿通道最小、最大, 沿牆最小、最大)
    private static (int A0, int A1, int L0, int L1) PixelRect(Seal s, Vector2 origin, float pixelSize)
    {
        var half = s.AlongX ? new Vector2(s.Depth, s.HalfWidth) : new Vector2(s.HalfWidth, s.Depth);
        var (x0, y0) = PixelOf(s.Position - half, origin, pixelSize);
        var (x1, y1) = PixelOf(s.Position + half, origin, pixelSize);
        return s.AlongX ? (x0, x1, y0, y1) : (y0, y1, x0, x1);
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

    // 同 Snap，找非 0 的像素：同一張圖上與 Compute 播種時挑到的是同一個像素
    private static int SnapNonZero(ReadOnlySpan<int> walk, int width, int height, Vector2 world, Vector2 origin, float pixelSize)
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
                if (d <= r * r && d < bestD && walk[y * width + x] != 0)
                {
                    bestD = d;
                    best = y * width + x;
                }
            }
        }
        return best;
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
