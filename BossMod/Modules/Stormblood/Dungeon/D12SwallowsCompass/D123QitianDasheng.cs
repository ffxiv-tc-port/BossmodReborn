namespace BossMod.Stormblood.Dungeon.D12SwallowsCompass.D123QitianDasheng;

public enum OID : uint
{
    Boss = 0x21D9, // R=2.400
    ShadowOfTheSage = 0x21DA, // R=2.400
    Adds = 0x2232, // R=1.050
    Helper = 0x18D6 // R=0.500
}

public enum AID : uint
{
    AutoAttack = 871, // attack, single-target
    AutoAttackAdd = 870, // Adds->player, no cast, single-target
    TheShortEnd = 11174, // Boss->player, 3.0s cast, single-target
    TheLongEnd = 11175, // Boss->self, no cast, range 60+R width 6 rect
    BothEndsOut = 11176, // Boss->self, 6.0s cast, range 8 circle
    BothEndsIn = 11177, // Boss->self, 6.0s cast, range 30 circle
    MountHuaguo = 11178, // Boss->self, 3.0s cast, range 60+R circle
    FiveFingeredPunishment = 11179, // Boss->player, 5.0s cast, range 6 circle
    Teleport = 11180, // Boss/ShadowOfTheSage->location, no cast, single-target
    TheLongEndShadow = 11181, // ShadowOfTheSage->self, no cast, range 40+R width 6 rect
    BothEndsOutShadow = 11182, // ShadowOfTheSage->self, 7.0s cast, range 8 circle
    BothEndsInShadow = 11183, // ShadowOfTheSage->self, 7.0s cast, range 30 circle
    FiveFingeredPunishmentShadow = 11184, // ShadowOfTheSage->players, 5.0s cast, range 6 circle
    SecondHeaven = 11185, // Boss->self, 4.0s cast, range 40+R circle
    SplittingHairs = 11186, // Boss->self, 4.0s cast, single-target
    SplittingHairsShadow = 11187, // ShadowOfTheSage->self, 10.0s cast, single-target
    EqualOfHeaven = 11188, // Helper->location, 3.0s cast, range 4 circle
    TheShortEndShadow = 11527, // ShadowOfTheSage->player, 3.0s cast, single-target
    MountHuaguoShadow = 11528 // ShadowOfTheSage->self, 3.0s cast, range 60+R circle
}

public enum IconID : uint
{
    FiveFingeredPunishment = 62 // player->self
}

public enum TetherID : uint
{
    TheLongEnd = 41 // tethered bait
}

sealed class TheShortEnd(BossModule module) : Components.SingleTargetCasts(module, [(uint)AID.TheShortEnd, (uint)AID.TheShortEndShadow]);
sealed class TheLongEnd(BossModule module) : Components.BaitAwayTethers(module, new AOEShapeRect(62.4f, 3f), (uint)TetherID.TheLongEnd, (uint)AID.TheLongEnd, activationDelay: 5.1d)
{
    // 本尊與分身的技能編號不同，判定後只移除打出那一下的那隻；全部打完才重算下一次的時間。
    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID is (uint)AID.TheLongEnd or (uint)AID.TheLongEndShadow)
        {
            ++NumCasts;
            for (var i = CurrentBaits.Count - 1; i >= 0; --i)
            {
                if (CurrentBaits[i].Source == caster)
                {
                    CurrentBaits.RemoveAt(i);
                }
            }
        }
    }

    public override void OnUntethered(Actor source, ActorTetherInfo tether)
    {
        base.OnUntethered(source, tether);
        if (CurrentBaits.Count == 0)
        {
            activation = default;
        }
    }

    public override void Update()
    {
        base.Update();
        if (CurrentBaits.Count == 0)
        {
            activation = default;
        }
    }
}
sealed class BothEndsOut(BossModule module) : Components.SimpleAOEGroups(module, [(uint)AID.BothEndsOut, (uint)AID.BothEndsOutShadow], 8f);
// 貼近王才不會中。
sealed class BothEndsIn(BossModule module) : Components.SimpleAOEGroups(module, [(uint)AID.BothEndsIn, (uint)AID.BothEndsInShadow], new AOEShapeDonut(6f, 30f));
sealed class MountHuaguo(BossModule module) : Components.RaidwideCasts(module, [(uint)AID.MountHuaguo, (uint)AID.MountHuaguoShadow]);
sealed class FiveFingeredPunishment(BossModule module) : Components.StackWithCastTargets(module, (uint)AID.FiveFingeredPunishment, 6f, 4, 4);
sealed class FiveFingeredPunishmentShadow(BossModule module) : Components.StackWithCastTargets(module, (uint)AID.FiveFingeredPunishmentShadow, 6f, 4, 4);
sealed class SecondHeaven(BossModule module) : Components.RaidwideCast(module, (uint)AID.SecondHeaven);
sealed class EqualOfHeaven(BossModule module) : Components.SimpleAOEs(module, (uint)AID.EqualOfHeaven, 4f);

