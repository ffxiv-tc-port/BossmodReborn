namespace BossMod.Endwalker.Alliance.A32Llymlaen;

class DireStraits(BossModule module) : Components.GenericAOEs(module)
{
    private readonly List<AOEInstance> _aoes = new(2);
    private static readonly AOEShapeRect _shape = new(40f, 40f);

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor)
    {
        var count = _aoes.Count;
        if (count == 0)
            return [];
        var aoes = CollectionsMarshal.AsSpan(_aoes);
        aoes[0].Risky = true;
        return aoes;
    }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID is (uint)AID.DireStraitsVisualFirst or (uint)AID.DireStraitsVisualSecond)
        {
            // Both visuals start in the frame that activates this component, so arrival order is actor-table order; sort by hit time instead.
            _aoes.Add(new(_shape, spell.LocXZ, spell.Rotation, Module.CastFinishAt(spell, 4.8f), default, false));
            _aoes.Sort(static (a, b) => a.Activation.CompareTo(b.Activation));
            var aoes = CollectionsMarshal.AsSpan(_aoes);
            for (var i = 0; i < aoes.Length; ++i)
                aoes[i].Color = i == 0 ? Colors.Danger : default;
        }
    }

    public override void OnCastFinished(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID is (uint)AID.DireStraitsAOEFirst or (uint)AID.DireStraitsAOESecond)
        {
            ++NumCasts;
            if (_aoes.Count != 0)
                _aoes.RemoveAt(0);
        }
    }
}

class NavigatorsTridentAOE(BossModule module) : Components.SimpleAOEs(module, (uint)AID.NavigatorsTridentAOE, new AOEShapeRect(40f, 5f));

class NavigatorsTridentKnockback(BossModule module) : Components.GenericKnockback(module)
{
    private SerpentsTide? _serpentsTide = module.FindComponent<SerpentsTide>();
    private readonly List<Knockback> _sources = new(2);

    // The AOE is a 60x60 rect covering the whole arena; each side of the trident line is pushed outwards.
    private static readonly AOEShapeRect _shape = new(30f, 60f);

    public override ReadOnlySpan<Knockback> ActiveKnockbacks(int slot, Actor actor) => CollectionsMarshal.AsSpan(_sources);

    public override bool DestinationUnsafe(int slot, Actor actor, WPos pos)
    {
        _serpentsTide ??= Module.FindComponent<SerpentsTide>();
        if (_serpentsTide != null)
        {
            var aoes = _serpentsTide.ActiveAOEs(slot, actor);
            var len = aoes.Length;
            for (var i = 0; i < len; ++i)
            {
                ref readonly var aoe = ref aoes[i];
                if (aoe.Check(pos))
                {
                    return true;
                }
            }
        }
        return !Module.InBounds(pos);
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (_sources.Count < 2)
            return;
        var s = _sources[0];
        if (IsImmune(slot, s.Activation))
            return;
        _serpentsTide ??= Module.FindComponent<SerpentsTide>();
        var serpents = _serpentsTide != null ? _serpentsTide.AOEs.ToArray() : [];
        var origin = s.Origin;
        var dir = s.Direction.ToDirection();
        var dist = s.Distance;
        var center = Arena.Center;
        var bounds = Arena.Bounds;
        hints.AddForbiddenZone(p =>
        {
            var dest = p + dist * (dir.Dot(p - origin) >= 0f ? dir : -dir);
            if (!bounds.Contains(dest - center))
                return default;
            for (var i = 0; i < serpents.Length; ++i)
            {
                if (serpents[i].Check(dest))
                    return default;
            }
            return 1f;
        }, s.Activation);
    }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.NavigatorsTridentAOE)
        {
            _sources.Add(new(spell.LocXZ, 20f, Module.CastFinishAt(spell), _shape, spell.Rotation + 90f.Degrees(), Kind.DirForward));
            _sources.Add(new(spell.LocXZ, 20f, Module.CastFinishAt(spell), _shape, spell.Rotation - 90f.Degrees(), Kind.DirForward));
        }
    }

    public override void OnCastFinished(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.NavigatorsTridentAOE)
        {
            _sources.Clear();
            ++NumCasts;
        }
    }
}
