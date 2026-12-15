namespace BossMod.Shadowbringers.Alliance.A14WalkingFortress;

sealed class Neutralization(BossModule module) : Components.SingleTargetCast(module, (uint)AID.Neutralization);
sealed class LaserSaturation(BossModule module) : Components.RaidwideCast(module, (uint)AID.LaserSaturation);
sealed class LaserTurret(BossModule module) : Components.SimpleAOEs(module, (uint)AID.LaserTurret, new AOEShapeRect(90f, 4f));
sealed class GroundToGroundMissile(BossModule module) : Components.SimpleAOEs(module, (uint)AID.GroundToGroundMissile, 6f);
sealed class BallisticImpact(BossModule module) : Components.SpreadFromCastTargets(module, (uint)AID.BallisticImpact, 6f);
sealed class MarxImpact(BossModule module) : Components.SimpleAOEs(module, (uint)AID.MarxImpact, 22f);
sealed class ConvenientSelfDestructionSmall(BossModule module) : Components.SimpleAOEs(module, (uint)AID.ConvenientSelfDestructionSmall, 22f);
sealed class ClangingBlow(BossModule module) : Components.SingleTargetCast(module, (uint)AID.ClangingBlow);
sealed class ShrapnelImpact(BossModule module) : Components.StackWithCastTargets(module, (uint)AID.ShrapnelImpact, 6f);
sealed class CentrifugalSpin(BossModule module) : Components.SimpleAOEs(module, (uint)AID.CentrifugalSpin, new AOEShapeRect(30f, 4f));
sealed class SidestrikingSpin(BossModule module) : Components.SimpleAOEs(module, (uint)AID.SidestrikingSpin, new AOEShapeRect(12f, 15f));
sealed class AnnihilationBombing(BossModule module) : Components.RaidwideCast(module, (uint)AID.AnnihilationBombing);

// 殲滅轟炸要躲進 2P 撐開的防護壁：讀條開始後約 1～3 秒她才展開，展開後圈外都當危險。
sealed class DeployDefenses(BossModule module) : Components.GenericAOEs(module, (uint)AID.AnnihilationBombing, "Go to safe spot!")
{
    private static readonly AOEShapeDonut outside = new(6f, 80f);
    private WPos? _shield;
    private DateTime _activation;
    private AOEInstance? _aoe;

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => Utils.ZeroOrOne(ref _aoe);

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == WatchedAction)
        {
            _activation = Module.CastFinishAt(spell);
            Refresh();
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.DeployDefenses)
        {
            _shield = caster.Position;
            Refresh();
        }
        else if (spell.Action.ID == WatchedAction)
        {
            ++NumCasts;
            Clear();
        }
    }

    public override void Update()
    {
        if (_activation != default && WorldState.CurrentTime > _activation.AddSeconds(2d))
            Clear();
    }

    private void Refresh()
    {
        if (_shield is { } shield && _activation != default)
            _aoe = new(outside, shield, default, _activation);
    }

    private void Clear()
    {
        _activation = default;
        _shield = null;
        _aoe = null;
    }
}

// 對人飛彈亂射：讀條期間每隔約 3 秒一組 8 個圖示標在 Helper 上，標記當下 Helper 的位置＝那一波 15×15 方格的中心；
// Helper 之後會瞬移，所以記座標、不跟人。各波在讀條結束後約 0.1、2.1、4.2 秒依標記順序落下（沒有讀條）。
// 方格會蓋滿大半個場地，只把最早一波當危險、下一波只預告。
sealed class MissileBarrage(BossModule module) : Components.GenericAOEs(module)
{
    private static readonly AOEShapeRect square = new(7.5f, 7.5f, 7.5f);
    private const double FirstWave = 0.1d, WaveInterval = 2.05d, NoCastFallback = 6d, Expire = 8d;

    private sealed class Wave(int index, DateTime marked)
    {
        public readonly int Index = index;
        public readonly DateTime Marked = marked;
        public readonly List<WPos> Centers = new(8);
    }

