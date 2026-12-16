namespace BossMod.Endwalker.Alliance.A32Llymlaen;

class ToTheLast(BossModule module) : Components.GenericAOEs(module)
{
    private static readonly AOEShapeRect rect = new(80f, 5f);
    private readonly List<AOEInstance> _aoes = new(3);
    // Real AOE finish times in cast order; the visual-based estimate drifts later with each line (visuals ~1 s apart, hits 2 s apart).
    private readonly List<DateTime> _realActivations = new(3);

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor)
    {
        var count = _aoes.Count;
        if (count == 0)
            return [];
        var max = count > 2 ? 2 : count;
        var aoes = CollectionsMarshal.AsSpan(_aoes);
        ref var aoe = ref aoes[0];
        aoe.Risky = true;
        if (count > 1)
        {
            aoe.Color = Colors.Danger;
        }
        return aoes[..max];
    }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.ToTheLastVisual)
        {
            var seq = NumCasts + _aoes.Count;
            var activation = seq < _realActivations.Count ? _realActivations[seq] : Module.CastFinishAt(spell, 5d + 1.9d * _aoes.Count);
            _aoes.Add(new(rect, spell.LocXZ, spell.Rotation, activation, risky: false));
        }
        else if (spell.Action.ID == (uint)AID.ToTheLastAOE)
        {
            var finish = Module.CastFinishAt(spell);
            var index = _realActivations.Count - NumCasts;
            _realActivations.Add(finish);
            if (index >= 0 && index < _aoes.Count)
                CollectionsMarshal.AsSpan(_aoes)[index].Activation = finish;
        }
    }

    public override void OnCastFinished(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.ToTheLastAOE)
        {
            ++NumCasts;
            if (_aoes.Count != 0)
                _aoes.RemoveAt(0);
        }
    }
}
