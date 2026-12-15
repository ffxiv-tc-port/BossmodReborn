namespace BossMod.RealmReborn.Dungeon.D23HullbreakerIsle.D233Kraken;

public enum OID : uint
{
    Boss = 0xB9A, // R18.0
    Tentacle = 0xB9B, // R7.5
    KrakensArm = 0xB9C, // R7.2
    Waterspout = 0xB9D, // R1.0
    Helper = 0x1B2 // R0.5
}

public enum AID : uint
{
    WallopArm = 2209, // KrakensArm->self, no cast, range 26+R width 8 rect
    ClearoutArm = 2210, // KrakensArm->self, 4.0s cast, range 13+R cone
    InkBlot = 2212, // Boss->location, 3.0s cast, range 5 circle
    InkBlotHelper = 2213, // Helper->location, no cast, range 3 circle
    Seize = 2215, // Tentacle->player, no cast, single-target
    Hurl = 2216, // Tentacle->player, no cast, single-target
    WaterCannon = 2217, // Tentacle->player, no cast, single-target
    Clearout = 2218, // Tentacle->self, 4.0s cast, range 13+R cone
    Wallop = 2219, // Tentacle->player, no cast, single-target
    WorldsEnd = 2220, // Waterspout->self, no cast, range 23+R circle
    Ink = 2318 // Boss->player, no cast, single-target
}

public enum IconID : uint
{
    Waterspout = 7 // player->self
}

sealed class InkBlot(BossModule module) : Components.SimpleAOEs(module, (uint)AID.InkBlot, 5f);
sealed class Clearout(BossModule module) : Components.SimpleAOEGroups(module, [(uint)AID.Clearout, (uint)AID.ClearoutArm], new AOEShapeCone(20.5f, 60f.Degrees()));
sealed class WallopArm(BossModule module) : Components.Cleave(module, (uint)AID.WallopArm, new AOEShapeRect(33.2f, 4f), [(uint)OID.KrakensArm]);
sealed class KrakenAdds(BossModule module) : Components.AddsMulti(module, [(uint)OID.Tentacle, (uint)OID.KrakensArm], 1);

// 範圍比一座小島大，在島上走不出去 ⇒ 只畫出來，不叫 AI 走位。
sealed class WaterspoutBait(BossModule module) : Components.BaitAwayIcon(module, 24f, (uint)IconID.Waterspout, default, 10.5d)
{
    public override void OnActorCreated(Actor actor)
    {
        if (actor.OID == (uint)OID.Waterspout && CurrentBaits.Count != 0)
            CurrentBaits.RemoveAt(0);
    }

    public override void Update()
    {
        base.Update();
        if (CurrentBaits.Count != 0)
            CurrentBaits.RemoveAll(b => b.Activation.AddSeconds(2d) < WorldState.CurrentTime);
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints) { }
}

sealed class WorldsEnd(BossModule module) : Components.GenericAOEs(module, (uint)AID.WorldsEnd)
{
    private static readonly AOEShapeCircle _shape = new(24f);
    private readonly List<AOEInstance> _aoes = [];

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    public override void OnActorCreated(Actor actor)
    {
        if (actor.OID == (uint)OID.Waterspout)
            _aoes.Add(new(_shape, actor.Position, default, WorldState.FutureTime(10.4d), actorID: actor.InstanceID));
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.WorldsEnd)
        {
            ++NumCasts;
            Remove(caster);
        }
    }

    public override void OnActorDestroyed(Actor actor) => Remove(actor);

    public override void Update()
    {
        if (_aoes.Count != 0)
            _aoes.RemoveAll(a => a.Activation.AddSeconds(3d) < WorldState.CurrentTime);
    }

    private void Remove(Actor actor)
    {
        if (_aoes.Count != 0)
            _aoes.RemoveAll(a => a.ActorID == actor.InstanceID);
    }
}

sealed class D233KrakenStates : StateMachineBuilder
{
    public D233KrakenStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<InkBlot>()
            .ActivateOnEnter<Clearout>()
            .ActivateOnEnter<WallopArm>()
            .ActivateOnEnter<KrakenAdds>()
            .ActivateOnEnter<WaterspoutBait>()
            .ActivateOnEnter<WorldsEnd>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}

// 沒有錄影：場地＝湖中四座小島（碰撞地板裡放得下的最大圓）；湖面比島面低 2 碼、島緣太陡走不上來 ⇒ 不算場地。
[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "LTS (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 23, NameID = 2904)]
public sealed class D233Kraken(WorldState ws, Actor primary) : BossModule(ws, primary, arena.Center, arena)
{
    private static readonly ArenaBoundsComplex arena = new([new Circle(new(-345.6f, 7.4f), 11.5f), new Circle(new(-376.6f, 25.4f), 11.5f), new Circle(new(-327.4f, 38.9f), 11.5f), new Circle(new(-358.4f, 56.6f), 11.5f)]);
    private static readonly uint[] _arms = [(uint)OID.Tentacle, (uint)OID.KrakensArm];

    // 本體可能一直不進戰鬥 ⇒ 觸手或腕足開打就算開打。
    protected override bool CheckPull()
    {
        if (base.CheckPull())
            return true;
        var arms = Enemies(_arms);
        var count = arms.Count;
        for (var i = 0; i < count; ++i)
            if (arms[i].InCombat)
                return true;
        return false;
    }
}
