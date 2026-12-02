namespace BossMod;

// 上游擊退禁區類別（SDKnockback*）的對應版：參數在呼叫當下取值；落點出界回 0（禁區），界內回 1。
public static class UpstreamKnockbackZones
{
    public static Func<WPos, float> InAABBRectFixedDirection(WPos center, WDir direction, float halfWidth, float halfHeight)
        => p => (p + direction).InRect(center, halfWidth, halfHeight) ? 1f : default;

    public static Func<WPos, float> InAABBRectAwayFromOrigin(WPos center, WPos origin, float distance, float halfWidth, float halfHeight)
        => p => (p + distance * (p - origin).Normalized()).InRect(center, halfWidth, halfHeight) ? 1f : default;

    public static Func<WPos, float> InCircleAwayFromOrigin(WPos center, WPos origin, float distance, float radius)
        => p => (p + distance * (p - origin).Normalized()).InCircle(center, radius) ? 1f : default;

    public static Func<WPos, float> InComplexPolygonAwayFromOrigin(WPos center, WPos origin, float distance, RelSimplifiedComplexPolygon polygon)
        => p => polygon.Contains(p - center + distance * (p - origin).Normalized()) ? 1f : default;

    public static Func<WPos, float> InComplexPolygonFixedDirection(WPos center, WDir direction, RelSimplifiedComplexPolygon polygon)
        => p => polygon.Contains(p - center + direction) ? 1f : default;
}