    private readonly List<Wave> _waves = new(3);
    private readonly List<AOEInstance> _aoes = new(16);
    private int _nextIndex;
    private DateTime _lastIcon, _castEnd;

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    public override void OnEventIcon(Actor actor, uint iconID, ulong targetID)
    {
        if (iconID != (uint)IconID.MissileTarget)
            return;
        var now = WorldState.CurrentTime;
        if (_waves.Count == 0)
        {
            // 一輪的標記都在第一波落下前給完，所以沒有待落的波＝新的一輪；讀條可能比第一組標記早到。
            _nextIndex = 0;
            if (_castEnd < now)
                _castEnd = default;
        }
        if (_waves.Count == 0 || (now - _lastIcon).TotalSeconds > 1d)
            _waves.Add(new(_nextIndex++, now));
        _waves[^1].Centers.Add(actor.Position);
        _lastIcon = now;
    }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID is (uint)AID.MissileBarrage5 or (uint)AID.MissileBarrage6 or (uint)AID.MissileBarrage9)
            _castEnd = Module.CastFinishAt(spell);
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID != (uint)AID.MissileImpact)
            return;
        var pos = caster.Position;
        for (var i = 0; i < _waves.Count; ++i)
        {
            var centers = _waves[i].Centers;
            for (var j = 0; j < centers.Count; ++j)
            {
                if ((centers[j] - pos).LengthSq() < 1f)
                {
                    centers.RemoveAt(j);
                    if (centers.Count == 0)
                        _waves.RemoveAt(i);
                    return;
                }
            }
        }
    }

    public override void Update()
    {
        _aoes.Clear();
        if (_waves.Count == 0)
            return;
        var now = WorldState.CurrentTime;
        var expire = _castEnd != default ? _castEnd.AddSeconds(Expire) : _lastIcon.AddSeconds(Expire + NoCastFallback);
        if (now > expire)
        {
            _waves.Clear();
            return;
        }
        var max = _waves.Count > 2 ? 2 : _waves.Count;
        for (var i = 0; i < max; ++i)
        {
            var w = _waves[i];
            var activation = _castEnd != default ? _castEnd.AddSeconds(FirstWave + WaveInterval * w.Index) : w.Marked.AddSeconds(NoCastFallback);
            var color = i == 0 && max > 1 ? Colors.Danger : default;
            for (var j = 0; j < w.Centers.Count; ++j)
                _aoes.Add(new(square, w.Centers[j], default, activation, color, i == 0));
        }
    }
}

// 前後齊射＝前後兩道、側面齊射＝左右兩道 90 度扇形，正側面／正前後安全。
sealed class LaserSuppression(BossModule module) : Components.SimpleAOEs(module, (uint)AID.LaserSuppression, new AOEShapeCone(60f, 45f.Degrees()));

// 被駭的戰車自爆可以躲在另一台戰車後面擋掉；擋的只算施放者以外的戰車。
sealed class ConvenientSelfDestructionLarge(BossModule module) : Components.CastLineOfSightAOE(module, (uint)AID.ConvenientSelfDestructionLarge, 85f)
{
    public override ReadOnlySpan<Actor> BlockerActors()
    {
        var tanks = Module.Enemies((uint)OID.GoliathTank);
        var caster = ActiveCaster;
        var blockers = new List<Actor>(tanks.Count);
        for (var i = 0; i < tanks.Count; ++i)
            if (tanks[i] != caster)
                blockers.Add(tanks[i]);
        return CollectionsMarshal.AsSpan(blockers);
    }
}

// 三道俯衝同時開始讀條、依序結算；三道可能蓋滿全場，所以只把最先結算的當危險、下一道只預告。
// 每道結算後約 0.1 秒起，從那道的起點往前炸 7 下（每下往前約 8.7 碼、間隔約 0.55 秒、往前 15 碼寬 20）＝傷害主體：
// 結算後那道改成「下一下的位置到道尾」繼續標危險，每炸一下往前縮；炸過的後段可以站。
sealed class Divebomb(BossModule module) : Components.GenericAOEs(module)
{
    // 步距實測 8.6～9.4 碼、人有半徑，危險段起點比下一下炸點再往回留 TrailMargin，AI 不會貼著炸點邊緣站。
    private const float LaneLength = 60f, HalfWidth = 10f, TrailStep = 8.7f, TrailMargin = 1.5f;
    private const double TrailFirstDelay = 0.1d, TrailInterval = 0.5d, TrailTimeout = 5d;
    private static readonly AOEShapeRect rect = new(LaneLength, HalfWidth);
    private readonly List<AOEInstance> _aoes = new(3);
    private readonly List<Trail> _trails = new(3);
    private readonly List<AOEInstance> _visible = new(5);

    private sealed class Trail(WPos origin, Angle rotation, DateTime activation, DateTime expire)
    {
        public readonly WPos Origin = origin;
        public readonly Angle Rotation = rotation;
        public readonly DateTime Expire = expire;
        public float Next;
        public AOEInstance Aoe = new(rect, origin, rotation, activation);
    }

