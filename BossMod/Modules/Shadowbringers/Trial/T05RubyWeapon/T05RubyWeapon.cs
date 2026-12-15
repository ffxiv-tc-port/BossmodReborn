namespace BossMod.Shadowbringers.Trial.T05RubyWeapon;

// 首領 OID 沒有台服錄影：上游記錄的 0x2CDC 為主；同模型（ModelChara 2814）的 0x2CE2 一併註冊。
// 奈爾型態由同一個模組追到戰鬥結束（照上游），不另外以奈爾型態當首領註冊，否則第二階段會同時有兩個模組。
public enum OID : uint
{
    Boss = 0x2CDC, // R=8.500
    BossCandidateB = 0x2CE2,
    NaelForm = 0x2CDF, // R=8.500
    Helper = 0x233C, // R=0.500
    RavensImageHelper = 0x2DAD, // R=2.550
    RavensImageRage = 0x2CE0, // R=2.550
    RavensImageGrief = 0x2CE1, // R=2.550
    MarkIIComet = 0x2CDE, // R=1.920
    Comet = 0x2D9A // R=1.920
}

public enum AID : uint
{
    Flexiclaw = 19090, // Boss->self, 3.0s cast, single-target
    Ravensclaw = 19091, // Boss->self, 7.0s cast, range 8 circle
    SpikeOfFlameLarge = 19092, // Helper->self, 0.5s cast, range 8 circle
    SpikeOfFlameSmall = 19093, // Helper->self, 0.5s cast, range 6 circle
    Liquefaction = 19094, // Boss->self, 4.0s cast, single-target
    Undermine = 19095, // Undermine, 4.0s base cast
    Retract = 19096, // Boss->self, 0.9s cast, single-target
    Helicoclaw = 19097, // Boss->self, 6.0s cast, single-target
    CutAndRun = 19100, // Cut and Run, 5.0s base cast, single-target
    RubyDynamics = 19104, // Boss->self, 5.0s cast, range ?-40 donut
    Ravensflight = 19105, // Boss->self, 8.0s cast, single-target
    OptimizedUltima = 19112, // Boss->self, 4.0s cast, range 40 circle
    OptimizedUltimaEnrage = 19113, // Optimized Ultima, 15.0s base cast, 40y circle
    MeteorProject = 19114, // NaelForm->self, 3.0s cast, single-target
    DalamudImpact = 19118, // Helper->self, no cast, range 40 circle
    MagitekComet = 19120, // NaelForm->self, 3.0s cast, single-target
    MagitekMeteor = 19121, // NaelForm->self, 3.0s cast, single-target
    MagitekMeteorLOS = 19122, // Helper->self, no cast, range 50 circle
    Burst = 19124, // Comet->self, 1.5s cast, range 8 circle
    MarkIIMagitekComet = 19126, // NaelForm->self, 3.0s cast, single-target
    HeavyImpact = 19129, // MarkIIComet->self, no cast, range 40 circle
    BradamanteVisual = 19131, // NaelForm->self, 4.0s cast, single-target
    Bradamante = 19132, // Helper->self, 5.0s cast, range 40 width 6 rect
    NegativePersonae = 19133, // NaelForm->self, 3.0s cast, single-target
    RubyClaw = 19135, // RavensImageRage/RavensImageGrief->player, 4.0s cast, single-target
    RubyClawRepeat = 19136, // RavensImageRage/RavensImageGrief->player, no cast, single-target
    RubyFlare = 19137, // Ruby Flare, 4.0s base cast, 40y circle
    HomingLasersVisual = 19138, // Boss->self, 4.0s cast, single-target
    HomingLasers = 19139, // Helper->player, 5.0s cast, range 6 circle
    HighPoweredHomingLasersVisual = 19140, // Boss->self, 5.0s cast, single-target
    HighPoweredHomingLasers = 19141, // Helper->players, 5.5s cast, range 6 circle
    RubyRay = 19142, // Boss->self, 5.0s cast, range 40 width 17 rect
    Stamp = 19143, // Boss->player, 5.0s cast, single-target
    Outrage = 19144, // Outrage, 7.0s base cast, 40y circle
    HelicoclawFirst = 19714, // Helper->self, 6.7s cast, range 6 circle
    HelicoclawRest = 19715, // Helper->self, 1.2s cast, range 6 circle
    Landing = 20011, // Comet->self, 6.0s cast, range 40 circle
    MeteorStream = 20071, // spread marker
    MeteorStreamAlt = 20072, // ?->player, no cast, range 4 circle, spread
    MeteorStreamVisual = 20081 // NaelForm->self, 4.0s cast, single-target
}

