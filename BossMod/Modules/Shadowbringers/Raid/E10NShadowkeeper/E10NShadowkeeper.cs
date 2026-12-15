namespace BossMod.Shadowbringers.Raid.E10NShadowkeeper;

public enum OID : uint
{
    Boss = 0x3062, // R6.300, Shadowkeeper
    Helper = 0x233C, // R0.500
    ShadowSlash = 0x3061, // R6.300, left/right shadow
    ShadowImplosion = 0x3063, // R6.300, forward/backward shadow
    ShadowClone = 0x3064, // R4.500, warrior / barbs / cloak
    Voidgate = 0x3065, // R1.000
}

public enum AID : uint
{
    AutoAttack = 23305, // Boss->player, no cast, single-target
    BossMove = 23304, // Boss->location, no cast, single-target

    ForwardImplosion = 22196, // Boss->self, 6.0s cast, range 70 180-degree cone
    ForwardShadowImplosion = 22197, // ShadowImplosion->self, 6.0s cast, range 70 180-degree cone
    ForwardShadowImplosionVis = 22198, // Boss->self, 6.0s cast, single-target
    BackwardImplosion = 22199, // Boss->self, 6.0s cast, range 70 180-degree cone
    BackwardShadowImplosion = 22200, // ShadowImplosion->self, 6.0s cast, range 70 180-degree cone
    BackwardShadowImplosionVis = 22201, // Boss->self, 6.0s cast, single-target
    ForwardShadowImplosionVis2 = 22208, // Boss->self, 6.0s cast, single-target
    ForwardShadowImplosionHit2 = 22209, // Boss->self, no cast, single-target

    DeepshadowNova = 22245, // Boss->self, 5.0s cast, single-target
    DeepshadowNovaAOE = 22247, // Helper->self, 5.5s cast, range 80 circle

    SpawnShadow = 22230, // Boss->self, 4.0s cast, single-target
    ShadowJump = 22231, // ShadowClone->location, no cast, single-target
    ShadowJump2 = 22232, // ShadowClone->location, no cast, single-target
    ShadowWarrior = 22242, // Boss->self, 3.0s cast, single-target

    BarbsOfAgonyVis = 22339, // ShadowClone->self, 5.0s cast, single-target
    BarbsOfAgony = 22233, // ShadowClone->self, 6.0s cast, range 70 cone
    BarbsOfAgonyShadow = 23334, // ShadowImplosion->self, 6.0s cast, range 60 180-degree cone

    FadeToShadow = 22234, // Boss->self, 4.0s cast, single-target
    CloakOfShadows = 22235, // ShadowClone->self, 5.0s cast, single-target
    CloakOfShadowsAOE = 23313, // Helper->self, 7.5s cast, range 20 circle

    ThroneOfShadow = 22215, // Helper->self, 6.5s cast, range 16 circle
    DistantScream = 22214, // Helper->self, 5.5s cast, range 80 circle (knockback)

    UmbraSmash = 23467, // Boss->player, 4.0s cast, single-target
    UmbraSmashHit = 22228, // Boss->player, no cast, single-target
    ShadowsEdgeVis = 23307, // Boss->self, 4.0s cast, single-target
    ShadowsEdge = 22229, // Boss->player, no cast, range 50 width 8 rect

    LeftGigaSlash = 22193, // Boss->self, 6.0s cast, range 70 180-degree cone
    RightGigaSlash = 22190, // Boss->self, 6.0s cast, range 70 180-degree cone
    LeftShadowSlash = 22194, // ShadowSlash->self, 6.0s cast, range 70 180-degree cone
    RightShadowSlash = 22191, // ShadowSlash->self, 6.0s cast, range 70 180-degree cone
    LeftShadowSlashVis = 22195, // Boss->self, 6.0s cast, single-target
    LeftShadowSlashVis2 = 22205, // Boss->self, 6.0s cast, single-target
    LeftShadowSlashHit2 = 22206, // Boss->self, no cast, single-target
    RightShadowSlashVis = 22192, // Boss->self, 6.0s cast, single-target
    RightShadowSlashVis2 = 22202, // Boss->self, 6.0s cast, single-target
    RightShadowSlashHit2 = 22203, // Boss->self, no cast, single-target

    Voidgate = 22237, // Boss->self, 4.0s cast, single-target
    VoidPulse = 22238, // Helper->self, 4.0s cast, range 100 circle
    VoidgateResolve = 22220, // Helper->self, no cast
    VoidgateResolve2 = 23309, // Helper->self, no cast

    ShadowyEruption = 22239, // Boss->self, 3.0s cast, single-target
    ShadowyEruptionAlt = 22240, // Boss->self, 3.0s cast, single-target
    ShadowyEruptionAOE = 22241, // Helper->self, 3.0s cast, range 6 circle
}

public enum TetherID : uint
{
    ShadowWarrior = 131, // Boss<->ShadowClone
}

public enum IconID : uint
{
    ShadowsEdge = 230, // player
}

sealed class DeepshadowNova(BossModule module) : Components.RaidwideCast(module, (uint)AID.DeepshadowNovaAOE);
sealed class VoidPulse(BossModule module) : Components.RaidwideCast(module, (uint)AID.VoidPulse);

