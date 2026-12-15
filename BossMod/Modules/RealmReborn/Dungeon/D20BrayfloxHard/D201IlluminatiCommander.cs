namespace BossMod.RealmReborn.Dungeon.D20BrayfloxHard.D201IlluminatiCommander;

public enum OID : uint
{
    Boss = 0xAE7, // R1.4
    IlluminatiSniper = 0xAE8, // R0.7
    HotCrossBomb = 0xAF0, // R0.4
    Helper = 0x19A // R0.5
}

public enum AID : uint
{
    AutoAttack = 870, // Boss->player, no cast, single-target
    Burst = 1923, // Helper->self, 2.5s cast, range 50+R width 3 rect
    GoblinRush = 2181, // Boss->player, no cast, single-target
    BombToss = 2182, // Boss->location, 3.5s cast, range 6 circle
    SniperShot = 2190 // IlluminatiSniper->player, no cast, single-target
}

sealed class Burst(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Burst, new AOEShapeRect(50.5f, 1.5f));
sealed class BombToss(BossModule module) : Components.SimpleAOEs(module, (uint)AID.BombToss, 6f);
sealed class IlluminatiSniper(BossModule module) : Components.Adds(module, (uint)OID.IlluminatiSniper, 1);

// 十字炸彈一出現就先畫十字；直線爆炸開始讀條後由 Burst 接手，這顆炸彈的預告收掉。
sealed class HotCrossBombs(BossModule module) : Components.GenericAOEs(module)
{
    private static readonly AOEShapeCross _shape = new(50f, 1.5f);
    private static readonly AOEShapeRect _line = new(50.5f, 1.5f, 50.5f);
    private readonly List<AOEInstance> _aoes = [];

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    public override void OnActorCreated(Actor actor)
    {
        if (actor.OID == (uint)OID.HotCrossBomb)
            _aoes.Add(new(_shape, actor.Position, default, WorldState.FutureTime(4.8d), actorID: actor.InstanceID));
    }

    public override void OnActorDestroyed(Actor actor)
    {
        if (actor.OID == (uint)OID.HotCrossBomb)
            _aoes.RemoveAll(a => a.ActorID == actor.InstanceID);
    }

    // 同一條線上可能還有剛丟出來的別顆 ⇒ 只收快爆的（讀條長 2.5 秒）。
    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID != (uint)AID.Burst)
            return;
        var limit = WorldState.FutureTime(3.5d);
        _aoes.RemoveAll(a => a.Activation < limit && _line.Check(a.Origin, caster.Position, spell.Rotation));
    }

    public override void Update()
    {
        if (_aoes.Count != 0)
            _aoes.RemoveAll(a => a.Activation.AddSeconds(1d) < WorldState.CurrentTime);
    }
}

sealed class D201IlluminatiCommanderStates : StateMachineBuilder
{
    public D201IlluminatiCommanderStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<Burst>()
            .ActivateOnEnter<BombToss>()
            .ActivateOnEnter<HotCrossBombs>()
            .ActivateOnEnter<IlluminatiSniper>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}

// 沒有錄影：場地＝碰撞地板裡放得下的最大圓（比房間小，保守側）。
[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "LTS (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 20, NameID = 2548)]
public sealed class D201IlluminatiCommander(WorldState ws, Actor primary) : BossModule(ws, primary, new(114f, -26.5f), new ArenaBoundsCircle(15.5f));