public enum SID : uint
{
    BlindToRage = 2208, // So consumed by inner rage that the feelings of others pale by comparison. Attacks of players under a Pall of Rage are ineffective.
    BlindToGrief = 2209, // So consumed by inner grief that the feelings of others pale by comparison. Attacks of players under a Pall of Grief are ineffective.
    PallOfRage = 2210, // Afflicted with an unaccountable feeling of anger. Attacks are ineffective against targets Blind to Rage.
    PallOfGrief = 2211 // Afflicted with an unaccountable feeling of loss. Attacks are ineffective against targets Blind to Grief.
}

public enum IconID : uint
{
    HighPoweredHomingLasers = 62, // player->self
    HomingLasers = 139, // player->self
    MeteorStream = 224 // player->self
}

sealed class OptimizedUltima(BossModule module) : Components.RaidwideCast(module, (uint)AID.OptimizedUltima);
sealed class Raidwides(BossModule module) : Components.RaidwideCasts(module, [(uint)AID.RubyFlare, (uint)AID.Outrage]);
sealed class OptimizedUltimaEnrage(BossModule module) : Components.CastHint(module, (uint)AID.OptimizedUltimaEnrage, "Enrage!", true);
sealed class Stamp(BossModule module) : Components.SingleTargetCast(module, (uint)AID.Stamp);
sealed class RubyClaw(BossModule module) : Components.SingleTargetCast(module, (uint)AID.RubyClaw, "Tankbuster x5");
sealed class RubyRay(BossModule module) : Components.SimpleAOEs(module, (uint)AID.RubyRay, new AOEShapeRect(40f, 8.5f));
sealed class Ravensclaw(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Ravensclaw, 8f);
sealed class SpikeOfFlameLarge(BossModule module) : Components.SimpleAOEs(module, (uint)AID.SpikeOfFlameLarge, 8f);
sealed class SpikeOfFlameSmall(BossModule module) : Components.SimpleAOEs(module, (uint)AID.SpikeOfFlameSmall, 6f);
sealed class Helicoclaw(BossModule module) : Components.SimpleAOEGroups(module, [(uint)AID.HelicoclawFirst, (uint)AID.HelicoclawRest], 6f);
sealed class HomingLasers(BossModule module) : Components.SpreadFromIcon(module, (uint)IconID.HomingLasers, (uint)AID.HomingLasers, 6f, 4.9d);
sealed class HighPoweredHomingLasers(BossModule module) : Components.StackWithIcon(module, (uint)IconID.HighPoweredHomingLasers, (uint)AID.HighPoweredHomingLasers, 6f, 5.5d, 4, maxCasts: 2);
sealed class RubyDynamics(BossModule module) : Components.SimpleAOEs(module, (uint)AID.RubyDynamics, new AOEShapeDonut(8.5f, 40f));
sealed class Bradamante(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Bradamante, new AOEShapeRect(40f, 3f));
sealed class Liquefaction(BossModule module) : Components.CastHint(module, (uint)AID.Liquefaction, "Quicksand: stand on the cracks!");
sealed class Undermine(BossModule module) : Components.CastHint(module, (uint)AID.Undermine, "Cracks explode: move away from them!");
sealed class Ravensflight(BossModule module) : Components.CastHint(module, (uint)AID.Ravensflight, "Dodge the charges!");
// 結算有同名同範圍的兩個 AID（20071／20072），分不出哪個對哪個點名；只認一個時另一個的點名會一直留著。
sealed class MeteorStream(BossModule module) : Components.SpreadFromIcon(module, (uint)IconID.MeteorStream, (uint)AID.MeteorStream, 4f, 4.1d)
{
    public override void OnEventCast(Actor caster, ActorCastEvent spell)
        => base.OnEventCast(caster, spell.Action.ID == (uint)AID.MeteorStreamAlt ? spell with { Action = ActionID.MakeSpell(AID.MeteorStream) } : spell);
}
sealed class Landing(BossModule module) : Components.CastHint(module, (uint)AID.Landing, "Proximity damage: move away from the comets!");
sealed class Burst(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Burst, 8f);

sealed class Personae(BossModule module) : Components.GenericInvincible(module)
{
    private readonly List<Actor> _forbidden = [];

    protected override ReadOnlySpan<Actor> ForbiddenTargets(int slot, Actor actor)
    {
        _forbidden.Clear();
        var rage = actor.FindStatus((uint)SID.PallOfRage) != null;
        var grief = actor.FindStatus((uint)SID.PallOfGrief) != null;
        if (!rage && !grief)
        {
            return [];
        }

        AddImages(Module.Enemies((uint)OID.RavensImageRage), rage, grief);
        AddImages(Module.Enemies((uint)OID.RavensImageGrief), rage, grief);
        return CollectionsMarshal.AsSpan(_forbidden);
    }

