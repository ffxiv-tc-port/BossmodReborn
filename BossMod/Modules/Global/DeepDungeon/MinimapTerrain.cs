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
