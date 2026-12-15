namespace BossMod.Stormblood.Raid.O12NOmegaM;

// 首領 OID 沒有錄影：歐米茄M（BNpcName 7633）同模型兩列（0x247B／0x247D），上游記錄一般難度是 0x247B，兩個都註冊。
// 歐米茄F 的 OID 在兩組裡都是歐米茄M 的下一號（0x247C／0x247E）。
// 契約：列舉＝模組知道的技能（有元件處理，或刻意不處理）；列舉以外的敵方讀條由 Components.UnclaimedCastAOEs 照沒有模組時的猜法畫。
public enum OID : uint
{
    BossCandidateA = 0x247B,
    BossCandidateB = 0x247D,
    OmegaFCandidateA = 0x247C,
    OmegaFCandidateB = 0x247E,
    Helper = 0x233C, // R0.500
    OpticalUnit = 0x18D6, // R0.500
}

public enum AID : uint
{
    AutoAttackM = 870, // Boss->player, no cast, single-target
    AutoAttackF = 13094, // Boss/OmegaF->player, no cast, single-target

    SubjectSimulationF = 13041, // Boss->self, 2.0s cast, single-target
    EfficientBladeworkHidden = 13043, // Boss->self, no cast, range 10 circle, after Subject Simulation M
    SubjectSimulationM = 13044, // Boss->self, 2.0s cast, single-target
    Discharger = 13046, // Boss/OmegaF->self, no cast, range 100 circle, knockback 15
    EfficientBladeworkTransform = 13048, // Boss/OmegaF->self, no cast, single-target, sword form, 6.2s before 13043
    DischargerTransform = 13050, // Boss/OmegaF->self, no cast, single-target, 6.2s before 13046
    SyntheticShield = 13053, // Boss->self, 2.0s cast, single-target
    EfficientBladework = 13055, // Boss->self, 4.0s cast, range 10 circle
    BeyondStrength = 13056, // Boss->self, 4.0s cast, range 10-40 donut
    SyntheticBlades = 13057, // Boss->self, 2.0s cast, single-target
    OptimizedBlizzard = 13059, // ?->self, 3.0s cast, range 40 width 10 cross
    SuperliminalSteelVisual = 13061, // ?->self, 3.0s cast, single-target
    SuperliminalSteel1 = 13062, // ?->self, 3.0s cast, range 80 width 36 rect
    SuperliminalSteel2 = 13063, // ?->self, 3.0s cast, range 80 width 36 rect
    ProgramAlpha = 13064, // Boss->self, 3.0s cast, single-target
    Floodlight = 13065, // ?->location, 3.0s cast, range 6 circle
    Spotlight = 13066, // ?->player, 5.0s cast, range 6 circle stack
    OptimizedFireVisual = 13069, // ?->self, 3.0s cast, single-target
    OptimizedFire = 13070, // ?->player, 5.0s cast, range 5 circle spread
    SolarRay1 = 13071, // ?->player, 5.0s cast, single-target tankbuster
    SolarRay2 = 13072, // ?->player, 5.0s cast, single-target tankbuster
    LaserShower1 = 13073, // ?->self, 4.0s cast, range 100 circle
    LaserShower2 = 13074, // ?->self, 4.0s cast, range 100 circle
    ElectricSlide = 13075, // OmegaF->location, no cast, range 6 circle stack
    GroundZero = 13076, // Boss->location, no cast, range 6 circle spread
    OptimizedPassageOfArms = 13078, // Boss->self, no cast, single-target
    LaserShowerEnrage = 13079, // OmegaF->self, 55.0s cast, range 100 circle
    SpotlightDuo = 13082, // Helper->player, 5.0s cast, range 6 circle stack
    CosmoMemory1 = 13083, // ?->self, 5.0s cast, single-target
    CosmoMemory2 = 13084, // ?->self, 5.0s cast, single-target
    CosmoMemoryAOE = 13085, // OpticalUnit->self, 1.2s cast, range 100 circle
    SuppressionM = 13086, // Boss->self, 3.0s cast, single-target
    SuppressionF = 13087, // OmegaF->self, 3.0s cast, single-target
    OpticalLaser = 13088, // OpticalUnit->self, 5.0s cast, range 100 width 16 rect
    OptimizedBladeDance1 = 13089, // ?->player, 5.0s cast, single-target tankbuster
    OptimizedBladeDance2 = 13090, // ?->player, 5.0s cast, single-target tankbuster
    OptimizedSagittariusArrow = 13091, // ?->self, 5.0s cast, range 100 width 10 rect
    OptimizedMeteorVisual = 13092, // OmegaF->self, 5.0s cast, single-target
    OptimizedMeteor = 13093, // Helper->player, 5.0s cast, range 100 circle proximity
    FirewallM = 13202, // Boss->self, 3.0s cast, range 100 circle
    FirewallF = 13203, // OmegaF->self, 3.0s cast, range 100 circle
    ResonanceM = 13204, // Boss->self, 3.0s cast, single-target
    ResonanceF = 13205, // OmegaF->self, 3.0s cast, single-target
}

public enum SID : uint
{
    PacketFilterM = 1660, // player，對歐米茄M 的攻擊無效
    PacketFilterF = 1661, // player，對歐米茄F 的攻擊無效
    LocalResonance = 1662, // Boss/OmegaF，兩者靠近時戰鬥力提高
}

public enum IconID : uint
{
    Stack = 62, // player，聚光燈與歐米茄滑躍
    GroundZero = 139, // player
}
