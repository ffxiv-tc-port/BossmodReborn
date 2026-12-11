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
