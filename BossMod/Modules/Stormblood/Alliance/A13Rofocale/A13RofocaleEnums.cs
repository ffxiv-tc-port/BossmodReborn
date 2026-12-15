namespace BossMod.Stormblood.Alliance.A13Rofocale;

public enum OID : uint
{
    Boss = 0x1FAF, // R5.850
    Helper = 0x18D6, // R0.500
    RofocaleClone = 0x2026, // R5.850, casts Maverick
    Archaeodemon = 0x1FC3, // R1.950
    Embrace = 0x20B7, // R1.000
    DarkCircle1 = 0x1EA7F4, // R0.500, EventObj (Dark Geas)
    DarkCircle2 = 0x1EA873, // R0.500, EventObj
    DarkCircle3 = 0x1EA874, // R0.500, EventObj
    DarkCircle4 = 0x1EA875, // R0.500, EventObj
    DarkCircle5 = 0x1EA876, // R0.500, EventObj
    DarkCircle6 = 0x1EA877, // R0.500, EventObj
    DarkCircle7 = 0x1EA878, // R0.500, EventObj
    DarkCircle8 = 0x1EA879, // R0.500, EventObj
    DarkCircle9 = 0x1EA87A, // R0.500, EventObj
    DarkCircle10 = 0x1EA87B, // R0.500, EventObj
    DarkCircle11 = 0x1EA87C, // R0.500, EventObj
    DarkCircle12 = 0x1EA87D, // R0.500, EventObj
}

public enum AID : uint
{
    AutoAttack = 871, // Boss->player, no cast, single-target
    AutoAttackArchaeodemon = 872, // Archaeodemon->player, no cast, single-target

    CrushHelm1 = 9856, // Boss->self, 3.0s cast, single-target, tankbuster visual
    CrushHelm2 = 9857, // Helper->player, no cast, single-target
    CrushHelm3 = 9858, // Boss->player, no cast, single-target

    Chariot = 9844, // Boss->players, 3.0s cast, width 10 rect charge
    CryOfVictory1 = 9845, // Boss->self, 3.0s cast, range 60 180-degree cone
    CryOfVictory2 = 10060, // Boss->self, 3.0s cast, range 60 180-degree cone
    CrushWeaponVisual = 9859, // Boss->self, 3.5s cast, single-target
    CrushWeapon = 9860, // Helper->location, 3.5s cast, range 6 circle

    TrampleStart = 9846, // Boss->self, 4.5s cast, range 1 circle, figure-8 charge
    Trample1 = 9847, // Helper->self, no cast, range 10 width 10 rect
    Trample2 = 9848, // Helper->self, no cast, range ?-15 donut
    Trample3 = 9849, // Helper->self, no cast, range ?-15 donut
    Trample4 = 9850, // Helper->self, no cast, range ?-15 donut
    Trample5 = 9851, // Helper->self, no cast, range 20 width 10 rect
    Trample6 = 9852, // Helper->self, no cast, range ?-15 donut
    Trample7 = 9853, // Helper->self, no cast, range ?-15 donut
    Trample8 = 9854, // Helper->self, no cast, range ?-15 donut
    TrampleEnd = 9855, // Helper->self, no cast, range 10 width 10 rect

    Maverick1 = 9865, // RofocaleClone/Boss->location, 6.0s cast, range 60 width 16 rect
    Maverick2 = 10022, // RofocaleClone/Boss->location, 6.0s cast, range 60 width 16 rect
    Maverick3 = 10036, // RofocaleClone/Boss->location, 1.0s cast, range 60 width 16 rect
    MaverickUnknown = 9868, // Helper->location, no cast, range 10 width 10 rect

    EmbraceVisual = 9861, // Boss->self, 2.0s cast, single-target
    EmbracePlace = 9862, // Helper->location, 3.0s cast, range 3 circle
    EmbraceTrigger = 9863, // Helper->self, no cast, range 7 circle

    DarkGeas = 9864, // Boss->self, 3.0s cast, single-target, visual
    HeavenlySubjugation1 = 9866, // Boss->self, 3.5s cast, single-target, raidwide visual
    HeavenlySubjugation2 = 9867, // Helper->location, no cast, range 60 width 60 rect
    PompAndCircumstance = 9869, // Boss->self, 5.0s cast, range 60 circle, damage fall off

    Karma = 9842, // Archaeodemon->self, 3.0s cast, range 30 90-degree cone
    UnholyDarkness = 9843, // Archaeodemon->location, 3.5s cast, range 8 circle
}

public enum SID : uint
{
    Sprint = 481, // none->Helper/Boss
}

public enum IconID : uint
{
    Chariot = 23, // player
}
