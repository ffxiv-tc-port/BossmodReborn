namespace BossMod.Stormblood.Dungeon.D07KuganeCastle.D073Yojimbo;

public enum OID : uint
{
    Boss = 0x1A78, // R=1.800
    Daigoro = 0x1A79, // R=2.500
    Kageyama = 0x1A8F, // R=0.600
    DragonsHead = 0x1A90, // R=1.500
    Inoshikacho = 0x1A91, // R=0.600
    Helper = 0x18D6, // R=0.500
    GoldPile = 0x1EA306, // R=0.500
    Payday = 0x1EA307 // R=0.500
}

public enum AID : uint
{
    AutoAttack = 870, // Boss->player, no cast, single-target

    Wakizashi = 7841, // Boss->player, no cast, single-target
    IaiGiri = 7842, // Boss->self, 3.0s cast, range 6+R circle
    MettaGiri = 7843, // Boss->self, 3.0s cast, range 80 circle
    Zanmato = 7844, // Helper->self, no cast, range 80 circle
    ZanmatoVisual = 8306, // Boss->location, no cast, single-target
    InoshikachoVisual = 7845, // Boss->self, 3.0s cast, single-target
    DragonsLair = 7846, // Boss->self, 3.0s cast, single-target
    ZeniMasshigura1 = 7847, // Daigoro->location, 3.0s cast, width 4 rect charge
    ZeniMasshigura2 = 7848, // Daigoro->location, no cast, width 4 rect charge
    ZeniMasshiguraTelegraph = 7849, // Helper->location, 3.5s cast, width 4 rect charge
    Fragility = 7850, // Inoshikacho->self, 3.0s cast, range 8 circle
    Dragonfire = 7851, // DragonsHead->self, 3.0s cast, range 40+R width 4 rect
    Dragonstrike = 7853, // Helper->self, no cast, range 80+R circle
    Gratuity = 7854 // Kageyama->self, no cast, single-target
}

sealed class IaiGiri(BossModule module) : Components.SimpleAOEs(module, (uint)AID.IaiGiri, 7.8f);
sealed class MettaGiri(BossModule module) : Components.RaidwideCast(module, (uint)AID.MettaGiri);
sealed class ZeniMasshigura(BossModule module) : Components.ChargeAOEs(module, (uint)AID.ZeniMasshigura1, 2f, extraLengthFront: 2.5f);
sealed class ZeniMasshiguraTelegraph(BossModule module) : Components.ChargeAOEs(module, (uint)AID.ZeniMasshiguraTelegraph, 2f, extraLengthFront: 2.5f);
sealed class Dragonfire(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Dragonfire, new AOEShapeRect(41.5f, 2f));

sealed class Zanmato(BossModule module) : Components.RaidwideInstant(module, (uint)AID.Zanmato, 1.7d)
{
    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        base.OnEventCast(caster, spell);
        if (spell.Action.ID == (uint)AID.ZanmatoVisual)
        {
            Activation = WorldState.FutureTime(Delay);
        }
    }

    public override void Update()
    {
        if (Activation != default && WorldState.CurrentTime > Activation.AddSeconds(3d))
        {
            Activation = default;
        }
    }
}

