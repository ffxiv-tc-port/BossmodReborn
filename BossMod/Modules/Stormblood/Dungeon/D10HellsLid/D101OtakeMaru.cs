namespace BossMod.Stormblood.Dungeon.D10HellsLid.D101OtakeMaru;

public enum OID : uint
{
    Boss = 0x20BC, // R=5.600
    Helper = 0x18D6 // R=0.500
}

public enum AID : uint
{
    AutoAttack = 870, // attack, single-target
    HundredTonzeSwing = 10174, // Boss->self, 4.0s cast, range 8+R circle
    TenTonzeSlash = 10175, // Boss->self, 3.0s cast, range 40+R 60.000-degree cone
    LiquidCarapace = 10176, // Helper->player, no cast, single-target
    DisrobeVisual = 10177, // Boss->self, no cast, single-target
    Disrobe = 10178, // Helper->location, 3.0s cast, range 4 circle
    StoneCudgel = 10179, // Boss->self, no cast, range 6+R circle
    EruptiveLeap = 10180, // Eruptive Leap, 1y ground-targeted circle
    VolcanicDebris = 10181 // Helper->location, 3.0s cast, range 6 circle
}

public enum IconID : uint
{
    Prey = 1 // player->self
}

sealed class HundredTonzeSwing(BossModule module) : Components.SimpleAOEs(module, (uint)AID.HundredTonzeSwing, 13.6f);
sealed class TenTonzeSlash(BossModule module) : Components.SimpleAOEs(module, (uint)AID.TenTonzeSlash, new AOEShapeCone(45.6f, 30f.Degrees()));
sealed class Disrobe(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Disrobe, 4f);
sealed class VolcanicDebris(BossModule module) : Components.SimpleAOEs(module, (uint)AID.VolcanicDebris, 6f);

// 徒手之後到下一次跳躍，王身邊每秒一跳：離王中心 4.9 被打、5.6 沒被打。
sealed class DisrobeBurn(BossModule module) : Components.GenericAOEs(module)
{
    private static readonly AOEShapeCircle circle = new(6f);
    private readonly AOEInstance[] _aoe = new AOEInstance[1];
    private DateTime _start;
    private DateTime _end;

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor)
    {
        if (_end == default)
            return [];
        _aoe[0] = new(circle, Module.PrimaryActor.Position, default, _start);
        return _aoe;
    }

    public override void Update()
    {
        if (_end != default && WorldState.CurrentTime > _end)
            _end = default;
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        switch (spell.Action.ID)
        {
            case (uint)AID.DisrobeVisual:
                _start = WorldState.FutureTime(1.9d);
                _end = WorldState.FutureTime(14d); // 保險上限；正常由下一次跳躍結束
                break;
            case (uint)AID.EruptiveLeap:
                _end = default;
                break;
        }
    }
}

// 兩個圓標出王接下來依序跳過去的落點，落地後打身邊一圈。
sealed class StoneCudgel(BossModule module) : Components.GenericAOEs(module, (uint)AID.StoneCudgel)
{
    private static readonly AOEShapeCircle _shape = new(11.6f);
    private readonly List<(WPos Origin, DateTime Activation, bool Imminent)> _aoes = [];

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor)
    {
        var count = _aoes.Count;
        if (count == 0)
        {
            return [];
        }

        var now = WorldState.CurrentTime;
        var aoes = new AOEInstance[count];
        for (var i = 0; i < count; ++i)
        {
            var e = _aoes[i];
            aoes[i] = new(_shape, e.Origin, default, e.Activation, e.Imminent ? Colors.Danger : default, e.Imminent || e.Activation.AddSeconds(-3d) <= now);
        }
        return aoes;
    }

    public override void OnCastFinished(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.Disrobe)
        {
            _aoes.Add((spell.LocXZ, WorldState.FutureTime(8.3d), false));
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.EruptiveLeap)
        {
            var idx = -1;
            var bestDistSq = 4f;
            for (var i = 0; i < _aoes.Count; ++i)
            {
                var dSq = (spell.TargetXZ - _aoes[i].Origin).LengthSq();
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    idx = i;
                }
            }
            if (idx >= 0)
            {
                _aoes[idx] = (_aoes[idx].Origin, WorldState.FutureTime(1.1d), true);
                for (var i = 0; i < _aoes.Count; ++i)
                {
                    if (i != idx && !_aoes[i].Imminent)
                    {
                        _aoes[i] = (_aoes[i].Origin, WorldState.FutureTime(4.9d), false);
                    }
                }
            }
        }
        else if (spell.Action.ID == (uint)AID.StoneCudgel && _aoes.Count > 0)
        {
            var idx = 0;
            var bestDistSq = 4f;
            for (var i = 0; i < _aoes.Count; ++i)
            {
                var dSq = (caster.Position - _aoes[i].Origin).LengthSq();
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    idx = i;
                }
            }
            _aoes.RemoveAt(idx);
        }
    }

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
}

