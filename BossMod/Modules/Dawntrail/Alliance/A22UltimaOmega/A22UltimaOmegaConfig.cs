namespace BossMod.Dawntrail.Alliance.A22UltimaOmega;

[ConfigDisplay(Order = 0x030, Parent = typeof(DawntrailConfig))]
public sealed class A22UltimaOmegaConfig() : ConfigNode()
{
    [PropertyDisplay("AI: after Tractor Field, keep advancing west towards the escape edge", tooltip: "After everyone is pulled to the stern, the AI prefers the westernmost spot it can safely reach instead of waiting until the strip next to the edge is reachable. Forbidden zones still take priority.\nTurn off to only aim for the strip next to the edge (previous behavior).")]
    public bool EscapeSlope = true;

    [PropertyDisplay("AI: plan dodges for Surface Missile impacts beyond the first four", tooltip: "Only the first four impacts are marked dangerous; the later ones are passed to dodge planning so the AI avoids spots that the next impacts will cover. Requires 'Plan dodges for the next AOEs of a chain' in the AI settings.\nTurn off to only consider the first four (previous behavior).")]
    public bool SurfaceMissileLookahead = true;
}
