namespace BossMod.Endwalker.Trial.T06Golbez;

public enum OID : uint
{
    Boss = 0x3F54, // R6.000
    ShadowDragon = 0x3F55, // R7.000
    GaleSphere = 0x3F56, // R1.000, x16
    GolbezsShadow = 0x3F5A, // R7.500, x4
    Helper = 0x233C
}

// 列舉＝模組知道的技能（有元件處理或刻意不處理）；列舉外的敵方讀條交給 UnclaimedCastAOEs 照沒有模組時的猜法處理。
public enum AID : uint
{
    AutoAttack = 33867, // Boss->player, no cast, single-target
    Teleport = 33976, // Boss->location, no cast, single-target

    Terrastorm = 33891, // Boss->self, 3.0s cast, single-target, visual
    TerrastormAOE = 33893, // Helper->self, 8.0s cast, range 16 circle
    LingeringSpark = 33895, // Boss->self, 3.0s cast, single-target, visual
    LingeringSparkAOE = 33897, // Helper->location, 3.0s cast, range 5 circle
    PhasesOfTheBlade = 33899, // Boss->self, 5.0s cast, range 22 180-degree cone (front only)
    ArcticAssault = 33886, // Boss->self, 3.0s cast, single-target, visual
    ArcticAssaultAOE = 33888, // Helper->self, 4.0s cast, range 15 width 15 rect
    BindingCold = 33970, // Boss->self, 5.0s cast, range 40 circle, raidwide

    VoidMeteor = 33964, // Boss->self, 5.0s cast, single-target, visual (multihit tankbuster)
    VoidComet = 33966, // Helper->player, no cast, range 4 circle, 4 hits per tank
    VoidMeteorAOE = 33967, // Helper->player, no cast, range 6 circle, last hit

    AzdajasShadowBlackFang = 34558, // Boss->self, 5.0s cast, single-target, visual (cutscene)
    BlackFang = 33905, // Boss->self, 4.0s cast, single-target, visual
    BlackFangVisual = 33906, // ShadowDragon->self, 4.0s cast, single-target, visual
    BlackFangAOE1 = 34585, // Helper->self, no cast, range 40 circle, raidwide hit 1
    BlackFangAOE2 = 34511, // Helper->self, no cast, range 40 circle, raidwide hits 2-5
    BlackFangAOE3 = 33907, // Helper->self, 10.7s cast, range 40 circle, raidwide hit 6
    AzdajasShadow = 33910, // Boss->self, 4.0s cast, single-target, visual (no mechanic follows directly)
    AzdajasShadowVisualEnd = 33909, // Boss->self, no cast, single-target, visual

    PhasesOfTheShadow = 33927, // Boss->self, 5.0s cast, range 22 180-degree cone (front only)
    RisingBeacon = 33931, // ShadowDragon->self, 5.0s cast, single-target, visual
    RisingBeaconAOE = 33935, // Helper->self, 7.2s cast, range 10 circle
    BurningShade = 33939, // Helper->player, 5.0s cast, range 5 circle spread
    ImmolatingShade = 33941, // Helper->player, 6.0s cast, range 6 circle, full party stack

    DragonsDescent = 33943, // ShadowDragon->self, no cast, range 45 circle, knockback from marked player
    ExplosionQuad = 33945, // Helper->self, 11.5s cast, range 4 circle tower
    ExplosionDouble = 33946, // Helper->self, 11.5s cast, range 4 circle, 2-man tower
    ExplosionTriple = 33947, // Helper->self, 11.5s cast, range 4 circle, 3-man tower
    MassiveExplosion = 33951, // Helper->self, no cast, range 40 circle (tower fail)
    Cauterize = 33953, // ShadowDragon->self, 3.0s cast, range 50 width 12 rect, at tethered player
    DoubleMeteor = 33972, // Boss->self, 5.0s cast, single-target, visual
    DoubleMeteorAOE1 = 33974, // Helper->location, 6.0s cast, range 40 circle with falloff
    DoubleMeteorAOE2 = 34699, // Helper->location, 6.0s cast, range 40 circle with falloff

    GaleSphere = 33869, // Boss->self, 3.0s cast, single-target, visual (mechanic start)
    GaleSphereVisualEnd = 33870, // Boss->self, no cast, single-target, visual
    GaleSpherePrepareN = 33871, // GolbezsShadow->self, no cast, single-target, visual (ghost moving N)
    GaleSpherePrepareE = 33872, // GolbezsShadow->self, no cast, single-target, visual (ghost moving E)
    GaleSpherePrepareW = 33873, // GolbezsShadow->self, no cast, single-target, visual (ghost moving W)
    GaleSpherePrepareS = 33874, // GolbezsShadow->self, no cast, single-target, visual (ghost moving S)
    GaleSphereVisual = 33875, // GolbezsShadow->self, no cast, single-target, visual
    GaleSphereAOE1 = 33876, // GaleSphere->self, 4.0s cast, range 30 width 5 rect
    GaleSphereAOE2 = 33877, // GaleSphere->self, 7.5s cast, range 30 width 5 rect
    GaleSphereAOE3 = 33878, // GaleSphere->self, 11.0s cast, range 30 width 5 rect
    GaleSphereAOE4 = 33879, // GaleSphere->self, 14.5s cast, range 30 width 5 rect

    VoidStardust = 33955, // Boss->self, 3.0s cast, single-target, visual
    VoidStardustFirst = 33957, // Helper->self, 6.8s cast, range 6 circle
    VoidStardustRestVisual = 33959, // Helper->self, 1.0s cast, range 6 circle, visual (real hit comes 2.9s after this cast ends)
    VoidStardustRestAOE = 33961, // Helper->self, no cast, range 6 circle

    EventideFall = 33922, // Boss->self, 7.0s cast, single-target, visual (mechanic)
    EventideFallVisual = 33923, // Boss->self, no cast, single-target, visual (for each hit)
    EventideFallMarker = 33924, // Helper->player, no cast, single-target, line stack target
    EventideFallAOE = 34483 // Helper->self, no cast, range 50 width 6 rect, line stack
}

public enum IconID : uint
{
    VoidMeteor = 344, // player
    BurningShade = 376, // player
    ImmolatingShade = 318, // player
    DragonsDescent = 476, // player
    Cauterize = 1 // player
}

public enum TetherID : uint
{
    Cauterize = 17 // ShadowDragon->player
}
