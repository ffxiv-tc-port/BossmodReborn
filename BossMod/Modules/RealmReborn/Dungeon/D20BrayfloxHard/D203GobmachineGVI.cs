namespace BossMod.RealmReborn.Dungeon.D20BrayfloxHard.D203GobmachineGVI;

public enum OID : uint
{
    Boss = 0xAEC, // R4.0
    IlluminatiSoldier = 0xAB4, // R0.7
    IlluminatiSniper = 0xAED, // R0.7
    Bomb = 0xAEE, // R0.4
    Helper = 0x1B2 // R0.5
}

public enum AID : uint
{
    GoblinRush = 1920, // IlluminatiSoldier->player, no cast, single-target
    Scramble = 1928, // Boss->self, no cast, single-target
    AutoAttack = 1930, // Boss->self, no cast, range 6+R width 5 rect
    FlameThrower = 1931, // Boss->self, no cast, range 8+R 120-degree cone
    CarpetBomb = 1933, // Boss->self, no cast, single-target
    Burst = 1935, // Bomb->self, 1.0s cast, range 12 circle
    HitAndRun = 1942, // Helper->player, no cast, single-target
    SniperShot = 2190 // IlluminatiSniper->player, no cast, single-target
}

sealed class AutoAttack(BossModule module) : Components.Cleave(module, (uint)AID.AutoAttack, new AOEShapeRect(10f, 2.5f));
sealed class FlameThrower(BossModule module) : Components.Cleave(module, (uint)AID.FlameThrower, new AOEShapeCone(12f, 60f.Degrees()));
sealed class IlluminatiAdds(BossModule module) : Components.AddsMulti(module, [(uint)OID.IlluminatiSoldier, (uint)OID.IlluminatiSniper], 1);

// 炸彈會被打飛 ⇒ 範圍跟著炸彈當下的位置；爆炸前 5 秒內才叫 AI 離開。
sealed class CarpetBomb(BossModule module) : Components.GenericAOEs(module, (uint)AID.Burst)
{
    private static readonly AOEShapeCircle _shape = new(12f);
    private readonly List<(Actor Bomb, DateTime Activation)> _bombs = [];
    private readonly List<AOEInstance> _aoes = [];

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor)
    {
        _aoes.Clear();
        var count = _bombs.Count;
        if (count == 0)
            return [];
        var limit = WorldState.FutureTime(5d);
        for (var i = 0; i < count; ++i)
        {
            var b = _bombs[i];
            _aoes.Add(new(_shape, b.Bomb.Position, default, b.Activation, risky: b.Activation < limit));
        }
        return CollectionsMarshal.AsSpan(_aoes);
    }

    public override void OnActorCreated(Actor actor)
    {
        if (actor.OID == (uint)OID.Bomb)
            _bombs.Add((actor, WorldState.FutureTime(15.9d)));
    }

    public override void OnActorDestroyed(Actor actor) => _bombs.RemoveAll(b => b.Bomb == actor);

    public override void OnActorDeath(Actor actor)
    {
        if (actor.OID == (uint)OID.Bomb)
            _bombs.RemoveAll(b => b.Bomb == actor);
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.Burst)
        {
            ++NumCasts;
            _bombs.RemoveAll(b => b.Bomb == caster);
        }
    }

    public override void Update()
    {
        if (_bombs.Count != 0)
            _bombs.RemoveAll(b => b.Activation.AddSeconds(5d) < WorldState.CurrentTime);
    }

    public override void AddGlobalHints(GlobalHints hints)
    {
        if (_bombs.Count != 0)
            hints.Add(Loc.T("Hit the bombs to knock them away!"));
    }
}

sealed class D203GobmachineGVIStates : StateMachineBuilder
{
    public D203GobmachineGVIStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<AutoAttack>()
            .ActivateOnEnter<FlameThrower>()
            .ActivateOnEnter<IlluminatiAdds>()
            .ActivateOnEnter<CarpetBomb>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}

// 沒有錄影：場地＝碰撞地板裡放得下的最大圓（比房間小，保守側）。
[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "LTS (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 20, NameID = 2547)]
public sealed class D203GobmachineGVI(WorldState ws, Actor primary) : BossModule(ws, primary, new(-28.5f, -238.5f), new ArenaBoundsCircle(18f));
