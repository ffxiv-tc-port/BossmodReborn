namespace BossMod.Shadowbringers.Raid.E10NShadowkeeper;

public enum OID : uint
{
    Boss = 0x3062, // R2.1, 影之王本體（可選取）
    ShadowGiga = 0x3061, // 影・左／右十億斬擊的影子
    ShadowImplosion = 0x3063, // 影・前／後向心聚爆、痛苦鉤刺有預兆那一發的影子
    ShadowSpawn = 0x3064, // 影之增殖的三個分身、影之披風
    ShadowVisual = 0x3065, // 影子演出，出生後幾秒就消失
    Helper = 0x233C,
}

// 契約：列舉＝模組認領的技能；列舉以外的敵方讀條由 Components.UnclaimedCastAOEs 照沒有模組時的猜法畫。
public enum AID : uint
{
    DeepshadowNovaVisual = 22245, // Boss->self, 5.0s cast, single-target
    DeepshadowNova = 22247, // Helper->self, 5.5s cast, range 80 circle, raidwide
    VoidPulse = 22238, // Helper->self, 4.0s cast, range 100 circle, raidwide
    DistantScream = 22214, // Helper->self, 5.5s cast, range 80 circle, knockback 12 away from source

    UmbraSmash = 23467, // Boss->player, 4.0s cast, tankbuster, followed by 3 x UmbraSmashRepeat
    UmbraSmashRepeat = 22228, // Boss->player, no cast, single-target
    ShadowsEdgeVisual = 23307, // Boss->self, 4.0s cast, single-target
    ShadowsEdge = 22229, // Boss->player, no cast, range 50 width 8 rect, at icon target
}

public enum IconID : uint
{
    ShadowsEdge = 230, // player
}