// 頭上有標記的人會被王跳過去再追著跑。
sealed class LiquidCarapace(BossModule module) : BossComponent(module)
{
    private Actor? _target;
    private bool _chasing;
    private DateTime _expire;

    public override void OnEventIcon(Actor actor, uint iconID, ulong targetID)
    {
        if (iconID == (uint)IconID.Prey)
        {
            _target = actor;
            _chasing = false;
            _expire = WorldState.FutureTime(15d);
        }
    }

    public override void OnActorModelStateChange(Actor actor, byte modelState, byte animState1, byte animState2)
    {
        if (actor != Module.PrimaryActor)
        {
            return;
        }

        if (modelState == 19)
        {
            _chasing = true;
        }
        else if (modelState == 0)
        {
            _target = null;
            _chasing = false;
        }
    }

    public override void Update()
    {
        if (_target != null && (WorldState.CurrentTime > _expire || Module.PrimaryActor.IsDeadOrDestroyed))
        {
            _target = null;
            _chasing = false;
        }
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (actor == _target)
        {
            hints.Add(Loc.T("Kite boss away!"));
        }
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (_chasing && actor == _target)
        {
            hints.AddForbiddenZone(ShapeDistance.Circle(Module.PrimaryActor.Position, 8f), WorldState.FutureTime(1d));
        }
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        if (_target != null && !_chasing)
        {
            Arena.AddCircle(_target.Position, 6f, Colors.Danger);
        }
    }
}

sealed class D101OtakeMaruStates : StateMachineBuilder
{
    public D101OtakeMaruStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<HundredTonzeSwing>()
            .ActivateOnEnter<TenTonzeSlash>()
            .ActivateOnEnter<Disrobe>()
            .ActivateOnEnter<DisrobeBurn>()
            .ActivateOnEnter<StoneCudgel>()
            .ActivateOnEnter<VolcanicDebris>()
            .ActivateOnEnter<LiquidCarapace>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}

[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "The Combat Reborn Team (LTS), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 284, NameID = 6994)]
public sealed class D101OtakeMaru(WorldState ws, Actor primary) : BossModule(ws, primary, ArenaBounds.Center, ArenaBounds)
{
    public static readonly ArenaBoundsComplex ArenaBounds = new([new PolygonCustom([
        new(-70.35f, 109.84f), new(-76.61f, 109.84f), new(-78.74f, 110.41f), new(-83.23f, 112.32f),
        new(-84.54f, 113.50f), new(-85.57f, 115.58f), new(-87.99f, 118.93f), new(-89.03f, 119.86f),
        new(-90.30f, 124.61f), new(-91.44f, 126.47f), new(-91.88f, 127.89f), new(-92.15f, 131.13f),
        new(-91.86f, 133.32f), new(-90.68f, 134.95f), new(-87.71f, 140.88f), new(-85.01f, 143.33f),
        new(-84.64f, 144.00f), new(-79.38f, 148.34f), new(-74.36f, 149.41f), new(-66.12f, 149.41f),
        new(-60.49f, 146.79f), new(-57.53f, 144.30f), new(-54.80f, 141.11f), new(-51.35f, 135.68f),
        new(-50.81f, 133.44f), new(-50.98f, 128.55f), new(-51.80f, 124.49f), new(-54.91f, 119.09f),
        new(-55.54f, 117.02f), new(-57.40f, 114.87f), new(-58.97f, 114.28f), new(-64.10f, 110.79f),
        new(-65.87f, 109.83f), new(-68.25f, 109.84f)
    ])]);

    // 滅團後首領留在原地脫離戰鬥：重建模組，不帶著上一輪的標記。
    public override bool CheckReset() => !PrimaryActor.InCombat;
}
