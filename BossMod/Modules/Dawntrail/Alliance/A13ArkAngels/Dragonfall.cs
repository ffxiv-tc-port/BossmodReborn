namespace BossMod.Dawntrail.Alliance.A13ArkAngels;

sealed class Dragonfall(BossModule module) : Components.UniformStackSpread(module, 6f, default, 8, 8)
{
    public int NumCasts;

    public override void OnTethered(Actor source, ActorTetherInfo tether)
    {
        if (tether.ID == (uint)TetherID.Dragonfall)
        {
            AddStack(source, WorldState.FutureTime(9.3d + 2.35d * Stacks.Count));
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.DragonfallAOE)
        {
            ++NumCasts;
            var removed = Stacks.RemoveAll(s => s.Target.InstanceID == spell.MainTargetID);
            var forbidden = Raid.WithSlot(false, false, true).WhereActor(a => spell.Targets.Any(t => t.ID == a.InstanceID)).Mask();
            foreach (ref var s in Stacks.AsSpan())
                s.ForbiddenPlayers |= forbidden;
            // hits resolve in tether order, ~2.35s apart
            var i = 0;
            if (removed > 0)
                foreach (ref var s in Stacks.AsSpan())
                    s.Activation = WorldState.FutureTime(2.35d * ++i);
        }
    }
}
