namespace BossMod;

// a bunch of utilities for approximating curves with line segments
// we need them, since clipping and rendering works with polygons
public static class CurveApprox
{
    public const float ScreenError = 0.05f;
    private static readonly Angle a0 = 0f.Degrees(), a90 = 90f.Degrees(), a270 = 270f.Degrees(), a360 = 360f.Degrees();

    public static int CalculateCircleSegments(float radius, Angle angularLength, float maxError)
    {
        // select max angle such that tesselation error is smaller than desired
        // error = R * (1 - cos(phi/2)) => cos(phi/2) = 1 - error/R
        var tessAngle = 2 * MathF.Acos(1 - MathF.Min(maxError / radius, 1));
        var tessNumSegments = (int)MathF.Ceiling(angularLength.Rad / tessAngle);
        tessNumSegments = (tessNumSegments + 1) & ~1;
        return Math.Clamp(tessNumSegments, 4, 512);
    }

    // return polygon points approximating full circle; implicitly closed path - last point is not included
    // winding: points are in CCW order
    public static WDir[] Circle(float radius, float maxError)
    {
        var numSegments = CalculateCircleSegments(radius, a360, maxError);
        var angleIncrement = (Angle.DoublePI / numSegments).Radians();
        var points = new WDir[numSegments];
        for (var i = 0; i < numSegments; ++i) // note: do not include last point
        {
            points[i] = PolarToCartesian(radius, i * angleIncrement);
        }
        return points;
    }

    // return polygon points approximating circle arc; both start and end points are included
    // winding: points are either in CCW order (if length is positive) or CW order (if length is negative)
    public static WPos[] Circle(WPos center, float radius, float maxError)
    {
        var dirs = Circle(radius, maxError);
        var points = new WPos[dirs.Length];
        for (var i = 0; i < dirs.Length; ++i)
        {
            points[i] = center + dirs[i];
        }
        return points;
    }

    public static WDir[] CircleArc(float Radius, Angle angleStart, Angle angleEnd, float maxError)
    {
        var points = new WDir[CircleArcCount(Radius, angleStart, angleEnd, maxError)];
        CircleArcInto(points, Radius, angleStart, angleEnd, maxError);
        return points;
    }

    // *Count／*Into：陣列版的唯一實作。Into 寫進 dest 開頭、回傳寫了幾個點（等於對應的 Count）；dest 不夠長會擲 IndexOutOfRange。
    public static int CircleArcCount(float radius, Angle angleStart, Angle angleEnd, float maxError)
        => CalculateCircleSegments(radius, (angleEnd - angleStart).Abs(), maxError) + 1;

    public static int CircleArcInto(Span<WDir> dest, float Radius, Angle angleStart, Angle angleEnd, float maxError)
    {
        var length = angleEnd - angleStart;
        var radius = Radius;  // code breaks without this in release mode, do not remove without verifying JIT compiler bug is fixed
        var numSegments = CalculateCircleSegments(radius, length.Abs(), maxError);
        var angleIncrement = length / numSegments;
        for (var i = 0; i <= numSegments; ++i)
        {
            var angle = angleStart + i * angleIncrement;
            dest[i] = PolarToCartesian(radius, angle);
        }
        return numSegments + 1;
    }

    public static WPos[] CircleArc(WPos center, float radius, Angle angleStart, Angle angleEnd, float maxError)
    {
        var dirs = CircleArc(radius, angleStart, angleEnd, maxError);
        var length = dirs.Length;
        var points = new WPos[length];
        for (var i = 0; i < length; ++i)
        {
            points[i] = center + dirs[i];
        }
        return points;
    }

    // return polygon points approximating circle sector; implicitly closed path - center + arc
    public static WDir[] CircleSector(float radius, Angle angleStart, Angle angleEnd, float maxError)
    {
        var points = new WDir[CircleSectorCount(radius, angleStart, angleEnd, maxError)];
        CircleSectorInto(points, radius, angleStart, angleEnd, maxError);
        return points;
    }

    public static int CircleSectorCount(float radius, Angle angleStart, Angle angleEnd, float maxError)
        => CircleArcCount(radius, angleStart, angleEnd, maxError) + 1;

    public static int CircleSectorInto(Span<WDir> dest, float radius, Angle angleStart, Angle angleEnd, float maxError)
    {
        dest[0] = default;
        return CircleArcInto(dest[1..], radius, angleStart, angleEnd, maxError) + 1;
    }

    public static WPos[] CircleSector(WPos center, float radius, Angle angleStart, Angle angleEnd, float maxError)
    {
        var dirs = CircleSector(radius, angleStart, angleEnd, maxError);
        var length = dirs.Length;
        var points = new WPos[length];
        for (var i = 0; i < length; ++i)
        {
            points[i] = center + dirs[i];
        }
        return points;
    }

    // return polygon points approximating full donut; implicitly closed path - outer arc + inner arc
    public static WDir[] Donut(float innerRadius, float outerRadius, float maxError)
    {
        var outerCircle = Circle(outerRadius, maxError);
        var innerCircle = Circle(innerRadius, maxError);
        var outerLength = outerCircle.Length;
        var innerLength = innerCircle.Length;
        var totalPoints = outerLength + innerLength + 2;
        var points = new WDir[totalPoints];

        var index = 0;
        for (var i = 0; i < outerLength; ++i)
        {
            points[index++] = outerCircle[i];
        }

        points[index++] = PolarToCartesian(outerRadius, a0);
        points[index++] = PolarToCartesian(innerRadius, a0);

        for (var i = innerLength - 1; i >= 0; --i)
        {
            points[index++] = innerCircle[i];
        }

        return points;
    }

