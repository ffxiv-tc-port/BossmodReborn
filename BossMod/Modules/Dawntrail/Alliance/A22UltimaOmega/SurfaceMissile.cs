namespace BossMod.Dawntrail.Alliance.A22UltimaOmega;

sealed class SurfaceMissile(BossModule module) : Components.GenericAOEs(module)
{
    private readonly List<AOEInstance> _aoes = new(12);
    private static readonly AOEShapeRect rect = new(12f, 10f);
    private const int MaxShown = 4;
    private readonly A22UltimaOmegaConfig _config = Service.Config.Get<A22UltimaOmegaConfig>();

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor)
    {
        var count = _aoes.Count;
        if (count == 0)
        {
            return [];
        }
        var max = count > MaxShown ? MaxShown : count;
        return CollectionsMarshal.AsSpan(_aoes)[..max];
    }

    // 顯示範圍以外的落點只交給閃避預判，不當禁區（不改尋路可去的範圍）。
    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        base.AddAIHints(slot, actor, assignment, hints);
        var count = _aoes.Count;
        if (count <= MaxShown || !_config.SurfaceMissileLookahead || !AIHints.LookaheadEnabled)
        {
            return;
        }
        var aoes = CollectionsMarshal.AsSpan(_aoes);
        for (var i = MaxShown; i < count; ++i)
        {
            ref var aoe = ref aoes[i];
            hints.AddFutureForbiddenZone(aoe.Shape, aoe.Origin, aoe.Rotation, aoe.Activation);
        }
    }

    public override void OnEventIcon(Actor actor, uint iconID, ulong targetID)
    {
        if (iconID == (uint)IconID.SurfaceMissile)
        {
            var delay = _aoes.Count switch
            {
                < 4 => 10.1d,
                < 8 => 9.2d,
                _ => 8.2d
            };
            var rot = actor.Rotation;
            _aoes.Add(new(rect, (actor.Position - 6f * rot.Round(1f).ToDirection()).Quantized(), rot, WorldState.FutureTime(delay)));
        }
    }

    public override void OnCastFinished(Actor caster, ActorCastInfo spell)
    {
        if (_aoes.Count != 0 && spell.Action.ID == (uint)AID.SurfaceMissile)
        {
            _aoes.RemoveAt(0);
        }
    }
}
