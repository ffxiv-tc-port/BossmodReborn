namespace BossMod.RealmReborn.Alliance.A23Amon;

class BlizzagaForte(BossModule module) : Components.SimpleAOEs(module, (uint)AID.BlizzagaForte, 10f);
class Darkness(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Darkness, new AOEShapeCone(8f, 60f.Degrees()));
// 無讀條、朝主目標的正面順劈（8+R）；角度未知，實測打中最寬 23 度、48 度外沒中，取 45 度偏安全側。
class Coloratura(BossModule module) : Components.Cleave(module, (uint)AID.Coloratura, new AOEShapeCone(12f, 45f.Degrees()));

sealed class ByProducts(BossModule module) : Components.AddsMulti(module, [(uint)OID.ExperimentalByProduct33, (uint)OID.ExperimentalByProduct66], 2);
sealed class Adds(BossModule module) : Components.AddsMulti(module, [(uint)OID.Kichiknebik, (uint)OID.KumKum], 1);

// 凍結的悲劇與謝幕的瘋狂之後接全體傷害；中途改放別招時逾時收掉
sealed class FiragaForte(BossModule module) : Components.RaidwideInstant(module, (uint)AID.FiragaForte)
{
    public override void Update()
    {
        if (Activation != default && WorldState.CurrentTime > Activation.AddSeconds(3d))
            Activation = default;
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        base.OnEventCast(caster, spell);
        if (spell.Action.ID is (uint)AID.MidwinterTragedy or (uint)AID.CurtainCall)
            Activation = WorldState.FutureTime(6.3d);
    }
}

// 冰牢是謝幕的瘋狂的遮蔽物：被點名的人會變成冰牢，蛙嘴噴火會融掉冰牢
sealed class IceCages(BossModule module) : BossComponent(module)
{
    private BitMask _targets;
    private readonly List<Actor> _cages = module.Enemies((uint)OID.IceCage);

    public override void OnEventIcon(Actor actor, uint iconID, ulong targetID)
    {
        if (iconID == (uint)IconID.Icon3)
            _targets.Set(Raid.FindSlot(actor.InstanceID));
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.MidwinterTragedy)
            _targets.Reset();
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (_targets[slot])
            hints.Add(Loc.T("You will be frozen into an ice cage!"), false);
        if (_cages.Count != 0 && actor.FindStatus((uint)SID.FireToad) != null)
            hints.Add(Loc.T("Toad breath melts a cage, leave one for curtain call"), false);
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        var count = _cages.Count;
        for (var i = 0; i < count; ++i)
        {
            if (!_cages[i].IsDead)
                Arena.Actor(_cages[i], Colors.Object, true);
        }
    }
}

// 縮小球追著被連線的本人；把它帶進還沒縮小的小怪，縮小的就是小怪而不是自己
sealed class DimensionalCompression(BossModule module) : BossComponent(module)
{
    private readonly List<Actor> _orbs = [];
    private readonly List<Actor> _bigAdds = [];

    public override void Update()
    {
        _bigAdds.Clear();
        if (_orbs.Count == 0)
            return;
        Collect(Module.Enemies((uint)OID.Kichiknebik));
        Collect(Module.Enemies((uint)OID.KumKum));
    }

    private void Collect(List<Actor> adds)
    {
        var count = adds.Count;
        for (var i = 0; i < count; ++i)
        {
            if (!adds[i].IsDead && adds[i].FindStatus((uint)SID.Minimum) == null)
                _bigAdds.Add(adds[i]);
        }
    }

    private bool IsChased(Actor actor)
    {
        var count = _orbs.Count;
        for (var i = 0; i < count; ++i)
        {
            if (_orbs[i].Tether.Target == actor.InstanceID)
                return true;
        }
        return false;
    }

    public override void OnTethered(Actor source, ActorTetherInfo tether)
    {
        if (tether.ID == (uint)TetherID.Tether1 && !_orbs.Contains(source))
            _orbs.Add(source);
    }

    public override void OnUntethered(Actor source, ActorTetherInfo tether) => _orbs.Remove(source);

    public override void OnActorDestroyed(Actor actor) => _orbs.Remove(actor);

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (IsChased(actor))
            hints.Add(_bigAdds.Count != 0 ? Loc.T("Lead the orb into an add!") : Loc.T("Orb will shrink you!"));
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (_bigAdds.Count != 0 && IsChased(actor) && _bigAdds.MinBy(a => (a.Position - actor.Position).LengthSq()) is { } add)
            hints.GoalZones.Add(hints.GoalSingleTarget(add.Position, add.HitboxRadius + 1f, 5f));
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        var count = _orbs.Count;
        for (var i = 0; i < count; ++i)
        {
            var o = _orbs[i];
            Arena.Actor(o, Colors.Object, true);
            if (o.Tether.Target != pc.InstanceID)
                continue;
            Arena.AddLine(o.Position, pc.Position, Colors.Danger);
            for (var j = 0; j < _bigAdds.Count; ++j)
                Arena.AddCircle(_bigAdds[j].Position, _bigAdds[j].HitboxRadius + 1f, Colors.Safe);
        }
    }
}

class CurtainCall(BossModule module) : Components.CastLineOfSightAOE(module, (uint)AID.CurtainCall, 60f)
{
    public override ReadOnlySpan<Actor> BlockerActors()
    {
        var boulders = Module.Enemies((uint)OID.IceCage);
        var count = boulders.Count;
        if (count == 0)
            return [];
        var actors = new List<Actor>();
        for (var i = 0; i < count; ++i)
        {
            var b = boulders[i];
            if (!b.IsDead)
                actors.Add(b);
        }
        return CollectionsMarshal.AsSpan(actors);
    }
}

class ThundagaForte1(BossModule module) : Components.SimpleAOEs(module, (uint)AID.ThundagaForte1, 6f);
class ThundagaForte2(BossModule module) : Components.SimpleAOEs(module, (uint)AID.ThundagaForte2, 6f);

[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "The Combat Reborn Team, Nonu (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 102, NameID = 2821)]
public class A23Amon(WorldState ws, Actor primary) : BossModule(ws, primary, new(default, -200f), new ArenaBoundsCircle(30f));
