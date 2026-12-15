namespace BossMod.Stormblood.Alliance.A12Hashmal;

public enum OID : uint
{
    Boss = 0x1F83, // R6.000
    Helper = 0x18D6, // R0.500
    SandSphere = 0x1F84,
    PennantstoneGolem = 0x1F85, // R1.100
    CommandTowerAdd = 0x1F86, // R7.300
    ControlTowerObject = 0x1EA7DF, // R0.500, EventObj
    EarthHammerObject = 0x1EA7E1, // R0.500, EventObj
    TowerCollision = 0x1EA1A1, // R2.000, EventObj
}

public enum AID : uint
{
    AutoAttack = 870, // Boss->player, no cast, single-target
    AutoAttackGolem = 872, // PennantstoneGolem->player, no cast, single-target

    QuakeIV = 9688, // Boss->self, 4.0s cast, range 60 circle, raidwide
    RockCutter = 9687, // Boss->self, 4.0s cast, range 4+R ?-degree cone, tankbuster
    JaggedEdge = 9677, // Helper->location, 3.3s cast, range 8 circle

    ControlTowerRaidwide = 9665, // Boss->self, 3.0s cast, range 60 circle, raidwide
    ControlTower = 9666, // Helper->self, 4.0s cast, range 6 circle
    Sanction1 = 9667, // Boss->self, no cast, range 60 circle, raidwide
    Sanction2 = 9987, // Boss->self, no cast, range 60 circle, raidwide
    TowerfallControl = 9668, // Helper->self, no cast, range 40+R width 10 rect

    CommandTowerRaidwide = 9660, // Boss->self, 3.0s cast, range 60 circle, raidwide
    CommandTower = 9838, // Helper->self, 5.5s cast, range 10 circle
    Landwaster1 = 9669, // Boss->self, 5.0s cast, single-target, visual
    Landwaster2 = 9670, // Helper->self, 7.0s cast, range 60 circle, raidwide
    Impact = 9671, // Helper->self, no cast, range 60 circle
    EarthShaker = 9672, // Helper->self, 5.0s cast, range 60+R 60-degree cone
    ToDust = 9673, // 20.0s cast, range 60 circle, raidwide

    SubmissionTowerRaidwide = 9837, // 6.0s cast, range 60 circle, raidwide
    Towerfall = 9674, // Helper->self, 9.0s cast, range 40+R width 16 rect (Submission Tower)

    EarthHammer = 9675, // Boss->self, 5.0s cast, single-target, visual
    Hammerfall = 9676, // Helper->self, 1.0s cast, range 40 circle, damage fall off

    ExtremeEdgeL = 9680, // Boss->self, 6.0s cast, range 60+R width 36 rect
    ExtremeEdgeR = 9678, // Boss->self, 6.0s cast, range 60+R width 36 rect

    FallingBoulder = 9682, // Helper->player, 5.0s cast, range 6 circle, stack
    FallingRock = 9683, // Helper->player, 5.0s cast, range 8 circle, spread

    Summon = 9684, // Boss->self, 3.0s cast, single-target, visual
    Might = 9685, // PennantstoneGolem->self, no cast, single-target
    Demolish = 9686, // PennantstoneGolem->self, 4.0s cast, range 60 circle, raidwide
}
