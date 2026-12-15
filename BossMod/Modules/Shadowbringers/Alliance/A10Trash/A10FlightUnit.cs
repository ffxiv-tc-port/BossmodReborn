namespace BossMod.Shadowbringers.Alliance.A10FlightUnit;

// 契約：列舉＝模組知道的技能；列舉以外的敵方讀條由 Components.UnclaimedCastAOEs 照沒有模組時的猜法畫（光刃斬機等）。
public enum OID : uint
{
    Boss = 0x2C80, // R2.800 飛行裝置
    Helper = 0x233C
}

public enum AID : uint
{
    PeripheralMissileBombing = 18753, // Boss->self, 4.7s cast, range 100 circle, raidwide
    HomingMissileBombing = 18754, // Boss->self, 2.7s cast, single-target；連線同時出現，連線對象決定飛彈的方向
    MissileImpact = 18755 // Helper->location, 0.7s cast, range 4 circle；每道 7 下
}

public enum TetherID : uint
{
    HomingMissile = 17 // player->Boss
}

sealed class PeripheralMissileBombing(BossModule module) : Components.RaidwideCast(module, (uint)AID.PeripheralMissileBombing);

// 連線出現約 5.1 秒後，每個被連線的人各一道：從首領往那人的方向、離首領 4 碼起每秒往外 4 碼、共 7 下（半徑 4）。
// 第一下只有 0.7 秒讀條，所以連線期間先把「首領→被連線者」整道當危險（被連線的本人不受限，讓他把線帶開）。
sealed class HomingMissileBait(BossModule module) : Components.GenericAOEs(module)
{
    private const float Length = 32f, HalfWidth = 4f;
    private const double FirstImpact = 6.0d, Timeout = 8d;
    private static readonly AOEShapeRect rect = new(Length, HalfWidth);
    private readonly List<(ulong Target, DateTime Activation)> _baits = new(6);
    private readonly List<AOEInstance> _aoes = new(6);

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    public override void OnTethered(Actor source, ActorTetherInfo tether)
    {
        if (tether.ID == (uint)TetherID.HomingMissile)
            _baits.Add((source.InstanceID, WorldState.FutureTime(FirstImpact)));
    }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.MissileImpact)
            _baits.Clear(); // 第一下開始讀條後改由 MissileLines 接手
    }

    public override void Update()
    {
        _aoes.Clear();
        var now = WorldState.CurrentTime;
        var boss = Module.PrimaryActor.Position;
        for (var i = _baits.Count - 1; i >= 0; --i)
        {
            var (id, activation) = _baits[i];
            var target = WorldState.Actors.Find(id);
            if (target == null || (now - activation).TotalSeconds > Timeout - FirstImpact)
            {
                _baits.RemoveAt(i);
                continue;
            }
            var dir = target.Position - boss;
            if (dir.LengthSq() > 0.01f)
                _aoes.Add(new(rect, boss, Angle.FromDirection(dir), activation, actorID: id));
        }
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        var aoes = CollectionsMarshal.AsSpan(_aoes);
        for (var i = 0; i < aoes.Length; ++i)
        {
            ref readonly var aoe = ref aoes[i];
            if (aoe.ActorID != actor.InstanceID)
                hints.AddForbiddenZone(aoe.Shape, aoe.Origin, aoe.Rotation, aoe.Activation);
        }
    }
}

// 每道的第一下在離首領 4 碼處；之後每一下都有自己的 0.7 秒讀條，落點＝上一下往首領反方向再 4 碼。
sealed class MissileLines(BossModule module) : Components.Exaflare(module, 4f)
{
    private const float Step = 4f;
    private const double Interval = 1.05d;
    private const int Explosions = 7;

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID != (uint)AID.MissileImpact)
            return;
        var loc = spell.LocXZ;
        if (FindLine(loc) is { } line)
        {
            line.NextExplosion = Module.CastFinishAt(spell);
            return;
        }
        var dir = loc - Module.PrimaryActor.Position;
        if (dir.LengthSq() < 1f)
            return;
        Lines.Add(new(loc, Step * dir.Normalized(), Module.CastFinishAt(spell), Interval, Explosions, Explosions));
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID != (uint)AID.MissileImpact)
            return;
        var pos = spell.TargetXZ;
        if (FindLine(pos) is not { } line)
            return;
        AdvanceLine(line, pos);
        if (line.ExplosionsLeft <= 0)
            Lines.Remove(line);
    }

    private Line? FindLine(WPos pos)
    {
        for (var i = 0; i < Lines.Count; ++i)
            if (Lines[i].Next.AlmostEqual(pos, 1.5f))
                return Lines[i];
        return null;
    }
}

sealed class A10FlightUnitStates : StateMachineBuilder
{
    public A10FlightUnitStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<PeripheralMissileBombing>()
            .ActivateOnEnter<HomingMissileBait>()
            .ActivateOnEnter<MissileLines>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}

[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 700, NameID = 9140)]
public sealed class A10FlightUnit(WorldState ws, Actor primary) : A10TrashModule(ws, primary);
