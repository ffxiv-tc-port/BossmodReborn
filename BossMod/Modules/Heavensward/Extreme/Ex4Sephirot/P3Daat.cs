namespace BossMod.Heavensward.Extreme.Ex4Sephirot;

sealed class P3Daat(BossModule module) : Components.CastCounter(module, (uint)AID.DaatRandom)
{
    private const float radius = 5f;

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        var party = Raid.WithoutSlot(false, true, true);
        for (var i = 0; i < party.Length; ++i)
        {
            var p = party[i];
            if (p != actor && p.Position.InCircle(actor.Position, radius))
            {
                hints.Add("Spread!");
                return;
            }
        }
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        Arena.AddCircle(pc.Position, radius, Colors.Danger);
    }
}
