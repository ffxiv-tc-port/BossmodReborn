namespace BossMod.RealmReborn.Alliance.A22Glasya;

class Aura(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Aura, 8);
class VileUtterance(BossModule module) : Components.SimpleAOEs(module, (uint)AID.VileUtterance, new AOEShapeCone(64f, 22.5f.Degrees()));
// 無讀條、朝主目標的 90 度順劈（8+R）。
class AstralPunch(BossModule module) : Components.Cleave(module, (uint)AID.AstralPunch, new AOEShapeCone(12f, 45f.Degrees()));

// 第一次惡言惡語後隔較久才放（中間先召喚發條工匠），第二次後很快就放
sealed class BloodMoon(BossModule module) : Components.RaidwideInstant(module, (uint)AID.BloodMoon)
{
    private int _numUtterances;

    public override void Update()
    {
        if (Activation != default && WorldState.CurrentTime > Activation.AddSeconds(5d))
            Activation = default;
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        base.OnEventCast(caster, spell);
        if (spell.Action.ID == (uint)AID.VileUtterance)
            Activation = WorldState.FutureTime((++_numUtterances & 1) != 0 ? 16.5d : 5.1d);
    }
}

// 發條工匠平時只連著首領，不用理會；抓住玩家時才要先打掉
sealed class ClockworkWrights(BossModule module) : BossComponent(module)
{
    private readonly List<Actor> _wrights = module.Enemies((uint)OID.ClockworkWright);

    private Actor? Held(Actor wright)
        => !wright.IsDead && wright.Tether.ID == (uint)TetherID.Tether22 && WorldState.Actors.Find(wright.Tether.Target) is { } target && Raid.FindSlot(target.InstanceID) >= 0 ? target : null;

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        var count = _wrights.Count;
        for (var i = 0; i < count; ++i)
        {
            if (Held(_wrights[i]) == actor)
            {
                hints.Add(Loc.T("Bound by a wright until it dies!"), false);
                return;
            }
        }
    }

    public override void AddGlobalHints(GlobalHints hints)
    {
        var count = _wrights.Count;
        for (var i = 0; i < count; ++i)
        {
            if (Held(_wrights[i]) != null)
            {
                hints.Add(Loc.T("Kill the wright holding a player"));
                return;
            }
        }
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        var count = _wrights.Count;
        for (var i = 0; i < count; ++i)
            hints.SetPriority(_wrights[i], Held(_wrights[i]) != null ? 1 : AIHints.Enemy.PriorityPointless);
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        var count = _wrights.Count;
        for (var i = 0; i < count; ++i)
        {
            var w = _wrights[i];
            Arena.Actor(w);
            if (Held(w) is { } target)
                Arena.AddLine(w.Position, target.Position, target == pc ? Colors.Danger : Colors.Object);
        }
    }
}

[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "The Combat Reborn Team, Nonu (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 102, NameID = 2815)]
public class A22Glasya(WorldState ws, Actor primary) : BossModule(ws, primary, new(0, -200), new ArenaBoundsCircle(30f));
