namespace BossMod.Stormblood.Alliance.A35UltimaP2;

class Redemption(BossModule module) : Components.SingleTargetCast(module, (uint)AID.Redemption);
class Auralight1(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Auralight1, new AOEShapeRect(50, 5));
class Auralight2(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Auralight2, new AOEShapeRect(25, 5));
class Bombardment(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Bombardment, 6);
class Embrace2(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Embrace2, 3);
class Holy(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Holy, 2);
class HolyIVBait(BossModule module) : Components.SimpleAOEs(module, (uint)AID.HolyIVBait, 6);
class HolyIVSpread(BossModule module) : Components.SpreadFromCastTargets(module, (uint)AID.HolyIVSpread, 6);
class Plummet(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Plummet, new AOEShapeRect(15, 7.5f));
sealed class FlareIV(BossModule module) : Components.SpreadFromCastTargets(module, (uint)AID.FlareIV, 15f);

// 碎片落地後留在原地，最後一起放十字；中途的向東／向西進軍會把「當時已落下」的碎片平移 15 碼，之後才落的不動。
sealed class GrandCross(BossModule module) : Components.GenericAOEs(module)
{
    private static readonly AOEShapeCross _shape = new(60f, 7.5f);
    private readonly List<AOEInstance> _aoes = new(3);

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        switch (spell.Action.ID)
        {
            case (uint)AID.Plummet:
                _aoes.Add(new(_shape, caster.Position.Quantized(), spell.Rotation, _aoes.Count != 0 ? _aoes.Ref(0).Activation : WorldState.FutureTime(17.3d), actorID: caster.InstanceID));
                break;
            case (uint)AID.EastwardMarchVisual1:
                Shift(15f);
                break;
            case (uint)AID.WestwardMarchVisual1:
                Shift(-15f);
                break;
            case (uint)AID.GrandCrossAOE:
                Remove(caster.InstanceID);
                _aoes.Add(new(_shape, caster.Position.Quantized(), spell.Rotation, Module.CastFinishAt(spell), actorID: caster.InstanceID));
                break;
        }
    }

    public override void OnCastFinished(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.GrandCrossAOE)
            Remove(caster.InstanceID);
    }

    public override void Update()
    {
        var limit = WorldState.FutureTime(-2d);
        _aoes.RemoveAll(a => a.Activation < limit);
    }

    private void Shift(float dx)
    {
        var count = _aoes.Count;
        for (var i = 0; i < count; ++i)
        {
            var a = _aoes[i];
            _aoes[i] = new(_shape, (a.Origin + new WDir(dx, 0f)).Quantized(), a.Rotation, a.Activation, actorID: a.ActorID);
        }
    }

    private void Remove(ulong id) => _aoes.RemoveAll(a => a.ActorID == id);
}

// 天崩地裂後約 2 秒，衝擊波把全員往南推 60 碼（場邊是實牆）。
sealed class Shockwave(BossModule module) : Components.GenericKnockback(module, (uint)AID.Shockwave, stopAtWall: true)
{
    private readonly Knockback[] _kb = new Knockback[1];
    private DateTime _activation;

    public override ReadOnlySpan<Knockback> ActiveKnockbacks(int slot, Actor actor) => _activation != default ? _kb : [];

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        base.OnEventCast(caster, spell);
        if (spell.Action.ID == (uint)AID.Cataclysm)
        {
            _activation = WorldState.FutureTime(2d);
            _kb[0] = new(A35UltimaP2.ArenaCenter, 60f, _activation, direction: default, kind: Kind.DirForward);
        }
        else if (spell.Action.ID == (uint)AID.Shockwave)
        {
            _activation = default;
        }
    }

    public override void Update()
    {
        if (_activation != default && _activation < WorldState.FutureTime(-2d))
            _activation = default;
    }
}

// 聖石光判定後沿線升起光牆，排成迷宮，到南邊的傷害地板收掉為止；從場地扣掉（含角色半徑 0.5）。
sealed class CataclysmMaze(BossModule module) : BossComponent(module)
{
    private static readonly Shape[] _base = [new Square(A35UltimaP2.ArenaCenter, 30f)];
    private readonly List<Shape> _walls = [];
    private DateTime _expire;
    private bool _dirty;

    public override void OnCastFinished(Actor caster, ActorCastInfo spell)
    {
        var length = spell.Action.ID switch
        {
            (uint)AID.Auralight1 => 50f,
            (uint)AID.Auralight2 => 25f,
            _ => default
        };
        if (length != default)
        {
            var pos = spell.LocXZ;
            _walls.Add(new RectangleSE(pos, pos + length * spell.Rotation.ToDirection(), 4.5f));
            _expire = WorldState.FutureTime(75d); // 沒收到收牆訊號時的上限
            _dirty = true;
        }
    }

    public override void OnActorEAnim(Actor actor, uint state)
    {
        if (actor.OID == (uint)OID.ArenaCollision && state >> 16 == 0x0004u && actor.Position.AlmostEqual(A35UltimaP2.ArenaCenter, 1f))
            Clear();
    }

    public override void OnActorDestroyed(Actor actor)
    {
        if (actor.OID == (uint)OID.DamageFloor)
            Clear();
    }