    public static WPos[] Donut(WPos center, float innerRadius, float outerRadius, float maxError)
    {
        var dirs = Donut(innerRadius, outerRadius, maxError);
        var length = dirs.Length;
        var points = new WPos[length];
        for (var i = 0; i < length; ++i)
        {
            points[i] = center + dirs[i];
        }
        return points;
    }

    // return polygon points approximating donut sector; implicitly closed path - outer arc + inner arc
    public static WDir[] DonutSector(float innerRadius, float outerRadius, Angle angleStart, Angle angleEnd, float maxError)
    {
        var points = new WDir[DonutSectorCount(innerRadius, outerRadius, angleStart, angleEnd, maxError)];
        DonutSectorInto(points, innerRadius, outerRadius, angleStart, angleEnd, maxError);
        return points;
    }

    public static int DonutSectorCount(float innerRadius, float outerRadius, Angle angleStart, Angle angleEnd, float maxError)
        => CircleArcCount(outerRadius, angleStart, angleEnd, maxError) + CircleArcCount(innerRadius, angleEnd, angleStart, maxError);

    public static int DonutSectorInto(Span<WDir> dest, float innerRadius, float outerRadius, Angle angleStart, Angle angleEnd, float maxError)
    {
        var outerLength = CircleArcInto(dest, outerRadius, angleStart, angleEnd, maxError);
        return outerLength + CircleArcInto(dest[outerLength..], innerRadius, angleEnd, angleStart, maxError);
    }

    public static WPos[] DonutSector(WPos center, float innerRadius, float outerRadius, Angle angleStart, Angle angleEnd, float maxError)
    {
        var dirs = DonutSector(innerRadius, outerRadius, angleStart, angleEnd, maxError);
        var length = dirs.Length;
        var points = new WPos[length];
        for (var i = 0; i < length; ++i)
        {
            points[i] = center + dirs[i];
        }
        return points;
    }

    // return polygon points for rectangle - it's not really a curve, but whatever...
    public static WDir[] Rect(WDir dx, WDir dz)
    {
        return
        [
            dx - dz,
            dx + dz,
            -dx + dz,
            -dx - dz
        ];
    }

    public static WDir[] Rect(WDir dirZ, float halfWidth, float halfHeight)
    {
        var dx = dirZ.OrthoL() * halfWidth;
        var dz = dirZ * halfHeight;
        return Rect(dx, dz);
    }

    public static WDir[] Rect(WDir center, WDir dx, WDir dz)
    {
        var rect = Rect(dx, dz);
        for (var i = 0; i < rect.Length; ++i)
        {
            rect[i] = center + rect[i];
        }
        return rect;
    }

    public static WDir[] Rect(WDir center, WDir dirZ, float halfWidth, float halfHeight)
    {
        var dx = dirZ.OrthoL() * halfWidth;
        var dz = dirZ * halfHeight;
        return Rect(center, dx, dz);
    }

    public static WPos[] Rect(WPos center, WDir dx, WDir dz)
    {
        var dirs = Rect(dx, dz);
        var length = dirs.Length;
        var points = new WPos[length];
        for (var i = 0; i < length; ++i)
        {
            points[i] = center + dirs[i];
        }
        return points;
    }

    public static WPos[] Rect(WPos center, WDir dirZ, float halfWidth, float halfHeight)
    {
        var dx = dirZ.OrthoL() * halfWidth;
        var dz = dirZ * halfHeight;
        return Rect(center, dx, dz);
    }

    // for angles, we use standard FF convention: 0 is 'south'/down/(0, -r), and then increases clockwise
    private static WDir PolarToCartesian(float r, Angle phi)
    {
        return r * phi.ToDirection();
    }

    public static WDir[] Capsule(WDir dir, float length, float radius, float maxError)
    {
        var points = new WDir[CapsuleCount(dir, radius, maxError)];
        CapsuleInto(points, dir, length, radius, maxError);
        return points;
    }

    public static int CapsuleCount(WDir dir, float radius, float maxError)
    {
        var angleDir = Angle.FromDirection(dir);
        return 4 + CircleArcCount(radius, angleDir - a90, angleDir + a90, maxError) + CircleArcCount(radius, angleDir + a90, angleDir + a270, maxError);
    }

    // 弧先寫進最終位置再就地平移：p1 + arc 與 p0 + arc 的運算元順序照舊（p0 是零向量，0 + -0 會變 +0，不能省）
    public static int CapsuleInto(Span<WDir> dest, WDir dir, float length, float radius, float maxError)
    {
        var p0 = default(WDir);
        var p1 = length * dir;
        var dirPerp = dir.OrthoL();
        var angleDir = Angle.FromDirection(dir);
        var angleStartP1 = angleDir - a90;
        var angleEnd = angleDir + a90;
        var angleEndP0 = angleDir + a270;
        var radiusDirPerp = radius * dirPerp;
        var index = 0;

        dest[index++] = p0 + radiusDirPerp;
        dest[index++] = p1 + radiusDirPerp;

        var arcP1Length = CircleArcInto(dest[index..], radius, angleStartP1, angleEnd, maxError);
        for (var i = 0; i < arcP1Length; ++i, ++index)
        {
            dest[index] = p1 + dest[index];
        }

        dest[index++] = p1 - radiusDirPerp;
        dest[index++] = p0 - radiusDirPerp;

        var arcP0Length = CircleArcInto(dest[index..], radius, angleEnd, angleEndP0, maxError);
        for (var i = 0; i < arcP0Length; ++i, ++index)
        {
            dest[index] = p0 + dest[index];
        }

        return index;
    }

    public static WDir[] Capsule(WDir origin, WDir dir, float length, float radius, float maxError)
    {
        var dirs = Capsule(dir, length, radius, maxError);
        for (var i = 0; i < dirs.Length; ++i)
        {
            dirs[i] = origin + dirs[i];
        }
        return dirs;
    }
}
