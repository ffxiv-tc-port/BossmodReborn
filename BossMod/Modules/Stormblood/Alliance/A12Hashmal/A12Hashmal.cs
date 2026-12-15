namespace BossMod.Stormblood.Alliance.A12Hashmal;

sealed class Raidwides(BossModule module) : Components.RaidwideCasts(module, [(uint)AID.QuakeIV, (uint)AID.ControlTowerRaidwide, (uint)AID.CommandTowerRaidwide, (uint)AID.SubmissionTowerRaidwide, (uint)AID.Landwaster2, (uint)AID.ToDust, (uint)AID.Demolish]);

// 制裁之刃沒有讀條，接在統治之塔判定之後。
sealed class Sanction(BossModule module) : Components.RaidwideInstant(module, (uint)AID.Sanction1, 3.1d)
{
    public override void Update()
    {
        if (Activation != default && WorldState.CurrentTime > Activation.AddSeconds(2d))
            Activation = default;
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.ControlTowerRaidwide)
        {
            Activation = WorldState.FutureTime(Delay);
        }
        else if (spell.Action.ID is (uint)AID.Sanction1 or (uint)AID.Sanction2)
        {
            ++NumCasts;
            Activation = default;
        }
    }
}

// 死刑扇形：方向在讀條開始時固定；被打的坦克不要求閃，其他人離開。
sealed class RockCutter(BossModule module) : Components.SimpleAOEs(module, (uint)AID.RockCutter, new AOEShapeCone(10f, 45f.Degrees()))
{
    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => Module.PrimaryActor.TargetID == actor.InstanceID ? [] : base.ActiveAOEs(slot, actor);
}
sealed class RockCutterHint(BossModule module) : Components.SingleTargetCast(module, (uint)AID.RockCutter);

sealed class JaggedEdge(BossModule module) : Components.SimpleAOEs(module, (uint)AID.JaggedEdge, 8f);
sealed class ControlTower(BossModule module) : Components.SimpleAOEs(module, (uint)AID.ControlTower, 6f);
sealed class CommandTower(BossModule module) : Components.SimpleAOEs(module, (uint)AID.CommandTower, 10f);
sealed class EarthShaker(BossModule module) : Components.SimpleAOEs(module, (uint)AID.EarthShaker, new AOEShapeCone(60.5f, 30f.Degrees()));
sealed class Towerfall(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Towerfall, new AOEShapeRect(40.5f, 8f));

// 左右兩版 EXD 形狀相同（從施放者起算的矩形），一律照讀條位置與方向畫；王讀條時站在場邊，所以只蓋到一側。
sealed class ExtremeEdge(BossModule module) : Components.SimpleAOEGroups(module, [(uint)AID.ExtremeEdgeL, (uint)AID.ExtremeEdgeR], new AOEShapeRect(66f, 18f));

// 24 人分三組分攤。
sealed class FallingBoulder(BossModule module) : Components.StackWithCastTargets(module, (uint)AID.FallingBoulder, 6f, 8);
sealed class FallingRock(BossModule module) : Components.SpreadFromCastTargets(module, (uint)AID.FallingRock, 8f);

// 小怪要在限時內打掉（揚沙、破魔震的來源）。
sealed class Adds(BossModule module) : Components.AddsMulti(module, [(uint)OID.SandSphere, (uint)OID.PennantstoneGolem, (uint)OID.CommandTowerAdd], 1);

// 由地上物件的動畫預告、判定本身沒有讀條（或讀條太短）的範圍；同位置只留一筆，判定沒來時 2 秒後收掉。
abstract class ObjectAOEs(BossModule module, uint objectOID, uint aid, AOEShape shape) : Components.GenericAOEs(module, aid)
{
    private readonly List<AOEInstance> _aoes = [];

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    // 預告動畫 → 離判定還有幾秒；0＝不是預告
    protected abstract double Delay(uint state);

    public override void OnActorEAnim(Actor actor, uint state)
    {
        if (actor.OID == objectOID && Delay(state) is var delay && delay > 0d)
            Predict(actor.Position, actor.Rotation, WorldState.FutureTime(delay));
    }

