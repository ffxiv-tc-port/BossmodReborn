using System.Buffers.Binary;

namespace BossMod;

/// <summary>
/// 通用雷達底下那張地形貼圖的座標換算（世界 X,Z ↔ 雷達螢幕 ↔ 貼圖 UV）。
/// </summary>
/// <remarks>
/// 本檔不碰 ImGui、遊戲或 WorldState，探針可以直接編譯它。
/// 世界→螢幕必須與 <c>MiniArena.WorldPositionToScreenPosition</c> 逐項相同：螢幕＝ScreenCenter＋Scale×旋轉(方位)×(世界−Center)，
/// Scale＝ScreenHalfSize÷Bounds.Radius、旋轉同 <c>MiniArena.RotatedCoords</c>。貼圖像素 (x,y) 蓋住世界 TexOrigin＋(x,y)×像素大小 起的一格。
/// </remarks>
public readonly struct RadarTerrainView
{
    public readonly Vector2 ScreenCenter;
    public readonly Vector2 Center;
    public readonly float Scale;
    public readonly float Sin;
    public readonly float Cos;
    public readonly Vector2 TexOrigin;
    public readonly Vector2 TexSize;

    public RadarTerrainView(Vector2 screenCenter, Vector2 center, float scale, float azimuthRad, Vector2 texOrigin, Vector2 texSize)
    {
        ScreenCenter = screenCenter;
        Center = center;
        Scale = scale;
        (Sin, Cos) = MathF.SinCos(azimuthRad);
        TexOrigin = texOrigin;
        TexSize = texSize;
    }

    public bool IsValid => Scale > 0f && float.IsFinite(Scale) && TexSize.X > 0f && TexSize.Y > 0f && float.IsFinite(TexSize.X) && float.IsFinite(TexSize.Y)
        && float.IsFinite(Center.X) && float.IsFinite(Center.Y) && float.IsFinite(TexOrigin.X) && float.IsFinite(TexOrigin.Y);

    public Vector2 WorldToScreen(Vector2 world)
    {
        var d = world - Center;
        return ScreenCenter + Scale * new Vector2(d.X * Cos - d.Y * Sin, d.Y * Cos + d.X * Sin);
    }

    public Vector2 ScreenToWorld(Vector2 screen)
    {
        var d = (screen - ScreenCenter) / Scale;
        return Center + new Vector2(d.X * Cos + d.Y * Sin, d.Y * Cos - d.X * Sin);
    }

    public Vector2 WorldToUV(Vector2 world) => (world - TexOrigin) / TexSize;
    public Vector2 UVToWorld(Vector2 uv) => TexOrigin + uv * TexSize;

    /// <summary>
    /// 螢幕矩形與貼圖範圍（UV 0～1）的交集：凸多邊形、頂點依序寫進兩個輸出（長度至少 8），回頂點數（0＝沒有交集，否則 3～8）。
    /// </summary>
    /// <remarks>UV 一律落在 0～1 內，畫的時候不依賴貼圖取樣器的邊界模式。</remarks>
    public int ClipScreenRect(Vector2 screenMin, Vector2 screenMax, Span<Vector2> screen, Span<Vector2> uv)
    {
        if (!IsValid || screen.Length < 8 || uv.Length < 8 || !(screenMax.X > screenMin.X) || !(screenMax.Y > screenMin.Y))
            return 0;
        Span<Vector2> a = stackalloc Vector2[8];
        Span<Vector2> b = stackalloc Vector2[8];
        a[0] = WorldToUV(ScreenToWorld(screenMin));
        a[1] = WorldToUV(ScreenToWorld(new(screenMax.X, screenMin.Y)));
        a[2] = WorldToUV(ScreenToWorld(screenMax));
        a[3] = WorldToUV(ScreenToWorld(new(screenMin.X, screenMax.Y)));
        var n = 4;
        n = ClipHalfPlane(a, n, b, 0, 0f, true);
        n = ClipHalfPlane(b, n, a, 0, 1f, false);
        n = ClipHalfPlane(a, n, b, 1, 0f, true);
        n = ClipHalfPlane(b, n, a, 1, 1f, false);
        if (n < 3)
            return 0;
        for (var i = 0; i < n; ++i)
        {
            var p = Vector2.Clamp(a[i], Vector2.Zero, Vector2.One);
            uv[i] = p;
            screen[i] = WorldToScreen(UVToWorld(p));
        }
        return n;
    }

    // Sutherland–Hodgman：保留 axis 座標 ≥ limit（keepAbove）或 ≤ limit 的那一側
    private static int ClipHalfPlane(ReadOnlySpan<Vector2> src, int n, Span<Vector2> dst, int axis, float limit, bool keepAbove)
    {
        var m = 0;
        for (var i = 0; i < n; ++i)
        {
            var p = src[i];
            var q = src[(i + 1) % n];
            var dp = (axis == 0 ? p.X : p.Y) - limit;
            var dq = (axis == 0 ? q.X : q.Y) - limit;
            if (!keepAbove)
            {
                dp = -dp;
                dq = -dq;
            }
            if (dp >= 0f && m < dst.Length)
                dst[m++] = p;
            if ((dp >= 0f) != (dq >= 0f) && m < dst.Length)
                dst[m++] = p + (q - p) * (dp / (dp - dq));
        }
        return m;
    }

    /// <summary>障礙圖左上角的世界座標：AIHintsBuilder 把尋路中心放在尋路視窗正中那條格線上。</summary>
    public static Vector2 BitmapOrigin(Vector2 pathfindCenter, int left, int top, int right, int bottom, float pixelSize)
        => pathfindCenter - new Vector2(left + right, top + bottom) * (0.5f * pixelSize);

    /// <summary>
    /// 雷達顯示中心。捲動模式下尋路中心每移一格，顯示視窗相對它的位移就反向移一格，兩者相加使顯示中心在重建之間不動。
    /// </summary>
    /// <param name="viewX">尋路視窗中心（障礙圖格座標）。</param>
    /// <param name="scrollX">顯示視窗中心（障礙圖格座標），只在捲動模式用。</param>
    public static Vector2 DisplayCenter(Vector2 pathfindCenter, Vector2 centerOffset, bool scroll, int scrollX, int scrollY, int viewX, int viewY, float resolution)
        => pathfindCenter + centerOffset + (scroll ? new Vector2(scrollX - viewX, scrollY - viewY) * resolution : default);
}

