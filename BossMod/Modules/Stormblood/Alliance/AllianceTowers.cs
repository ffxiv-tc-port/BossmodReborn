namespace BossMod.Stormblood.Alliance;

// 聯盟戰的塔由三隊分工，看不出哪座歸自己這隊 ⇒ 只畫出並給文字提示，AI 不主動去補位；玩家已經站進去時留在塔裡。
abstract class AllianceTowers(BossModule module, uint aid = default) : Components.GenericTowers(module, aid)
{
    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        var towers = ActiveTowers(slot, actor);
        var len = towers.Length;
        for (var i = 0; i < len; ++i)
        {
            ref readonly var t = ref towers[i];
            if (!t.ForbiddenSoakers[slot] && t.IsInside(actor) && !t.TooManyInside(Module))
            {
                hints.AddForbiddenZone(t.Shape.InvertedDistance(t.Position, t.Rotation), t.Activation);
                return;
            }
        }
    }
}
