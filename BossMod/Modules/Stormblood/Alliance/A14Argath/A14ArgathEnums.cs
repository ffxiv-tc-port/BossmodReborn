namespace BossMod.Stormblood.Alliance.A14Argath;

public enum OID : uint
{
    Boss = 0x1F97, // R5.000
    Helper = 0x18D6, // R0.500
    Heartless = 0x1F98, // R1.000
    Shade = 0x1F99, // R0.500
    ShardOfEmptiness = 0x1F9A, // R1.600
    TrepidationTower = 0x1EA7EC, // R0.500, EventObj
    JudgmentBladeTile = 0x1EA7ED, // R0.500, EventObj
}

public enum AID : uint
{
    AutoAttack = 870, // Boss/Shade->player, no cast, single-target

    FireIV = 9774, // Boss->self, 4.0s cast, range 80+R circle, raidwide
    DarkUltima = 9760, // Boss->self, 2.5s cast, range 80+R circle, raidwide
    CripplingBlow = 9773, // Boss->player, 3.0s cast, single-target, tankbuster

    CrushWeaponVisual = 9768, // Boss->self, 3.0s cast, single-target
    CrushWeapon = 10003, // Helper->location, 3.5s cast, range 6 circle
    Soulfix = 9770, // Boss->self, 4.0s cast, range 12 circle
    Heartless = 9778, // Heartless->self, 4.0s cast, range 60+R width 11 rect
    UnrelentingVisual = 9771, // Boss->self, 2.5s cast, single-target
    Unrelenting = 9772, // Helper->self, 3.0s cast, range 60+R 15-degree cone

    ColdbloodVisual = 9765, // Boss->self, no cast, single-target
    ColdbloodIn = 9766, // Boss->self, 12.0s cast, range 6-66 donut
    ColdbloodOut = 9767, // Boss->self, 8.0s cast, range 66 circle, damage fall off

    JudgmentBlade = 9769, // Boss->self, 3.0s cast, single-target, visual (dangerous floor tiles)
    GnawingDread = 9761, // Boss->self, 5.0s cast, single-target, applies temporary misdirection

    Trepidation = 9762, // Boss->self, 3.0s cast, single-target, visual (towers)
    RailOfTheRooster = 9763, // Helper->self, no cast, range 60 circle, tower failure
    RailOfTheRat = 9764, // Helper->self, no cast, range 5 circle, soaked tower

    RoyalBlood = 9758, // Boss->self, 5.0s cast, single-target, visual (shades)
    UnholySacrifice = 9776, // Shade->self, 5.0s cast, range 60+R circle, raidwide
    EmptySoul = 9759, // Boss->self, 5.0s cast, single-target, visual (shards)
    ShardVisual = 9777, // ShardOfEmptiness->Boss, no cast, single-target
    SelfDetonate = 9775, // range 6+R circle

    MaskOfLies = 9753, // Boss->self, no cast, single-target
    MaskOfTruth = 9754, // Boss->self, no cast, single-target
    TheWord = 9376, // Helper->self, no cast, range 100 circle, resolves divine commandments
}

public enum SID : uint
{
    DivineCommandmentFlee = 1424, // none->player
    DivineCommandmentTurn = 1425, // none->player
}

public enum IconID : uint
{
    CommandFlee = 123, // player
    CommandTurn = 124, // player
}

public enum TetherID : uint
{
    ShadePair = 1, // Shade->Shade
    ShadePlayer = 17, // Shade->player
}
