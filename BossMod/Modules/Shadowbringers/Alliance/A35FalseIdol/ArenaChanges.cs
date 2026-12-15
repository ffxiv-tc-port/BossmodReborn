namespace BossMod.Shadowbringers.Alliance.A35FalseIdol;

sealed class ArenaChanges(BossModule module) : Components.GenericAOEs(module)
{
    public readonly List<AOEInstance> AOEs = new(2);
    private static readonly AOEShapeCircle circleDistortion = new(6f), circleShockWave = new(7f);
    private static readonly AOEShapeRect rect = new(3f, 25f);
    public readonly Polygon[] Towers = new Polygon[2];
    // Red-girl strip state comes from EnvControl 0x01 (on 0x20001000, off 0x08000001), not from the current bounds:
    // inferring it from bounds picks the strip variant whenever bounds is towers/plain square.
    private bool redGirls;

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(AOEs);

    // Strip-cut bounds are centred at z -698.5; the plain square and its holes at the arena centre.
    private void SetArena(ArenaBounds bounds)
    {
        Arena.Bounds = bounds;
        Arena.Center = bounds is ArenaBoundsComplex complex ? complex.Center : A35FalseIdol.ArenaCenter;
    }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        AOEShape? shape = spell.Action.ID switch
        {
            (uint)AID.PlaceOfPower => circleDistortion,
            (uint)AID.ShockwaveAOE => circleShockWave,
            _ => null
        };
        if (shape != null)
        {
            AOEs.Add(new(shape, spell.LocXZ, default, Module.CastFinishAt(spell)));
        }
    }

    public override void OnCastFinished(Actor caster, ActorCastInfo spell)
    {
        var id = spell.Action.ID;
        if (spell.Action.ID == (uint)AID.ShockwaveAOE)
        {
            if (Towers[0] == default)
            {
                Towers[0] = new Polygon(caster.Position, 7.5f, 20);
                SetArena(new ArenaBoundsComplex(A35FalseIdol.BaseSquare, [Towers[0]]));
            }
            else
            {
                Towers[1] = Towers[0] with { Center = caster.Position };
                SetArena(new ArenaBoundsComplex(A35FalseIdol.BaseSquare, Towers));
                Array.Clear(Towers);
            }
            if (AOEs.Count != 0)
            {
                AOEs.RemoveAt(0);
            }
        }
        else if (id == (uint)AID.Towerfall)
        {
            SetArena(A35FalseIdol.ArenaP2);
        }
    }

    public override void OnEventEnvControl(byte index, uint state)
    {
        if (index == 0x01)
        {
            switch (state)
            {
                case 0x02000100u:
                    AOEs.Clear();
                    SetArena(redGirls ? A35FalseIdol.RedGirlsDistortionArena : A35FalseIdol.DistortionArena);
                    break;
                case 0x00800001u:
                    SetArena(redGirls ? A35FalseIdol.RedGirlsArena : A35FalseIdol.ArenaP2);
                    break;
                case 0x08000001u:
                    redGirls = false;
                    SetArena(A35FalseIdol.ArenaP2);
                    break;
                case 0x80004000u:
                    AOEs.Add(new(rect, new(-700f, -725f), default, WorldState.FutureTime(10d)));
                    break;
                case 0x20001000u:
                    AOEs.Clear();
                    redGirls = true;
                    SetArena(A35FalseIdol.RedGirlsArena);
                    break;
            }
        }
    }
}