// 豬鹿蝶出現到脆弱爆炸約 8.9 秒；先畫出全部、只把最早那批當成要躲的。
sealed class Fragility(BossModule module) : Components.GenericAOEs(module, (uint)AID.Fragility)
{
    private readonly List<AOEInstance> _aoes = [];
    private static readonly AOEShapeCircle circle = new(8f);

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor)
    {
        var count = _aoes.Count;
        if (count == 0)
        {
            return [];
        }
        var first = DateTime.MaxValue;
        for (var i = 0; i < count; ++i)
        {
            if (_aoes[i].Activation < first)
            {
                first = _aoes[i].Activation;
            }
        }
        var result = new AOEInstance[count];
        var cutoff = first.AddSeconds(1d);
        for (var i = 0; i < count; ++i)
        {
            var aoe = _aoes[i];
            var imminent = aoe.Activation <= cutoff;
            result[i] = new(circle, aoe.Origin, default, aoe.Activation, imminent ? default : Colors.FutureVulnerable, imminent, aoe.ActorID);
        }
        return result;
    }

    public override void OnActorCreated(Actor actor)
    {
        if (actor.OID == (uint)OID.Inoshikacho)
        {
            _aoes.Add(new(circle, actor.Position.Quantized(), default, WorldState.FutureTime(8.9d), actorID: actor.InstanceID));
        }
    }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == WatchedAction)
        {
            var count = _aoes.Count;
            var aoes = CollectionsMarshal.AsSpan(_aoes);
            for (var i = 0; i < count; ++i)
            {
                ref var aoe = ref aoes[i];
                if (aoe.ActorID == caster.InstanceID)
                {
                    aoe.Activation = Module.CastFinishAt(spell);
                }
            }
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == WatchedAction)
        {
            Remove(caster);
        }
    }

    public override void OnActorDestroyed(Actor actor) => Remove(actor);

    public override void Update()
    {
        for (var i = _aoes.Count - 1; i >= 0; --i)
        {
            if (WorldState.CurrentTime > _aoes[i].Activation.AddSeconds(4d))
            {
                _aoes.RemoveAt(i);
            }
        }
    }

    private void Remove(Actor actor)
    {
        for (var i = _aoes.Count - 1; i >= 0; --i)
        {
            if (_aoes[i].ActorID == actor.InstanceID)
            {
                _aoes.RemoveAt(i);
            }
        }
    }
}

sealed class GoldPiles(BossModule module) : BossComponent(module)
{
    private readonly List<Actor> _piles = module.Enemies((uint)OID.GoldPile);

    private Actor? Nearest(Actor actor)
    {
        Actor? best = null;
        var bestDist = float.MaxValue;
        var count = _piles.Count;
        for (var i = 0; i < count; ++i)
        {
            var p = _piles[i];
            if (!p.IsTargetable)
            {
                continue;
            }
            var d = (p.Position - actor.Position).LengthSq();
            if (d < bestDist)
            {
                bestDist = d;
                best = p;
            }
        }
        return best;
    }

    public override void AddGlobalHints(GlobalHints hints)
    {
        if (_piles.Any(p => p.IsTargetable))
        {
            hints.Add(Loc.T("Pick up gold, avoid Daigoro's charges!"));
        }
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (hints.InteractWithTarget == null && Nearest(actor) is Actor pile)
        {
            hints.InteractWithTarget = pile;
        }
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        var count = _piles.Count;
        for (var i = 0; i < count; ++i)
        {
            var p = _piles[i];
            if (p.IsTargetable)
            {
                Arena.Actor(p, Colors.Object, true);
            }
        }
    }
}

sealed class D073YojimboStates : StateMachineBuilder
{
    public D073YojimboStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<IaiGiri>()
            .ActivateOnEnter<MettaGiri>()
            .ActivateOnEnter<ZeniMasshigura>()
            .ActivateOnEnter<ZeniMasshiguraTelegraph>()
            .ActivateOnEnter<Dragonfire>()
            .ActivateOnEnter<Zanmato>()
            .ActivateOnEnter<Fragility>()
            .ActivateOnEnter<GoldPiles>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}

[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "The Combat Reborn Team (LTS), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 262, NameID = 6089)]
public sealed class D073Yojimbo(WorldState ws, Actor primary) : BossModule(ws, primary, arena.Center, arena)
{
    private static readonly ArenaBoundsComplex arena = new([
        new Polygon(new(280f, 359.3f), 19.5f, 64),
        new Rectangle(new(280f, 342.15f), 5.2f, 2f)
    ]);

    // 滅團後首領留在原地脫離戰鬥：重建模組，不帶著上一輪的標記。
    public override bool CheckReset() => !PrimaryActor.InCombat;

    // 雲蒸龍變叫出的龍頭會朝玩家放直線、血量少 ⇒ 龍頭優先。
    protected override void CalculateModuleAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        var count = hints.PotentialTargets.Count;
        for (var i = 0; i < count; ++i)
        {
            var e = hints.PotentialTargets[i];
            if (e.Actor.OID == (uint)OID.DragonsHead)
            {
                e.Priority = 1;
            }
        }
    }

    protected override void DrawEnemies(int pcSlot, Actor pc)
    {
        Arena.Actor(PrimaryActor);
        Arena.Actors(Enemies((uint)OID.DragonsHead));
        Arena.Actors(Enemies((uint)OID.Daigoro), Colors.Object, true);
        Arena.Actors(Enemies((uint)OID.Inoshikacho), Colors.Object);
    }
}
