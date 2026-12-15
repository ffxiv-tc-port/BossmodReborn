namespace BossMod.RealmReborn.Alliance.A34CloudofDarkness;

class ZeroFormParticleBeam(BossModule module) : Components.SimpleAOEs(module, (uint)AID.ZeroFormParticleBeam, new AOEShapeRect(74, 12));
class ParticleBeam2(BossModule module) : Components.RaidwideCast(module, (uint)AID.ParticleBeam2, "Kill the Hypercharged Clouds!");

// 波動爆炸是要有人踩的塔：沒人踩會變成打全體的 3300。落點的 EventObj 約在判定前 9.8 秒出現，判定後約 4 秒才消失。
sealed class ParticleBeamTowers(BossModule module) : AllianceTowers(module)
{
    public override void OnActorCreated(Actor actor)
    {
        if (actor.OID == (uint)OID.Actor1e974e)
            Towers.Add(new(actor.Position, 5f, 1, WorldState.FutureTime(9.8d)));
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID is not ((uint)AID.ParticleBeam1 or (uint)AID.ParticleBeam3))
            return;
        // 同一點可能已經出現下一波，只收最早的那座
        var best = -1;
        var count = Towers.Count;
        for (var i = 0; i < count; ++i)
        {
            if (Towers[i].Position.InCircle(spell.TargetXZ, 1f) && (best < 0 || Towers[i].Activation < Towers[best].Activation))
                best = i;
        }
        if (best >= 0)
            Towers.RemoveAt(best);
    }
}

sealed class Shadowlurkers(BossModule module) : Components.Adds(module, (uint)OID.Shadowlurker, 2);
sealed class Adds(BossModule module) : Components.AddsMulti(module, [(uint)OID.DarkCloud, (uint)OID.DarkStorm], 1);

// 三朵波動雲各由一隊打：只替最近的那朵加優先，並標出亮著的六角地板；不叫 AI 走去別隊那朵。
sealed class HyperchargedClouds(BossModule module) : Components.AddsMulti(module, [(uint)OID.HyperchargedCloud])
{
    private const float HexRadius = 8.5f;
    private readonly List<Actor> _clouds = module.Enemies((uint)OID.HyperchargedCloud);
    private readonly List<Actor> _hexes = [];

    public override void OnActorEAnim(Actor actor, uint state)
    {
        if (actor.OID is not ((uint)OID.Actor1e9750 or (uint)OID.Actor1e9751 or (uint)OID.Actor1e9752))
            return;
        if (state == 0x00040008u)
        {
            if (!_hexes.Contains(actor))
                _hexes.Add(actor);
        }
        else if (state == 0x00010040u)
            _hexes.Remove(actor);
    }

    public override void OnActorDestroyed(Actor actor) => _hexes.Remove(actor);

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        Actor? closest = null;
        var best = float.MaxValue;
        var count = _clouds.Count;
        for (var i = 0; i < count; ++i)
        {
            var c = _clouds[i];
            var dist = (c.Position - actor.Position).LengthSq();
            if (c.IsTargetable && !c.IsDeadOrDestroyed && dist < best)
            {
                best = dist;
                closest = c;
            }
        }
        if (closest != null)
            hints.SetPriority(closest, 3);
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        base.DrawArenaForeground(pcSlot, pc);
        Span<WPos> corners = stackalloc WPos[6];
        var count = _hexes.Count;
        for (var i = 0; i < count; ++i)
        {
            for (var j = 0; j < 6; ++j)
                corners[j] = _hexes[i].Position + HexRadius * (j * 60f).Degrees().ToDirection();
            Arena.AddPolygon(corners, Colors.Safe, 2f);
        }
    }
}

// 第一下讀條（半徑 8）後還會追 16 下（半徑 3）：每下約隔 0.55 秒、往目標移動約 3 碼；目標中途倒下會提早結束。
class FeintParticleBeam(BossModule module) : Components.StandardChasingAOEs(module, new AOEShapeCircle(3f), (uint)AID.FeintParticleBeam1, (uint)AID.FeintParticleBeam2, 3, 0.55f, 17, true)
{
    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        base.AddAIHints(slot, actor, assignment, hints);
        if (!Chasers.Any(c => c.Target == actor))
            return;
        // 被追的人別把範圍帶進人群
        var party = Raid.WithoutSlot();
        var len = party.Length;
        for (var i = 0; i < len; ++i)
        {
            if (party[i] != actor)
                hints.AddForbiddenZone(ShapeDistance.Circle(party[i].Position, 4f));
        }
    }
}
class FeintParticleBeamFirst(BossModule module) : Components.SimpleAOEs(module, (uint)AID.FeintParticleBeam1, 8f);

[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "The Combat Reborn Team, croizat (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 111, NameID = 3240)]
public class A34CloudofDarkness(WorldState ws, Actor primary) : BossModule(ws, primary, new(-300, -400), new ArenaBoundsCircle(30));