// 只算本尊的擊退。
sealed class TheLongEndKnockback(BossModule module) : Components.GenericKnockback(module, (uint)AID.TheLongEnd, stopAtWall: false)
{
    private static readonly AOEShapeRect _shape = new(62.4f, 3f);
    private Actor? _source;
    private Actor? _target;
    private DateTime _activation;
    private readonly Knockback[] _kb = new Knockback[1];

    public override ReadOnlySpan<Knockback> ActiveKnockbacks(int slot, Actor actor)
    {
        if (_source == null || _target == null)
        {
            return [];
        }

        _kb[0] = actor == _target
            ? new(_source.Position, 20f, _activation)
            : new(_source.Position, 20f, _activation, _shape, Angle.FromDirection(_target.Position - _source.Position));
        return _kb;
    }

    public override void OnTethered(Actor source, ActorTetherInfo tether)
    {
        if (tether.ID == (uint)TetherID.TheLongEnd && source.OID == (uint)OID.Boss)
        {
            _source = source;
            _target = WorldState.Actors.Find(tether.Target);
            _activation = WorldState.FutureTime(5.1d);
        }
    }

    public override void OnUntethered(Actor source, ActorTetherInfo tether)
    {
        if (source == _source && tether.ID == (uint)TetherID.TheLongEnd)
        {
            _source = null;
            _target = null;
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        base.OnEventCast(caster, spell);
        if (spell.Action.ID == (uint)AID.TheLongEnd)
        {
            _source = null;
            _target = null;
        }
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (_source != null && _target == actor && !IsImmune(slot, _activation))
        {
            // 站到被打飛 20 碼後仍在場內的位置
            var center = Arena.Center;
            var origin = _source.Position;
            hints.AddForbiddenZone(p => (p + 20f * (p - origin).Normalized()).InCircle(center, 19.5f) ? 1f : default, _activation);
        }
    }
}

sealed class BothEndsOutKnockback(BossModule module) : Components.SimpleKnockbackGroups(module, [(uint)AID.BothEndsOut, (uint)AID.BothEndsOutShadow], 30f, shape: new AOEShapeCircle(8f), stopAtWall: false)
{
    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints) { }
}

sealed class D123QitianDashengStates : StateMachineBuilder
{
    public D123QitianDashengStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<TheShortEnd>()
            .ActivateOnEnter<TheLongEnd>()
            .ActivateOnEnter<TheLongEndKnockback>()
            .ActivateOnEnter<BothEndsOut>()
            .ActivateOnEnter<BothEndsOutKnockback>()
            .ActivateOnEnter<BothEndsIn>()
            .ActivateOnEnter<MountHuaguo>()
            .ActivateOnEnter<FiveFingeredPunishment>()
            .ActivateOnEnter<FiveFingeredPunishmentShadow>()
            .ActivateOnEnter<SecondHeaven>()
            .ActivateOnEnter<EqualOfHeaven>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>()
            .Raw.Update = () =>
            {
                if (!module.PrimaryActor.IsDeadOrDestroyed)
                {
                    return false;
                }

                var shadows = module.Enemies((uint)OID.ShadowOfTheSage);
                var count = shadows.Count;
                for (var i = 0; i < count; ++i)
                {
                    if (!shadows[i].IsDeadOrDestroyed)
                    {
                        return false;
                    }
                }

                return true;
            };
    }
}

[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "The Combat Reborn Team (LTS), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 536, NameID = 7203)]
public sealed class D123QitianDasheng(WorldState ws, Actor primary) : BossModule(ws, primary, new(15f, -245f), new ArenaBoundsCircle(19.5f))
{
    // 滅團後本尊與分身都留在原地脫離戰鬥：重建模組。只看本尊會在牠先倒下時誤判成滅團。
    public override bool CheckReset()
    {
        if (PrimaryActor.InCombat)
        {
            return false;
        }
        var shadows = Enemies((uint)OID.ShadowOfTheSage);
        var count = shadows.Count;
        for (var i = 0; i < count; ++i)
        {
            if (shadows[i].InCombat && !shadows[i].IsDeadOrDestroyed)
            {
                return false;
            }
        }
        return true;
    }

    // 手下要在集氣滿之前打完 ⇒ 手下優先。
    protected override void CalculateModuleAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        var count = hints.PotentialTargets.Count;
        for (var i = 0; i < count; ++i)
        {
            var e = hints.PotentialTargets[i];
            if (e.Actor.OID == (uint)OID.Adds)
            {
                e.Priority = 1;
            }
        }
    }

    protected override void DrawEnemies(int pcSlot, Actor pc)
    {
        Arena.Actor(PrimaryActor);
        Arena.Actors(Enemies((uint)OID.ShadowOfTheSage));
        Arena.Actors(Enemies((uint)OID.Adds));
    }
}
