namespace BossMod.RealmReborn.Alliance;

// 聯盟戰「要有人踩」的圈：標出位置、說有幾座踩滿了，由玩家自己照分隊決定去哪一座。
// 刻意不寫 AI 提示：Components.GenericTowers 會叫 AI 去補人數不足的塔，24 人場那可能是別隊負責的。
public abstract class AllianceTowers(BossModule module) : BossComponent(module)
{
    public readonly record struct Tower(WPos Position, float Radius, int MinSoakers, DateTime Activation);

    private const double Grace = 3d; // 結算訊號沒收到時，過預定時間多久就自行收掉

    public readonly List<Tower> Towers = [];

    public override void Update()
    {
        if (Towers.Count != 0)
            Towers.RemoveAll(t => t.Activation.AddSeconds(Grace) < WorldState.CurrentTime);
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        var count = Towers.Count;
        for (var i = 0; i < count; ++i)
        {
            var t = Towers[i];
            if (actor.Position.InCircle(t.Position, t.Radius))
            {
                hints.Add(Loc.T("Soak the tower!"), false);
                return;
            }
        }
    }

    public override void AddGlobalHints(GlobalHints hints)
    {
        var count = Towers.Count;
        if (count == 0)
            return;
        var covered = 0;
        for (var i = 0; i < count; ++i)
        {
            if (Covered(Towers[i]))
                ++covered;
        }
        hints.Add(string.Format(Loc.T("Towers covered: {0}/{1}"), covered, count));
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        var count = Towers.Count;
        for (var i = 0; i < count; ++i)
        {
            var t = Towers[i];
            var covered = Covered(t);
            Arena.AddCircle(t.Position, t.Radius, covered ? Colors.Object : Colors.Safe, covered ? 1f : 2f);
        }
    }

    private bool Covered(in Tower tower)
    {
        var party = Raid.WithoutSlot();
        var len = party.Length;
        var inside = 0;
        for (var i = 0; i < len; ++i)
        {
            if (party[i].Position.InCircle(tower.Position, tower.Radius))
                ++inside;
        }
        return inside >= tower.MinSoakers;
    }
}
