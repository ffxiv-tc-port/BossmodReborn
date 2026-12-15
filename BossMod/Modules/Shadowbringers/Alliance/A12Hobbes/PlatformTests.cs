namespace BossMod.Shadowbringers.Alliance.A12Hobbes;

// 三個平台各自的機關，場地狀態（EnvControl）先預告、傷害沒有讀條。

// 西平台電磁脈衝：五道寬 5 的直帶，兩種排列互補。
sealed class ElectromagneticPulse(BossModule module) : Components.GenericAOEs(module, (uint)AID.ElectromagneticPulse)
{
    private static readonly WPos platform = new(-830.98f, -225f);
    private static readonly AOEShapeRect strip = new(5f, 20f);
    private readonly List<AOEInstance> _aoes = new(5);

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    public override void OnEventEnvControl(byte index, uint state)
    {
        if (index != 0x03)
            return;
        float start;
        switch (state)
        {
            case 0x00400020u:
                start = 15f;
                break;
            case 0x02000100u:
                start = 20f;
                break;
            default:
                return;
        }
        _aoes.Clear();
        var activation = WorldState.FutureTime(4.2d);
        var axis = 120f.Degrees();
        for (var i = 0; i < 5; ++i)
            _aoes.Add(new(strip, platform + (start - 10f * i) * axis.ToDirection(), axis + 180f.Degrees(), activation));
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == WatchedAction)
        {
            ++NumCasts;
            _aoes.Clear();
        }
    }

    public override void Update()
    {
        if (_aoes.Count != 0 && WorldState.CurrentTime > _aoes[0].Activation.AddSeconds(2d))
            _aoes.Clear();
    }
}

// 東平台噴油：四個圓台，不是圓台上危險就是圓台外危險。
sealed class OilWell(BossModule module) : Components.GenericAOEs(module, (uint)AID.OilWell)
{
    private const float PadRadius = 6f;
    private static readonly WPos platform = new(-779.02f, -225f);
    private static readonly AOEShapeCircle circle = new(PadRadius);
    private static readonly WPos[] pads = [.. new WDir[] { new(8f, 8f), new(-8f, 8f), new(-8f, -8f), new(8f, -8f) }.Select(d => platform + d.Rotate(-120f.Degrees()))];
    private static readonly Func<WPos, float> offPads = ShapeDistance.InvertedUnion(pads.Select(p => ShapeDistance.Circle(p, PadRadius)).ToArray());
    private readonly List<AOEInstance> _aoes = new(4);
    private bool _padsSafe;

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    private bool MustReachPad(Actor actor) => _padsSafe && _aoes.Count != 0 && actor.Position.InCircle(platform, 20f);

    public override void OnEventEnvControl(byte index, uint state)
    {
        if (index != 0x06 || state is not (0x01000080u or 0x00200010u))
            return;
        _padsSafe = state == 0x00200010u;
        _aoes.Clear();
        var activation = WorldState.FutureTime(4.2d);
        foreach (var p in pads)
            _aoes.Add(new(circle, p, default, activation, _padsSafe ? Colors.SafeFromAOE : default, !_padsSafe));
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        base.AddHints(slot, actor, hints);
        if (MustReachPad(actor) && !pads.Any(p => actor.Position.InCircle(p, PadRadius)))
            hints.Add(Loc.T("Go to platform!"));
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        base.AddAIHints(slot, actor, assignment, hints);
        if (MustReachPad(actor))
            hints.AddForbiddenZone(offPads, _aoes[0].Activation);
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == WatchedAction)
        {
            ++NumCasts;
            _aoes.Clear();
        }
    }

    public override void Update()
    {
        if (_aoes.Count != 0 && WorldState.CurrentTime > _aoes[0].Activation.AddSeconds(2d))
            _aoes.Clear();
    }
}

// 北平台強制移動：整面或七碼寬的交錯條帶往東西推 15 碼；平台外緣 17.5 碼起是電圈。
sealed class UnwillingCargo(BossModule module) : Components.GenericKnockback(module, (uint)AID.UnwillingCargo, stopAtWall: true)
{
    public static readonly WPos Platform = new(-805f, -270f);
    public const float SafeRadius = 17.5f;
    private const float Distance = 15f;
    private static readonly AOEShapeRect full = new(20f, 20f, 20f), strip = new(20f, 3.5f, 20f);
    private Knockback[] _knockbacks = [];
    private Func<WPos, float>? _forbidden;
    private DateTime _activation;

    public bool IsAffected(Actor actor) => _knockbacks.Length != 0 && actor.Position.InCircle(Platform, 20f);