    private void AddImages(List<Actor> images, bool rage, bool grief)
    {
        for (var i = 0; i < images.Count; ++i)
        {
            var a = images[i];
            if (rage && a.FindStatus((uint)SID.BlindToRage) != null || grief && a.FindStatus((uint)SID.BlindToGrief) != null)
            {
                _forbidden.Add(a);
            }
        }
    }
}

sealed class MagitekMeteor(BossModule module) : Components.GenericLineOfSightAOE(module, (uint)AID.MagitekMeteorLOS, 50f)
{
    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.Landing)
        {
            Refresh(WorldState.FutureTime(10.5d));
        }
        else if (spell.Action.ID == (uint)AID.MagitekMeteorLOS)
        {
            Modify(null, []);
        }
    }

    public override void OnActorDestroyed(Actor actor)
    {
        if (actor.OID == (uint)OID.Comet && Origin != null)
        {
            Refresh(NextExplosion);
        }
    }

    private void Refresh(DateTime activation)
    {
        var comets = Module.Enemies((uint)OID.Comet);
        var blockers = new List<(WPos, float)>(comets.Count);
        for (var i = 0; i < comets.Count; ++i)
        {
            var c = comets[i];
            if (!c.IsDestroyed)
            {
                blockers.Add((c.Position, c.HitboxRadius));
            }
        }
        Modify(Arena.Center, blockers, activation);
    }
}

sealed class T05RubyWeaponStates : StateMachineBuilder
{
    public T05RubyWeaponStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<OptimizedUltima>()
            .ActivateOnEnter<Raidwides>()
            .ActivateOnEnter<OptimizedUltimaEnrage>()
            .ActivateOnEnter<Stamp>()
            .ActivateOnEnter<RubyClaw>()
            .ActivateOnEnter<RubyRay>()
            .ActivateOnEnter<Ravensclaw>()
            .ActivateOnEnter<SpikeOfFlameLarge>()
            .ActivateOnEnter<SpikeOfFlameSmall>()
            .ActivateOnEnter<Helicoclaw>()
            .ActivateOnEnter<HomingLasers>()
            .ActivateOnEnter<HighPoweredHomingLasers>()
            .ActivateOnEnter<RubyDynamics>()
            .ActivateOnEnter<Bradamante>()
            .ActivateOnEnter<Liquefaction>()
            .ActivateOnEnter<Undermine>()
            .ActivateOnEnter<Ravensflight>()
            .ActivateOnEnter<MeteorStream>()
            .ActivateOnEnter<Landing>()
            .ActivateOnEnter<Burst>()
            .ActivateOnEnter<Personae>()
            .ActivateOnEnter<MagitekMeteor>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>()
            .Raw.Update = () =>
            {
                var nael = module.Enemies((uint)OID.NaelForm);
                return nael.Count != 0 && nael[0].IsDead || module.PrimaryActor.IsDestroyed && nael.Count == 0;
            };
    }
}

// 兩階段的地板（y=0 與 y=-100）都是中心 (100,100) 的圓；半徑 20 邊緣有格子沒有碰撞地板，取 19.5。
public abstract class T05RubyWeapon(WorldState ws, Actor primary) : UnverifiedOidTrialModule(ws, primary, new(100f, 100f), new ArenaBoundsCircle(19.5f))
{
    private static readonly uint[] _enemies = [(uint)OID.NaelForm, (uint)OID.RavensImageRage, (uint)OID.RavensImageGrief, (uint)OID.MarkIIComet];

    protected override void CalculateModuleAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        var count = hints.PotentialTargets.Count;
        for (var i = 0; i < count; ++i)
        {
            var e = hints.PotentialTargets[i];
            if (e.Actor.OID is (uint)OID.MarkIIComet or (uint)OID.RavensImageRage or (uint)OID.RavensImageGrief)
            {
                e.Priority = 1;
            }
        }
    }

    protected override void DrawEnemies(int pcSlot, Actor pc)
    {
        Arena.Actor(PrimaryActor);
        Arena.Actors(Enemies(_enemies));
    }
}

[ModuleInfo(BossModuleInfo.Maturity.Contributed, StatesType = typeof(T05RubyWeaponStates), PrimaryActorOID = (uint)OID.Boss, Contributors = "LTS, ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 717, NameID = 9250)]
public sealed class T05RubyWeaponA(WorldState ws, Actor primary) : T05RubyWeapon(ws, primary);

[ModuleInfo(BossModuleInfo.Maturity.Contributed, StatesType = typeof(T05RubyWeaponStates), PrimaryActorOID = (uint)OID.BossCandidateB, Contributors = "LTS, ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 717, NameID = 9250)]
public sealed class T05RubyWeaponB(WorldState ws, Actor primary) : T05RubyWeapon(ws, primary);
