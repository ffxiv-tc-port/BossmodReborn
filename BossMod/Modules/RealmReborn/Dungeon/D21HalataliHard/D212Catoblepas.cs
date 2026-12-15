namespace BossMod.RealmReborn.Dungeon.D21HalataliHard.D212Catoblepas;

public enum OID : uint
{
    Boss = 0xAC9, // R4.6
    Eye = 0xACA,
    EyePart = 0xACF,
    Helper = 0x1B2 // R0.5
}

public enum AID : uint
{
    AutoAttack = 870, // Boss->player, no cast, single-target
    DemonEye = 2099, // Boss->self, 8.0s cast, party-wide petrification; prevented by the Gloam buff from a Shadowy Orb
    BullCharge = 2101, // Boss->self, no cast, range 4+R width 3 rect
    ColdStare = 2102, // Boss->self, 2.5s cast, range 40+R 90-degree cone
    JettaturaVisual = 2103, // Boss->self, 2.0s cast, single-target
    Jettatura = 2104, // Helper->location, 4.0s cast, range 8 circle
    BestialRoar = 2105 // Boss->self, no cast, range 50+R circle, repeats while the eye part is alive
}

public enum SID : uint
{
    Gloam = 476 // none->player
}

sealed class ColdStare(BossModule module) : Components.SimpleAOEs(module, (uint)AID.ColdStare, new AOEShapeCone(44.6f, 45f.Degrees()));
sealed class Jettatura(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Jettatura, 8f);

sealed class DemonEye(BossModule module) : Components.CastHint(module, (uint)AID.DemonEye, "Use a Shadowy Orb!", true)
{
    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (Active && actor.FindStatus((uint)SID.Gloam) == null)
            hints.Add(Loc.T("Use a Shadowy Orb!"));
    }
}

sealed class BestialRoar(BossModule module) : Components.RaidwideInstant(module, (uint)AID.BestialRoar, 4.1d)
{
    private readonly List<Actor> _parts = module.Enemies((uint)OID.EyePart);

    private bool PartAlive()
    {
        var count = _parts.Count;
        for (var i = 0; i < count; ++i)
        {
            var p = _parts[i];
            if (!p.IsDead && p.IsTargetable)
                return true;
        }
        return false;
    }

    public override void Update()
    {
        if (Activation != default && (!PartAlive() || Activation.AddSeconds(2d) < WorldState.CurrentTime))
            Activation = default;
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        var id = spell.Action.ID;
        if (id == (uint)AID.JettaturaVisual)
        {
            if (PartAlive())
                Activation = WorldState.FutureTime(Delay);
        }
        else if (id == WatchedAction)
        {
            ++NumCasts;
            Activation = PartAlive() ? WorldState.FutureTime(8.1d) : default;
        }
    }
}

sealed class D212CatoblepasStates : StateMachineBuilder
{
    public D212CatoblepasStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<DemonEye>()
            .ActivateOnEnter<ColdStare>()
            .ActivateOnEnter<Jettatura>()
            .ActivateOnEnter<BestialRoar>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}

// 沒有錄影：場地＝碰撞地板裡放得下的最大圓（比房間小，保守側）扣掉四座幽暗珠台座。
[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "Nonu (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 21, NameID = 2598)]
public sealed class D212Catoblepas(WorldState ws, Actor primary) : BossModule(ws, primary, arena.Center, arena)
{
    private static readonly ArenaBoundsComplex arena = new([new Circle(new(149f, 225f), 20.5f)],
        [new Circle(new(143.75f, 210.62f), 2.3f), new Circle(new(163.38f, 219.75f), 2.3f), new Circle(new(134.62f, 230.25f), 2.3f), new Circle(new(154.25f, 239.38f), 2.3f)]);
}