    public override ReadOnlySpan<Knockback> ActiveKnockbacks(int slot, Actor actor) => IsAffected(actor) ? _knockbacks : [];

    public override bool DestinationUnsafe(int slot, Actor actor, WPos pos) => !pos.InCircle(Platform, SafeRadius);

    public override void OnEventEnvControl(byte index, uint state)
    {
        if (index != 0x05)
            return;
        switch (state)
        {
            case 0x00200020u:
                Start(-90f, false);
                break;
            case 0x01000100u:
                Start(90f, false);
                break;
            case 0x08000800u:
                Start(-90f, true);
                break;
            case 0x40004000u:
                Start(90f, true);
                break;
        }
    }

    private static Func<WPos, float> LeavesPlatform(Angle dir) => ShapeDistance.InvertedCircle(Platform - Distance * dir.ToDirection(), SafeRadius);

    private void Start(float degrees, bool strips)
    {
        _activation = WorldState.FutureTime(6.1d);
        var dir = degrees.Degrees();
        if (!strips)
        {
            _knockbacks = [new(Platform, Distance, _activation, full, dir, Kind.DirForward)];
            _forbidden = LeavesPlatform(dir);
            return;
        }
        _knockbacks = new Knockback[5];
        var zones = new Func<WPos, float>[5];
        for (var i = 0; i < 5; ++i)
        {
            var origin = Platform + new WDir(default, (i - 2) * 7f);
            var d = (i & 1) == 0 ? dir : -dir;
            _knockbacks[i] = new(origin, Distance, _activation, strip, d, Kind.DirForward);
            zones[i] = ShapeDistance.Intersection(new[] { ShapeDistance.Rect(origin, d, 20f, 20f, 3.5f), LeavesPlatform(d) });
        }
        _forbidden = ShapeDistance.Union(zones);
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (_forbidden != null && IsAffected(actor) && !IsImmune(slot, _activation))
            hints.AddForbiddenZone(_forbidden, _activation);
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == WatchedAction)
        {
            ++NumCasts;
            Clear();
        }
    }

    public override void Update()
    {
        if (_knockbacks.Length != 0 && WorldState.CurrentTime > _activation.AddSeconds(2d))
            Clear();
    }

    private void Clear()
    {
        _knockbacks = [];
        _forbidden = null;
    }
}

sealed class UnwillingCargoRing(BossModule module) : Components.GenericAOEs(module)
{
    private static readonly AOEShapeDonut ring = new(UnwillingCargo.SafeRadius, 20f);
    private AOEInstance? _aoe;

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => Utils.ZeroOrOne(ref _aoe);

    public override void OnEventEnvControl(byte index, uint state)
    {
        if (index != 0x04)
            return;
        if (state == 0x00020001u)
            _aoe = new(ring, UnwillingCargo.Platform);
        else if (state == 0x00080004u)
            _aoe = null;
    }
}

// 塌方後掉下來的小型自爆體：連線對象腳下半徑 5，同平台的坦克可以把線接走。
// 刻意不叫 AI 坦克去接線；AI 只在快爆炸時讓連線的人和其他人分開。
sealed class ConvenientSelfDestruction(BossModule module) : Components.BaitAwayTethers(module, 5f, (uint)TetherID.ConvenientSelfDestruction, (uint)AID.ConvenientSelfDestruction, (uint)OID.SmallExploder, 6.8d)
{
    private static readonly WPos[] platforms = [new(-805f, -270f), new(-779.02f, -225f), new(-830.98f, -225f)];
    private const double SeparateLead = 2.5d;

    private bool Imminent => activation != default && WorldState.FutureTime(SeparateLead) > activation;

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.Impact)
            activation = default;
        else
            base.OnEventCast(caster, spell);
    }

    private bool OthersHoldTethers(Actor tank)
    {
        var platform = Array.Find(platforms, p => tank.Position.InCircle(p, 20f));
        foreach (ref var b in CollectionsMarshal.AsSpan(CurrentBaits))
            if (IsActiveBait(ref b) && b.Target.Role != Role.Tank && b.Source.Position.InCircle(platform, 20f))
                return true;
        return false;
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (!Imminent)
        {
            if (actor.Role == Role.Tank)
            {
                if (OthersHoldTethers(actor))
                    hints.Add(Loc.T("Take tethers from party!"));
                return;
            }
            if (HasActiveBaitOn(actor))
            {
                hints.Add(Loc.T("Pass tether to tank!"));
                return;
            }
        }
        base.AddHints(slot, actor, hints);
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (Imminent)
            base.AddAIHints(slot, actor, assignment, hints);
    }
}
