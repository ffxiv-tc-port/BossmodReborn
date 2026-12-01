namespace BossMod.Shadowbringers.Raid.E10NShadowkeeper;

sealed class DeepshadowNova(BossModule module) : Components.RaidwideCast(module, (uint)AID.DeepshadowNova);
sealed class VoidPulse(BossModule module) : Components.RaidwideCast(module, (uint)AID.VoidPulse);
// 擊退距離照錄影量（站著不動的隊員離場地中央多了 12.0 碼）；場地邊緣沒有牆，被推出去會掉下去。
sealed class DistantScream(BossModule module) : Components.SimpleKnockbacks(module, (uint)AID.DistantScream, 12f);
sealed class UmbraSmash(BossModule module) : Components.SingleTargetCast(module, (uint)AID.UmbraSmash);
// 頭上標記後約 4.4 秒，首領朝被標記的人放直線死刑；寬度照 EXD（XAxisModifier 8）。
sealed class ShadowsEdge(BossModule module) : Components.BaitAwayIcon(module, new AOEShapeRect(50f, 4f), (uint)IconID.ShadowsEdge, (uint)AID.ShadowsEdge, 4.4d, tankbuster: true);

// 十億斬擊、向心聚爆（含影子版）、痛苦鉤刺、影之王權、影之噴發、影之披風的判定方向與位置都等於讀條當下的值，交給後備猜法照讀條畫。
sealed class E10NShadowkeeperStates : StateMachineBuilder
{
    public E10NShadowkeeperStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<DeepshadowNova>()
            .ActivateOnEnter<VoidPulse>()
            .ActivateOnEnter<DistantScream>()
            .ActivateOnEnter<UmbraSmash>()
            .ActivateOnEnter<ShadowsEdge>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}

// 場地＝台服碰撞在 (100,100) 的 50×50 正方形地板，內縮 0.5 碼；被擊退出場會掉下去。
[ModuleInfo(BossModuleInfo.Maturity.WIP, Contributors = "ffxiv-tc-port", Expansion = BossModuleInfo.Expansion.Shadowbringers, Category = BossModuleInfo.Category.Raid, GroupType = BossModuleInfo.GroupType.CFC, GroupID = 747u, NameID = 9769u, SortOrder = 1)]
public sealed class E10NShadowkeeper(WorldState ws, Actor primary) : BossModule(ws, primary, new(100f, 100f), new ArenaBoundsSquare(24.5f));