    protected void Predict(WPos origin, Angle rotation, DateTime activation)
    {
        Remove(origin);
        _aoes.Add(new(shape, origin.Quantized(), rotation, activation));
    }

    protected void Remove(WPos origin)
    {
        for (var i = _aoes.Count - 1; i >= 0; --i)
            if (_aoes[i].Origin.AlmostEqual(origin, 2f))
                _aoes.RemoveAt(i);
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == WatchedAction)
        {
            ++NumCasts;
            Remove(caster.Position);
        }
    }

    public override void Update()
    {
        var limit = WorldState.FutureTime(-2d);
        for (var i = _aoes.Count - 1; i >= 0; --i)
            if (_aoes[i].Activation < limit)
                _aoes.RemoveAt(i);
    }
}

// 統治之塔倒塌：物件的面向＝倒塌方向。
sealed class TowerfallControl(BossModule module) : ObjectAOEs(module, (uint)OID.ControlTowerObject, (uint)AID.TowerfallControl, new AOEShapeRect(40.5f, 5f))
{
    protected override double Delay(uint state) => state switch
    {
        0x00100020u => 6.7d,
        0x00400080u => 2.7d,
        _ => default
    };
}

// 錘擊傷害隨距離衰減（表列 40 米），讀條只有 1 秒，從錘子的動畫就開始畫。
sealed class Hammerfall(BossModule module) : ObjectAOEs(module, (uint)OID.EarthHammerObject, (uint)AID.Hammerfall, new AOEShapeCircle(20f))
{
    protected override double Delay(uint state) => state switch
    {
        0x00100020u => 7.2d,
        0x00400080u => 4.2d,
        0x01000200u => 1.3d,
        _ => default
    };

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == WatchedAction)
            Predict(spell.LocXZ, default, Module.CastFinishAt(spell));
    }
}

// 站著的塔會擋路：從場地扣掉（比塔身多 0.5 米，避免貼著卡住）。
sealed class TowerObstacles(BossModule module) : BossComponent(module)
{
    private static readonly Polygon[] _baseArena = [new(A12Hashmal.ArenaCenter, A12Hashmal.ArenaRadius, 64)];
    private readonly List<(ulong ID, Polygon Shape)> _towers = [];

    public override void OnActorEAnim(Actor actor, uint state)
    {
        if (actor.OID != (uint)OID.TowerCollision)
            return;

        var distSq = (actor.Position - A12Hashmal.ArenaCenter).LengthSq();
        var central = distSq < 1f;
        if (!central && distSq is <= 25f or >= 225f)
            return;

        if (state == 0x00040008u)
        {
            if (!_towers.Any(t => t.ID == actor.InstanceID))
            {
                _towers.Add((actor.InstanceID, central ? new(A12Hashmal.ArenaCenter, 6.5f, 32) : new(actor.Position, 5.5f, 24)));
                Rebuild();
            }
        }
        else if (state is 0x00010002u or 0x04000800u)
        {
            Remove(actor);
        }
    }

    public override void OnActorDestroyed(Actor actor) => Remove(actor);

    private void Remove(Actor actor)
    {
        if (_towers.RemoveAll(t => t.ID == actor.InstanceID) != 0)
            Rebuild();
    }

    private void Rebuild()
    {
        if (_towers.Count == 0)
        {
            Arena.Bounds = A12Hashmal.DefaultBounds;
            Arena.Center = A12Hashmal.ArenaCenter;
            return;
        }
        var bounds = new ArenaBoundsComplex(_baseArena, [.. _towers.Select(t => t.Shape)]);
        Arena.Bounds = bounds;
        Arena.Center = bounds.Center;
    }
}

// 場地＝碰撞資料的圓形廣場（半徑約 29.8）；南北通道戰鬥中封閉，不放進場地。
[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "The Combat Reborn Team, ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 281, NameID = 6922)]
public sealed class A12Hashmal(WorldState ws, Actor primary) : BossModule(ws, primary, ArenaCenter, DefaultBounds)
{
    public static readonly WPos ArenaCenter = new(-320f, -46f);
    public const float ArenaRadius = 29.5f;
    public static readonly ArenaBoundsCircle DefaultBounds = new(ArenaRadius);
}