// 擊退 12 碼照錄影量；場地邊緣沒有牆，被推出去會掉下去。
sealed class DistantScream(BossModule module) : Components.SimpleKnockbacks(module, (uint)AID.DistantScream, 12f)
{
    private const float SafeHalfWidth = 23f; // 比場地再內縮 1.5 碼

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (Casters.Count == 0)
        {
            return;
        }
        ref readonly var c = ref Casters.Ref(0);
        if (!IsImmune(slot, c.Activation))
        {
            var center = Arena.Center;
            var origin = c.Origin;
            var distance = c.Distance;
            hints.AddForbiddenZone(p => (p + distance * (p - origin).Normalized()).InSquare(center, SafeHalfWidth) ? 1f : 0f, c.Activation);
        }
    }
}

sealed class ThroneOfShadow(BossModule module) : Components.SimpleAOEs(module, (uint)AID.ThroneOfShadow, 16);
sealed class CloakOfShadows(BossModule module) : Components.SimpleAOEs(module, (uint)AID.CloakOfShadowsAOE, 20);
sealed class ShadowyEruption(BossModule module) : Components.SimpleAOEs(module, (uint)AID.ShadowyEruptionAOE, 6);
sealed class UmbraSmash(BossModule module) : Components.SingleTargetCast(module, (uint)AID.UmbraSmash);

sealed class Implosions(BossModule module) : Components.SimpleAOEGroups(module, [(uint)AID.ForwardImplosion, (uint)AID.BackwardImplosion, (uint)AID.ForwardShadowImplosion, (uint)AID.BackwardShadowImplosion], new AOEShapeCone(70, 90.Degrees()));
sealed class GigaSlash(BossModule module) : Components.SimpleAOEGroups(module, [(uint)AID.LeftGigaSlash, (uint)AID.RightGigaSlash, (uint)AID.LeftShadowSlash, (uint)AID.RightShadowSlash], new AOEShapeCone(70, 90.Degrees()));
sealed class BarbsOfAgony(BossModule module) : Components.SimpleAOEGroups(module, [(uint)AID.BarbsOfAgony, (uint)AID.BarbsOfAgonyShadow], new AOEShapeCone(70, 90.Degrees()));

// 頭上標記後約 4.4 秒，首領朝被標記的人放直線死刑；上游讀條一結束就收掉，比判定早約 0.4 秒。
sealed class ShadowsEdge(BossModule module) : Components.BaitAwayIcon(module, new AOEShapeRect(50f, 4f), (uint)IconID.ShadowsEdge, (uint)AID.ShadowsEdge, 4.4d, tankbuster: true);

sealed class Voidgate(BossModule module) : Components.GenericTowers(module, (uint)AID.VoidPulse, prioritizeInsufficient: true)
{
    private static readonly WPos[] gatePositions =
    [
        new(100f, 110f), new(100f, 90f), new(110f, 100f), new(90f, 100f),
        new(107.071f, 107.071f), new(92.929f, 107.071f), new(107.071f, 92.929f), new(92.929f, 92.929f)
    ];

    public override void OnEventEnvControl(byte index, uint state)
    {
        if (index >= gatePositions.Length)
        {
            return;
        }

        var pos = gatePositions[index];
        if (state == 0x00020001u)
        {
            Towers.Add(new(pos, 3f, minSoakers: 2, maxSoakers: 2, activation: WorldState.FutureTime(14.2d)));
        }
        else if ((state & 0xFFFFu) == 0x0004u)
        {
            var count = Towers.Count;
            for (var i = count - 1; i >= 0; --i)
            {
                if (Towers[i].Position.AlmostEqual(pos, 1f))
                {
                    Towers.RemoveAt(i);
                }
            }
        }
    }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == WatchedAction)
        {
            var activation = Module.CastFinishAt(spell);
            var towers = CollectionsMarshal.AsSpan(Towers);
            var len = towers.Length;
            for (var i = 0; i < len; ++i)
            {
                towers[i].Activation = activation;
            }
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == WatchedAction)
        {
            ++NumCasts;
            Towers.Clear();
        }
    }
}

sealed class E10NShadowkeeperStates : StateMachineBuilder
{
    public E10NShadowkeeperStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<DeepshadowNova>()
            .ActivateOnEnter<Implosions>()
            .ActivateOnEnter<GigaSlash>()
            .ActivateOnEnter<BarbsOfAgony>()
            .ActivateOnEnter<CloakOfShadows>()
            .ActivateOnEnter<ShadowyEruption>()
            .ActivateOnEnter<ThroneOfShadow>()
            .ActivateOnEnter<DistantScream>()
            .ActivateOnEnter<UmbraSmash>()
            .ActivateOnEnter<ShadowsEdge>()
            .ActivateOnEnter<Voidgate>()
            .ActivateOnEnter<VoidPulse>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}

// 場地＝台服碰撞的 50×50 正方形地板，內縮 0.5 碼。
[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "croizat (ported from upstream and modified by The Combat Reborn Team - LTS), ffxiv-tc-port", Expansion = BossModuleInfo.Expansion.Shadowbringers, Category = BossModuleInfo.Category.Raid, GroupType = BossModuleInfo.GroupType.CFC, GroupID = 747u, NameID = 9769u, SortOrder = 1)]
public sealed class E10NShadowkeeper(WorldState ws, Actor primary) : BossModule(ws, primary, new(100, 100), new ArenaBoundsSquare(24.5f))
{
    protected override void DrawEnemies(int pcSlot, Actor pc)
    {
        Arena.Actor(PrimaryActor);
        Arena.Actors(Enemies((uint)OID.ShadowClone), Colors.Object);
        Arena.Actors(Enemies((uint)OID.ShadowImplosion), Colors.Object);
        Arena.Actors(Enemies((uint)OID.ShadowSlash), Colors.Object);
    }
}