    public override void Update()
    {
        if (_walls.Count != 0 && _expire < WorldState.CurrentTime)
            Clear();
        if (!_dirty)
            return;
        _dirty = false;
        if (_walls.Count == 0)
        {
            Arena.Bounds = A35UltimaP2.DefaultBounds;
            Arena.Center = A35UltimaP2.ArenaCenter;
            return;
        }
        var bounds = new ArenaBoundsComplex(_base, [.. _walls]);
        Arena.Bounds = bounds;
        Arena.Center = bounds.Center;
    }

    private void Clear()
    {
        _dirty |= _walls.Count != 0;
        _walls.Clear();
    }
}

// 迷宮期間傷害地板從南緣往北分三段蓋過來，每段 15 碼；已蓋住的一直危險，下一段先預告。
sealed class DamageFloor(BossModule module) : Components.GenericAOEs(module, warningText: "GTFO from damage floor!")
{
    private static readonly AOEShapeRect[] _stages = [new(15f, 30f), new(30f, 30f), new(45f, 30f)];
    private static readonly WPos _origin = new(600f, -570f);
    private readonly List<AOEInstance> _aoes = new(2);
    private int _stage = -1; // 已經蓋住幾段

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    public override void OnActorCreated(Actor actor)
    {
        if (actor.OID == (uint)OID.DamageFloor)
            Advance(0, 2.5d);
    }

    public override void OnActorEAnim(Actor actor, uint state)
    {
        if (actor.OID != (uint)OID.DamageFloor)
            return;
        switch (state)
        {
            case 0x00100020u:
                Advance(1, 13.2d);
                break;
            case 0x00400080u:
                Advance(2, 13.1d);
                break;
            case 0x00010002u:
                Advance(3, default);
                break;
            case 0x04000800u:
            case 0x10002000u:
                if (_stage >= 0)
                    Advance(_stage, 3.1d);
                break;
            case 0x00040008u:
                Reset();
                break;
        }
    }

    public override void OnActorDestroyed(Actor actor)
    {
        if (actor.OID == (uint)OID.DamageFloor)
            Reset();
    }

    private void Advance(int stage, double next)
    {
        _stage = stage;
        _aoes.Clear();
        if (stage < 3)
            _aoes.Add(new(_stages[stage], _origin, 180f.Degrees(), WorldState.FutureTime(next)));
        if (stage > 0)
            _aoes.Add(new(_stages[stage - 1], _origin, 180f.Degrees()));
    }

    private void Reset()
    {
        _stage = -1;
        _aoes.Clear();
    }
}

// 迷宮期間離開首領腳下就無法發動技能（狀態 1284）。
sealed class BossHitbox(BossModule module) : BossComponent(module)
{
    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (actor.FindStatus((uint)SID.OutOfTheAction) != null)
            hints.Add(Loc.T("Stand inside boss hitbox to use actions!"));
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (actor.FindStatus((uint)SID.OutOfTheAction) != null)
        {
            var boss = Module.PrimaryActor;
            hints.GoalZones.Add(hints.GoalSingleTarget(boss.Position, boss.HitboxRadius - 0.5f, 5f));
        }
    }
}

// 迷宮裡沿途丟轟炸的聖天使（模型狀態 20）會一直往前走。
sealed class BombardmentDominions(BossModule module) : Components.Voidzone(module, 6f, GetDominions, 6f)
{
    private static List<Actor> GetDominions(BossModule module)
    {
        var enemies = module.Enemies((uint)OID.Dominion1);
        List<Actor> active = [];
        var count = enemies.Count;
        for (var i = 0; i < count; ++i)
            if (enemies[i].ModelState.ModelState == 20)
                active.Add(enemies[i]);
        return active;
    }
}

// 亞靈處女座的六名聖天使各要一人站在原地接，沒人接就全員究極爆發；地上物件繞圈顯示進度，離聖天使固定 14 碼。
sealed class DemiVirgoTowers(BossModule module) : AllianceTowers(module)
{
    public override void OnActorCreated(Actor actor)
    {
        if (actor.OID == (uint)OID.Dominion2)
            Towers.Add(new(actor.Position, 1f, 1, 1, activation: WorldState.FutureTime(10.8d), actorID: actor.InstanceID));
    }

    public override void OnActorEAnim(Actor actor, uint state)
    {
        if (actor.OID == (uint)OID.VirgoTower && state == 0x00040010u)
        {
            var pos = actor.Position + 14f * actor.Rotation.ToDirection();
            Towers.RemoveAll(t => t.Position.AlmostEqual(pos, 2f));
        }
    }

    public override void OnActorDestroyed(Actor actor)
    {
        if (actor.OID == (uint)OID.Dominion2)
            Remove(actor);
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID is (uint)AID.Penultima or (uint)AID.UltimateFlare)
            Remove(caster);
    }

    public override void Update()
    {
        var limit = WorldState.FutureTime(-3d);
        Towers.RemoveAll(t => t.Activation < limit);
    }

    private void Remove(Actor actor) => Towers.RemoveAll(t => t.ActorID == actor.InstanceID);
}