/// <summary>
/// vnavmesh <c>Nav.BuildBitmapBounded</c> 寫出的 BMP 與回傳界線的驗收（純計算，探針直接編譯）。
/// </summary>
/// <remarks>
/// 格式照 vnavmesh <c>NavmeshBitmap.Save</c>：62 位元組檔頭、1bpp、由上往下、調色盤 0＝可走／1＝擋住、每列補齊到 4 位元組，
/// 與內建障礙物圖同一種格式（位元 1＝擋住）。起點不在網格上時 vnavmesh 不擲例外而是寫出界線顛倒的退化檔（寬約 −4096）。
/// </remarks>
public static class RadarNavBitmap
{
    public const int HeaderBytes = 62;
    public const int MaxSide = 4096;
    private const uint WalkablePalette = 0x00000000u;
    private const uint BlockedPalette = 0xFFFF7F00u;

    public static int StrideOf(int width) => (width + 31) >> 5 << 2;

    /// <summary>全部合格回空字串並給寬高；任何一項不符回原因（不擲）。界線與玩家位置都是世界 (X,Z)。</summary>
    public static string Validate(ReadOnlySpan<byte> file, float pixelSize, Vector2 min, Vector2 max, Vector2 player, out int width, out int height)
    {
        width = height = 0;
        if (!(pixelSize > 0f) || !float.IsFinite(pixelSize))
            return $"像素大小 {pixelSize} 不合法";
        if (!float.IsFinite(min.X) || !float.IsFinite(min.Y) || !float.IsFinite(max.X) || !float.IsFinite(max.Y))
            return "界線不是有限數";
        if (!(min.X < max.X && min.Y < max.Y))
            return $"界線 ({min.X},{min.Y})～({max.X},{max.Y}) 不是由小到大（退化輸出）";
        if (!(min.X <= player.X && player.X <= max.X && min.Y <= player.Y && player.Y <= max.Y))
            return $"界線 ({min.X},{min.Y})～({max.X},{max.Y}) 沒包住玩家 ({player.X:f1},{player.Y:f1})";
        if (file.Length < HeaderBytes)
            return $"檔案只有 {file.Length} 位元組";
        if (file[0] != (byte)'B' || file[1] != (byte)'M')
            return "不是 BMP";
        var fileSize = BinaryPrimitives.ReadInt32LittleEndian(file[2..]);
        var offBits = BinaryPrimitives.ReadInt32LittleEndian(file[10..]);
        var infoSize = BinaryPrimitives.ReadInt32LittleEndian(file[14..]);
        var w = BinaryPrimitives.ReadInt32LittleEndian(file[18..]);
        var rawHeight = BinaryPrimitives.ReadInt32LittleEndian(file[22..]);
        var planes = BinaryPrimitives.ReadUInt16LittleEndian(file[26..]);
        var bitCount = BinaryPrimitives.ReadUInt16LittleEndian(file[28..]);
        var compression = BinaryPrimitives.ReadInt32LittleEndian(file[30..]);
        var resX = BinaryPrimitives.ReadInt32LittleEndian(file[38..]);
        var resY = BinaryPrimitives.ReadInt32LittleEndian(file[42..]);
        var palette0 = BinaryPrimitives.ReadUInt32LittleEndian(file[54..]);
        var palette1 = BinaryPrimitives.ReadUInt32LittleEndian(file[58..]);
        if (offBits != HeaderBytes || infoSize != 40)
            return $"檔頭長度不符（OffBits={offBits}、biSize={infoSize}）";
        if (w <= 0 || rawHeight >= 0)
            return $"寬 {w}、高 {rawHeight}：不是由上往下的點陣（退化輸出）";
        var h = -rawHeight;
        if (w > MaxSide || h > MaxSide)
            return $"{w}×{h} 超過上限 {MaxSide}";
        if (planes != 1 || bitCount != 1 || compression != 0)
            return $"格式不符（planes={planes}、bpp={bitCount}、壓縮={compression}）";
        var expectedRes = (int)(1024 * (1f / pixelSize));
        if (resX != expectedRes || resY != expectedRes)
            return $"解析度 {resX}／{resY} 不是 {expectedRes}";
        if (palette0 != WalkablePalette || palette1 != BlockedPalette)
            return $"調色盤 {palette0:X8}／{palette1:X8} 不符";
        var expectedSize = HeaderBytes + (long)StrideOf(w) * h;
        if (fileSize != expectedSize || file.Length != expectedSize)
            return $"檔長 {file.Length}（檔頭寫 {fileSize}）不是 {expectedSize}";
        if (MathF.Abs(w - (max.X - min.X) / pixelSize) > 1.01f || MathF.Abs(h - (max.Y - min.Y) / pixelSize) > 1.01f)
            return $"寬高 {w}×{h} 和界線換算對不上";
        width = w;
        height = h;
        return "";
    }
}
