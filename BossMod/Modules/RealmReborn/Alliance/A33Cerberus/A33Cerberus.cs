namespace BossMod.RealmReborn.Alliance.A33Cerberus;

// 胃袋和戰場的平面座標重疊（只差高度）：在胃袋裡的人不受外面的範圍影響，反之亦然。
static class Belly
{
    public static bool Inside(Actor actor) => actor.PosRot.Y < -100f;
    public static bool IsMini(Actor actor) => actor.FindStatus((uint)SID.Minimum) != null;
}

class PredatorClaws(BossModule module) : Components.Cleave(module, (uint)AID.PredatorClaws, new AOEShapeCone(19.8f, 45f.Degrees()))
{
    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (!Belly.Inside(actor))
            base.AddHints(slot, actor, hints);
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (!Belly.Inside(actor))
            base.AddAIHints(slot, actor, assignment, hints);
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        if (!Belly.Inside(pc))
            base.DrawArenaForeground(pcSlot, pc);
    }
}
class TailBlow(BossModule module) : Components.SimpleAOEs(module, (uint)AID.TailBlow, new AOEShapeCone(19.8f, 45f.Degrees()))
{
    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => Belly.Inside(actor) ? [] : base.ActiveAOEs(slot, actor);
}

// 唾液灘：縮小的人站進去會被吞進胃袋（從裡面打胃壁），沒縮小的人不要踩
class Slabber(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Slabber, 8f)
{
    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => Belly.Inside(actor) || Belly.IsMini(actor) ? [] : base.ActiveAOEs(slot, actor);
}

sealed class SlabberVoidzone(BossModule module) : Components.GenericAOEs(module, default, "GTFO from voidzone!")
{
    private static readonly AOEShapeCircle _shape = new(8f);
    private readonly List<Actor> _puddles = module.Enemies((uint)OID.SlabberVoidzone);
    private readonly List<AOEInstance> _aoes = [];

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => Belly.IsMini(actor) ? [] : Puddles(actor);

    private ReadOnlySpan<AOEInstance> Puddles(Actor actor)
    {
        _aoes.Clear();
        if (!Belly.Inside(actor))
        {
            var count = _puddles.Count;
            for (var i = 0; i < count; ++i)
            {
                var p = _puddles[i];
                if (!p.IsDestroyed && p.EventState != 7)
                    _aoes.Add(new(_shape, p.Position));
            }
        }
        return CollectionsMarshal.AsSpan(_aoes);
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (Belly.IsMini(actor) && Puddles(actor).Length != 0)
            hints.Add(Loc.T("Stand in the slabber to be swallowed!"), false);
        else
            base.AddHints(slot, actor, hints);
    }

    public override void DrawArenaBackground(int pcSlot, Actor pc)
    {
        if (!Belly.IsMini(pc))
        {
            base.DrawArenaBackground(pcSlot, pc);
            return;
        }
        foreach (ref readonly var p in Puddles(pc))
            Arena.ZoneCircle(p.Origin, _shape.Radius, Colors.SafeFromAOE);
    }
}

// 誰要縮小進胃袋由隊伍決定，所以只說明怎麼進去；AI 一律照危險範圍躲開。
class Mini(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Mini, 9f)
{
    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => Belly.Inside(actor) ? [] : base.ActiveAOEs(slot, actor);

    public override void AddGlobalHints(GlobalHints hints)
    {
        if (Casters.Count != 0)
            hints.Add(Loc.T("Belly team: get hit by Mini, then stand in the slabber"));
    }
}

class SulphurousBreath1(BossModule module) : Components.SimpleAOEs(module, (uint)AID.SulphurousBreath1, new AOEShapeRect(35.8f, 3f))
{
    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => Belly.Inside(actor) ? [] : base.ActiveAOEs(slot, actor);
}
class SulphurousBreath2(BossModule module) : Components.SimpleAOEs(module, (uint)AID.SulphurousBreath2, new AOEShapeRect(40.5f, 3f))
{
    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => Belly.Inside(actor) ? [] : base.ActiveAOEs(slot, actor);
}
class LightningBolt2(BossModule module) : Components.ChargeAOEs(module, (uint)AID.LightningBolt2, 2f)
{
    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => Belly.Inside(actor) ? [] : base.ActiveAOEs(slot, actor);
}
class HoundOutOfHell(BossModule module) : Components.ChargeAOEs(module, (uint)AID.HoundOutOfHell, 7f)
{
    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => Belly.Inside(actor) ? [] : base.ActiveAOEs(slot, actor);
}
class Ululation(BossModule module) : Components.RaidwideCast(module, (uint)AID.Ululation, "Raidwide, stay near allies!");
sealed class HexEye(BossModule module) : Components.SimpleAOEs(module, (uint)AID.HexEye, 4.8f)
{
    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => Belly.Inside(actor) ? base.ActiveAOEs(slot, actor) : [];
}