// 生命吸收連線：誰站在中間就轉到誰身上，由全聯盟輪流接 ⇒ 只畫線，不叫每個人都去搶。
sealed class DemiVirgoTether(BossModule module) : Components.InterceptTether(module, (uint)AID.LifeDrain, (uint)TetherID.Tether84)
{
    public override void AddHints(int slot, Actor actor, TextHints hints) { }
}

// 光波：場邊的 Dominion1 模型狀態變 24 後約 9 秒，沿面向打 70×10 的直線（不讀條）。
// 最後都停在北緣 x=605 朝南、南緣 x=585／625 朝北；每場第一次先出現在往西 10 碼處，發射前約 2.3 秒才滑過去
// ⇒ 在邊緣上的畫最近那條固定線；不在邊緣、或離固定線超過 10.5 碼，照當下位置畫。
sealed class RayOfLight(BossModule module) : Components.GenericAOEs(module, (uint)AID.RayOfLight2)
{
    private const byte ChargingModelState = 24;
    private static readonly AOEShapeRect rect = new(70f, 5f);
    private static readonly float[] northLanes = [605f], southLanes = [585f, 625f];
    private readonly List<(Actor Caster, DateTime Activation)> _casters = new(3);
    private readonly List<AOEInstance> _aoes = new(3);

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    public override void OnActorModelStateChange(Actor actor, byte modelState, byte animState1, byte animState2)
    {
        if (actor.OID == (uint)OID.Dominion1 && modelState == ChargingModelState)
        {
            Remove(actor);
            _casters.Add((actor, WorldState.FutureTime(9d)));
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        base.OnEventCast(caster, spell);
        if (spell.Action.ID == (uint)AID.RayOfLight1)
            Remove(caster);
    }

    public override void Update()
    {
        _aoes.Clear();
        // 漏掉發射事件時的上限：生效時間過了 2 秒還在就撤掉。
        var limit = WorldState.FutureTime(-2d);
        for (var i = _casters.Count - 1; i >= 0; --i)
        {
            var (c, at) = _casters[i];
            if (c.IsDeadOrDestroyed || at < limit)
                _casters.RemoveAt(i);
            else
                _aoes.Add(new(rect, LaneOrigin(c.Position), c.Rotation, at));
        }
    }

    private static WPos LaneOrigin(WPos pos)
    {
        var lanes = Math.Abs(pos.Z + 630f) < 1f ? northLanes : Math.Abs(pos.Z + 570f) < 1f ? southLanes : null;
        if (lanes == null)
            return pos.Quantized();
        var best = pos;
        var bestDist = 10.5f;
        for (var i = 0; i < lanes.Length; ++i)
        {
            var d = Math.Abs(lanes[i] - pos.X);
            if (d < bestDist)
            {
                bestDist = d;
                best = new(lanes[i], pos.Z);
            }
        }
        return best.Quantized();
    }

    private void Remove(Actor actor)
    {
        for (var i = _casters.Count - 1; i >= 0; --i)
            if (_casters[i].Caster == actor)
                _casters.RemoveAt(i);
    }
}

// 擁抱的陷阱：落點讀條結束後留下，有人踩進去立刻炸、沒人踩約 16.3 秒後自己炸，半徑 7 ⇒ 從讀條開始到炸掉都當危險。
sealed class EmbraceTrap(BossModule module) : Components.GenericAOEs(module, (uint)AID.Embrace3)
{
    private static readonly AOEShapeCircle circle = new(7f);
    private readonly List<AOEInstance> _aoes = new(4);

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.Embrace2)
            _aoes.Add(new(circle, spell.LocXZ, default, Module.CastFinishAt(spell)));
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == WatchedAction)
        {
            ++NumCasts;
            var pos = caster.Position;
            _aoes.RemoveAll(a => a.Origin.InCircle(pos, 1f));
        }
    }

    public override void Update()
    {
        // 漏掉爆炸事件時的上限：自爆時間（約 16.3 秒）再多留 2 秒。
        var limit = WorldState.FutureTime(-18.5d);
        _aoes.RemoveAll(a => a.Activation < limit);
    }
}

class Cataclysm(BossModule module) : Components.StayMove(module)
{
    public override void OnStatusGain(Actor actor, ActorStatus status)
    {
        if ((SID)status.ID == SID.AccelerationBomb && Raid.FindSlot(actor.InstanceID) is var slot && slot >= 0)
            PlayerStates[slot] = new(Requirement.Stay, status.ExpireAt);
    }

    public override void OnStatusLose(Actor actor, ActorStatus status)
    {
        if ((SID)status.ID == SID.AccelerationBomb && Raid.FindSlot(actor.InstanceID) is var slot && slot >= 0)
            PlayerStates[slot] = default;
    }
}

[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "The Combat Reborn Team (LTS)", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 636, NameID = 7909)]
public class A35UltimaP2(WorldState ws, Actor primary) : BossModule(ws, primary, ArenaCenter, DefaultBounds)
{
    public static readonly WPos ArenaCenter = new(600f, -600f);
    public static readonly ArenaBoundsSquare DefaultBounds = new(30f);
}
