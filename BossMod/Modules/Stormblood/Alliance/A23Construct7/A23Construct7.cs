namespace BossMod.Stormblood.Alliance.A23Construct7;

class Destroy1(BossModule module) : Components.SingleTargetCast(module, (uint)AID.Destroy1);
class Destroy2(BossModule module) : Components.SingleTargetCast(module, (uint)AID.Destroy2);
class Accelerate(BossModule module) : Components.StackWithCastTargets(module, (uint)AID.Accelerate, 6f, 4);
class Compress1(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Compress1, new AOEShapeRect(104.2f, 3.5f));
class Compress2(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Compress2, new AOEShapeCross(100f, 3.5f));
class Pulverize1(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Pulverize1, 15f);
class Pulverize2(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Pulverize2, 12f);
class Ignite1(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Ignite1, new AOEShapeRect(104.2f, 10f));
class Lithobrake(BossModule module) : Components.ProximityAOEs(module, (uint)AID.Lithobrake2, 15f);
class Raidwides(BossModule module) : Components.RaidwideCasts(module, [(uint)AID.Incinerate1, (uint)AID.Incinerate2, (uint)AID.Incinerate3, (uint)AID.Incinerate4, (uint)AID.Subtract]);
class Ventilate(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Ventilate, 8f);

class Ignite2(BossModule module) : Components.SpreadFromIcon(module, (uint)IconID.Icon138, (uint)AID.Ignite2, 10f, 5d)
{
    public override void Update()
    {
        base.Update();
        var limit = WorldState.FutureTime(-3d);
        Spreads.RemoveAll(s => s.Activation < limit);
    }
}

class Triboelectricity(BossModule module) : Components.Voidzone(module, 8f, m => m.Enemies((uint)OID.LooseCog).Where(a => !a.IsDead && a.EventState != 7));
class Missiles(BossModule module) : Components.Voidzone(module, 4.3f, m => m.Enemies((uint)OID.Missile).Where(a => !a.IsDead && a.EventState != 7), 6f);

class AccelerationBomb(BossModule module) : Components.StayMove(module, 3d)
{
    public override void OnStatusGain(Actor actor, ActorStatus status)
    {
        if (status.ID == (uint)SID.AccelerationBomb && Raid.FindSlot(actor.InstanceID) is var slot && slot >= 0)
        {
            var state = new PlayerState(Requirement.Stay, status.ExpireAt);
            SetState(slot, ref state);
        }
    }

    public override void OnStatusLose(Actor actor, ActorStatus status)
    {
        if (status.ID == (uint)SID.AccelerationBomb && Raid.FindSlot(actor.InstanceID) is var slot && slot >= 0)
            ClearState(slot);
    }
}

// 磁鐵：連線的兩人互相牽引或排斥。異極會被吸到一起爆炸 ⇒ 拉開；同極會互相彈開 ⇒ 靠近。兩人的極性都看到才提示。
class PolarityTether(BossModule module) : BossComponent(module)
{
    private const float StretchDistance = 24f, StackDistance = 5f;
    private readonly List<(Actor A, Actor B)> _tethers = [];
    private DateTime _activation;

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.Ferrofluid)
            _activation = Module.CastFinishAt(spell, 2.1d);
    }

    public override void OnTethered(Actor source, ActorTetherInfo tether)
    {
        if (tether.ID == (uint)TetherID.Polarity && WorldState.Actors.Find(tether.Target) is { } target && !_tethers.Exists(t => t.A == target && t.B == source))
            _tethers.Add((source, target));
    }

    public override void OnUntethered(Actor source, ActorTetherInfo tether)
    {
        if (tether.ID == (uint)TetherID.Polarity)
            _tethers.RemoveAll(t => t.A == source || t.B == source);
    }

    public override void Update() => _tethers.RemoveAll(t => t.A.IsDeadOrDestroyed || t.B.IsDeadOrDestroyed);

    private static int Charge(Actor actor) => actor.FindStatus((uint)SID.PositiveCharge) != null ? 1 : actor.FindStatus((uint)SID.NegativeCharge) != null ? -1 : 0;

    private (Actor Partner, bool Stretch)? Partner(Actor actor)
    {
        foreach (var (a, b) in _tethers)
        {
            if (a != actor && b != actor)
                continue;
            var ca = Charge(a);
            var cb = Charge(b);
            return ca == 0 || cb == 0 ? null : (a == actor ? b : a, ca != cb);
        }
        return null;
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (Partner(actor) is not var (partner, stretch))
            return;
        if (stretch)
            hints.Add(Loc.T("Stretch tether!"), actor.Position.InCircle(partner.Position, StretchDistance));
        else
            hints.Add(Loc.T("Stack with tether partner!"), !actor.Position.InCircle(partner.Position, StackDistance));
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (Partner(actor) is not var (partner, stretch))
            return;
        var activation = _activation > WorldState.CurrentTime ? _activation : WorldState.FutureTime(4d);
        hints.AddForbiddenZone(stretch ? ShapeDistance.Circle(partner.Position, StretchDistance) : ShapeDistance.InvertedCircle(partner.Position, StackDistance), activation);
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        if (Partner(pc) is not var (partner, stretch))
            return;
        var bad = pc.Position.InCircle(partner.Position, stretch ? StretchDistance : StackDistance) == stretch;
        Arena.AddLine(pc.Position, partner.Position, bad ? Colors.Danger : Colors.Safe);
    }
}

