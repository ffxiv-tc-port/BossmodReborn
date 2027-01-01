namespace BossMod.Heavensward.DeepDungeon.PalaceOfTheDead.DD180Dendainsonne;

/// <summary>15% 以下的拉開距離：目標區＝「來得及走到」的圓內離首領最遠、仍在射程內的點。</summary>
/// <remarks>
/// 首領施放後約 2.2～2.6 秒才起步，所以讀條加這段都能拿來走位；之後改看短距離，避免繞過首領跑到對面。
/// </remarks>
public static class DD180MeteorKite
{
    public const float WeaponRange = 24f; // 物理遠程 25 碼，留 1 碼給格點與到點誤差
    public const float BossIdleAfterCast = 2.2f;
    public const float ChaseHorizon = 1f;

    /// <summary>這段時間內走得到的距離（碼）。<paramref name="bossIdleFor"/>＝首領還有幾秒才會起步。</summary>
    public static float Reach(float bossIdleFor, float playerSpeed) => Math.Max(bossIdleFor, ChaseHorizon) * playerSpeed;

    /// <param name="hitboxes">首領與玩家的半徑和。</param>
    public static Func<WPos, float> Goal(WPos boss, float hitboxes, WPos player, float reach)
    {
        var maxDist = WeaponRange + hitboxes;
        var reachSq = reach * reach;
        return p =>
        {
            if ((p - player).LengthSq() > reachSq)
                return 0f;
            var dist = (p - boss).Length();
            // 超出射程的點扣得比拉遠賺得多，又保留往回走的坡度
            return dist <= maxDist ? dist : Math.Max(0f, maxDist - 4f * (dist - maxDist));
        };
    }
}