    private static bool IsLane(uint aid) => aid is (uint)AID.DivebombLane1 or (uint)AID.DivebombLane2 or (uint)AID.DivebombLane3;

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor)
    {
        _visible.Clear();
        for (var i = 0; i < _trails.Count; ++i)
            _visible.Add(_trails[i].Aoe);
        var count = _aoes.Count;
        var max = count > 2 ? 2 : count;
        var aoes = CollectionsMarshal.AsSpan(_aoes);
        for (var i = 0; i < max; ++i)
        {
            ref var aoe = ref aoes[i];
            aoe.Risky = i == 0;
            aoe.Color = i == 0 && max > 1 ? Colors.Danger : default;
            _visible.Add(aoe);
        }
        return CollectionsMarshal.AsSpan(_visible);
    }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (IsLane(spell.Action.ID))
        {
            _aoes.Add(new(rect, spell.LocXZ, spell.Rotation, Module.CastFinishAt(spell), actorID: caster.InstanceID));
            _aoes.Sort((a, b) => a.Activation.CompareTo(b.Activation));
        }
    }

    public override void OnCastFinished(Actor caster, ActorCastInfo spell)
    {
        if (!IsLane(spell.Action.ID))
            return;
        var count = _aoes.Count;
        for (var i = 0; i < count; ++i)
        {
            if (_aoes[i].ActorID == caster.InstanceID)
            {
                var lane = _aoes[i];
                _aoes.RemoveAt(i);
                _trails.Add(new(lane.Origin, lane.Rotation, WorldState.FutureTime(TrailFirstDelay), WorldState.FutureTime(TrailTimeout)));
                return;
            }
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID != (uint)AID.DivebombTrail)
            return;
        // 每道的軸線互相平行、相隔 20 碼，用「炸點落在哪一道的軸線上」認領，不靠施放者 id（同一個 Helper 會輪流炸不同道）。
        for (var i = 0; i < _trails.Count; ++i)
        {
            var t = _trails[i];
            var dir = t.Rotation.ToDirection();
            var offset = caster.Position - t.Origin;
            var along = offset.Dot(dir);
            if (Math.Abs(offset.Dot(dir.OrthoL())) > 2f || along < -2f || along > LaneLength)
                continue;
            t.Next = Math.Max(t.Next, along + TrailStep);
            if (t.Next >= LaneLength)
            {
                _trails.RemoveAt(i);
                return;
            }
            var start = t.Next - TrailMargin;
            t.Aoe = new(new AOEShapeRect(LaneLength - start, HalfWidth), t.Origin + start * dir, t.Rotation, WorldState.FutureTime(TrailInterval));
            return;
        }
    }

    public override void Update()
    {
        for (var i = _trails.Count - 1; i >= 0; --i)
            if (WorldState.CurrentTime > _trails[i].Expire)
                _trails.RemoveAt(i);
    }
}

// 戰車雷射：點名約 3.3 秒後，離被點名者最近的大型戰車朝他打一道直線（不讀條、打得到被點名者）⇒ 當誘導：
// 被點名者把線帶離隊友，其他人避開那道線。
sealed class GoliathTankLaserTurret(BossModule module) : Components.GenericBaitAway(module, (uint)AID.LaserTurretTank)
{
    private static readonly AOEShapeRect rect = new(85f, 5f);
    private readonly List<Actor> _tanks = module.Enemies((uint)OID.GoliathTank);

    public override void OnEventIcon(Actor actor, uint iconID, ulong targetID)
    {
        if (iconID != (uint)IconID.TurretLockon)
            return;
        Actor? closest = null;
        var bestDistSq = float.MaxValue;
        var count = _tanks.Count;
        for (var i = 0; i < count; ++i)
        {
            var t = _tanks[i];
            var distSq = (t.Position - actor.Position).LengthSq();
            if (!t.IsDeadOrDestroyed && distSq < bestDistSq)
            {
                bestDistSq = distSq;
                closest = t;
            }
        }
        if (closest != null)
            CurrentBaits.Add(new(closest, actor, rect, WorldState.FutureTime(3.3d)));
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == WatchedAction)
        {
            ++NumCasts;
            CurrentBaits.RemoveAll(b => b.Source == caster);
        }
    }

    public override void Update()
    {
        // 漏掉發射事件（戰車中途倒下等）時的上限：生效時間過了 2 秒還在就撤掉。
        var limit = WorldState.FutureTime(-2d);
        CurrentBaits.RemoveAll(b => b.Activation < limit || b.Source.IsDeadOrDestroyed);
    }
}

// 首領的無敵來自大型戰車的連線、戰車全倒才解除，所以首領無敵期間先打戰車；首領本身由 UnclaimedCastAOEs 降成無敵優先度。
// 只把預設優先度的戰車拉高：被判成不該打（沒在跟我方戰鬥等）的照舊。
sealed class GoliathTankPriority(BossModule module) : BossComponent(module)
{
    private readonly List<Actor> _tanks = module.Enemies((uint)OID.GoliathTank);

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (Module.PrimaryActor.FindStatus((uint)SID.Invincibility) == null)
            return;
        var count = _tanks.Count;
        for (var i = 0; i < count; ++i)
        {
            var t = _tanks[i];
            if (hints.FindEnemy(t) is { } e && e.Actor == t && e.Priority == 0)
                e.Priority = 1;
        }
    }
}

// 場地＝碰撞資料的方形甲板（x 870.25～930、z 397.25～457），內縮到半邊 29.5；南側通道戰鬥中封閉，不放進場地。
[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "The Combat Reborn Team, ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 700, NameID = 9153)]
public sealed class A14WalkingFortress(WorldState ws, Actor primary) : BossModule(ws, primary, new(900f, 427f), new ArenaBoundsSquare(29.5f));