// 執行清理：第一發有讀條，之後每發轉 60 度；轉向要等首領開始轉身或第二發打出來才知道，在那之前不猜。
class Dispose(BossModule module) : Components.GenericRotatingAOE(module)
{
    private static readonly AOEShapeCone _shape = new(104.2f, 30f.Degrees());
    private bool _firstDone;

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => Sequences.Count > 0 && _firstDone && Sequences[0].Increment == default ? [] : base.ActiveAOEs(slot, actor);

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        var (count, interval) = spell.Action.ID switch
        {
            (uint)AID.Dispose1 => (6, 1.2d),
            (uint)AID.Dispose3 => (12, 1d),
            _ => default
        };
        if (count == 0)
            return;
        _firstDone = false;
        Sequences.Clear();
        Sequences.Add(new(_shape, spell.LocXZ, spell.Rotation, default, Module.CastFinishAt(spell), interval, count, 1));
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (Sequences.Count == 0)
            return;
        switch (spell.Action.ID)
        {
            case (uint)AID.Dispose1:
            case (uint)AID.Dispose3:
                _firstDone = true;
                AdvanceSequence(0, WorldState.CurrentTime);
                break;
            case (uint)AID.Dispose2:
            case (uint)AID.Dispose4:
                SetDirection(spell.Rotation);
                AdvanceSequence(0, WorldState.CurrentTime);
                break;
        }
    }

    // _firstDone 之後 Rotation 仍是第一發的方向，直到方向確定為止
    private void SetDirection(Angle current)
    {
        ref var s = ref Sequences.Ref(0);
        var diff = (current - s.Rotation).Normalized();
        if (s.Increment != default || Math.Abs(diff.Deg) < 3f)
            return;
        s.Increment = diff.Rad > 0f ? 60f.Degrees() : -60f.Degrees();
        s.Rotation += s.Increment;
        s.MaxShownAOEs = 3;
    }

    public override void Update()
    {
        if (Sequences.Count == 0)
            return;
        if (Sequences[0].NextActivation < WorldState.FutureTime(-3d))
            Sequences.Clear();
        else if (_firstDone)
            SetDirection(Module.PrimaryActor.Rotation);
    }
}

// 滅絕晶片：三隊各被送到一座小平台，打倒自己那台之後走中央傳送點回去；身上還有加速度炸彈時先不催。
class Teleporter(BossModule module) : BossComponent(module)
{
    private readonly A23Construct7 _module = (A23Construct7)module;

    private bool ShouldTeleport(Actor actor) => _module.PlatformCleared && !actor.IsDead && actor.FindStatus((uint)SID.AccelerationBomb) == null;

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (ShouldTeleport(actor))
            hints.Add(Loc.T("Go to the teleporter!"));
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (ShouldTeleport(actor))
            hints.GoalZones.Add(hints.GoalSingleTarget(A23Construct7.TeleporterPosition, 1f, 10f));
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        if (_module.PlatformCleared)
            Arena.AddCircle(A23Construct7.TeleporterPosition, 1f, Colors.Safe, 2f);
    }
}

[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "The Combat Reborn Team (LTS)", PrimaryActorOID = (uint)OID.Construct, GroupType = BossModuleInfo.GroupType.CFC, GroupID = 550, NameID = 7237)]
public class A23Construct7(WorldState ws, Actor primary) : BossModule(ws, primary, MainCenter, MainBounds)
{
    public static readonly WPos MainCenter = new(800f, -141f);
    public static readonly WPos TeleporterPosition = new(800f, 800f);
    private static readonly WPos[] _platforms = [new(822.5f, 813f), new(800f, 774f), new(777.5f, 813f)];
    private static readonly uint[] _platformAdds = [(uint)OID.Construct711, (uint)OID.Construct712, (uint)OID.Construct713]; // 與 _platforms 同序
    private static readonly ArenaBoundsSquare MainBounds = new(30f);
    private static readonly ArenaBoundsCircle _platformBounds = new(14.5f);
    private static readonly ArenaBoundsComplex[] _exitBounds = [.. _platforms.Select(p => new ArenaBoundsComplex([new Polygon(p, 14.5f, 64), new RectangleSE(p, TeleporterPosition, 3.5f), new Polygon(TeleporterPosition, 3.5f, 32)]))];

    public int Platform = -1;
    public bool PlatformCleared;

    protected override void UpdateModule()
    {
        if (Raid.Player() is not { } player)
            return;

        if (player.Position.Z < 400f)
        {
            Platform = -1;
            PlatformCleared = false;
            SetArena(MainCenter, MainBounds);
            return;
        }

        if (Platform < 0)
            Platform = Array.IndexOf(_platforms, _platforms.MinBy(p => (p - player.Position).LengthSq()));
        PlatformCleared |= Enemies(_platformAdds[Platform]).Any(a => a.IsDead);

        if (PlatformCleared)
            SetArena(_exitBounds[Platform].Center, _exitBounds[Platform]);
        else
            SetArena(_platforms[Platform], _platformBounds);
    }

    private void SetArena(WPos center, ArenaBounds bounds)
    {
        if (Arena.Bounds == bounds && Arena.Center == center)
            return;
        Arena.Bounds = bounds;
        Arena.Center = center;
    }

    // 平台上只打自己那台，別隊的不當目標
    protected override void CalculateModuleAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (Platform < 0)
            return;
        foreach (var e in hints.PotentialTargets)
            if (e.Actor.OID != _platformAdds[Platform] && e.Actor.OID is (uint)OID.Construct711 or (uint)OID.Construct712 or (uint)OID.Construct713)
                e.Priority = AIHints.Enemy.PriorityUndesirable;
    }

    protected override void DrawEnemies(int pcSlot, Actor pc)
    {
        if (Platform < 0)
            Arena.Actor(PrimaryActor);
        else
            Arena.Actors(Enemies(_platformAdds[Platform]));
    }
}