// 被吞進去的人把小地圖換成胃袋，目標也只剩胃袋裡的敵人
sealed class BellyArena(BossModule module) : BossComponent(module)
{
    private static readonly WPos _center = new(1f, -200f);
    private static readonly ArenaBoundsCircle _bounds = new(13f);

    public override void Update()
    {
        if (Raid.Player() is not Actor pc)
            return;
        var inside = Belly.Inside(pc);
        var center = inside ? _center : A33Cerberus.OutsideCenter;
        if (Arena.Center != center)
        {
            Arena.Center = center;
            Arena.Bounds = inside ? _bounds : A33Cerberus.OutsideBounds;
        }
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        var inside = Belly.Inside(actor);
        var count = hints.PotentialTargets.Count;
        for (var i = 0; i < count; ++i)
        {
            var e = hints.PotentialTargets[i];
            var inBelly = e.Actor.OID is (uint)OID.StomachWall or (uint)OID.Unknown;
            if (inside)
                e.Priority = inBelly ? 2 : AIHints.Enemy.PriorityInvincible;
            else if (inBelly || e.Actor.OID == (uint)OID.GastricJuice)
                e.Priority = AIHints.Enemy.PriorityPointless;
            else if (e.Actor.OID == (uint)OID.Wolfsbane)
                e.Priority = 1;
        }
    }
}

// 閃電沒有讀條也沒有標記，落在隨機一人腳下（半徑 8）；能預測的只有時間：復原讀條開始後，
// 兩條鎖鏈都重新連上王後約 13.2 秒、地獄衝讀條開始後約 22.0 秒各落一次。提前 3 秒標成全員散開。
class LightningBolt1(BossModule module) : Components.UniformStackSpread(module, default, 8f, alwaysShowSpreads: true)
{
    private bool _armed, _fetter32, _fetter33, _fetterUsed;
    private DateTime _predicted;

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.Reawakening)
        {
            _armed = true;
            _fetter32 = _fetter33 = _fetterUsed = false;
        }
        else if (_armed && spell.Action.ID == (uint)AID.HoundOutOfHell)
            Schedule(22d);
    }

    public override void OnTethered(Actor source, ActorTetherInfo tether)
    {
        if (!_armed || _fetterUsed || tether.Target != Module.PrimaryActor.InstanceID)
            return;
        if (tether.ID == (uint)TetherID.Tether32)
            _fetter32 = true;
        else if (tether.ID == (uint)TetherID.Tether33)
            _fetter33 = true;
        if (_fetter32 && _fetter33)
        {
            _fetterUsed = true;
            Schedule(13.2d);
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.LightningBolt1)
        {
            Spreads.Clear();
            _predicted = default;
        }
    }

    public override void Update()
    {
        if (_predicted == default)
            return;
        var now = WorldState.CurrentTime;
        if (now > _predicted.AddSeconds(2d))
        {
            Spreads.Clear();
            _predicted = default;
        }
        else if (Spreads.Count == 0 && now >= _predicted.AddSeconds(-3d))
            AddSpreads(Raid.WithoutSlot().Where(p => !Belly.Inside(p)), _predicted);
    }

    private void Schedule(double delay)
    {
        Spreads.Clear();
        _predicted = WorldState.FutureTime(delay);
    }
}

[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "The Combat Reborn Team, croizat (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 111, NameID = 3234)]
public class A33Cerberus(WorldState ws, Actor primary) : BossModule(ws, primary, OutsideCenter, OutsideBounds)
{
    public static readonly WPos OutsideCenter = new(0f, -198f);
    public static readonly ArenaBoundsRect OutsideBounds = new(20f, 40f);

    protected override void DrawEnemies(int pcSlot, Actor pc)
    {
        Arena.Actor(PrimaryActor);
        Arena.Actors(Enemies(OID.GastricJuice));
        Arena.Actors(Enemies(OID.StomachWall));
        Arena.Actors(Enemies(OID.Wolfsbane));
        Arena.Actors(Enemies(OID.Unknown));
        Arena.Actors(Enemies(OID.Electron));
    }
}
