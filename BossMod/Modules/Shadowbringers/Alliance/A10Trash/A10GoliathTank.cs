namespace BossMod.Shadowbringers.Alliance.A10GoliathTank;

// 契約：列舉＝模組知道的技能；列舉以外的敵方讀條由 Components.UnclaimedCastAOEs 照沒有模組時的猜法畫（主砲雷射等）。
public enum OID : uint
{
    Boss = 0x2C7E, // R9.600 大型戰車
    MediumSelfDestruct = 0x2C7F, // R1.200 中型自爆，出生約 10.8～11.1 秒後自爆
    Helper = 0x233C
}

public enum AID : uint
{
    OmnidirectionalEnergyShellVisual = 18738, // Boss->self, 2.7s cast, single-target（不處理：只是起手動作）
    OmnidirectionalEnergyShell1 = 18743, // Helper->self, 3.7s cast, range 12 circle
    OmnidirectionalEnergyShell2 = 18744, // Helper->self, 3.7s cast, range 12-24 donut
    OmnidirectionalEnergyShell3 = 18745, // Helper->self, 3.7s cast, range 24-36 donut
    OmnidirectionalEnergyShell4 = 18746, // Helper->self, 3.7s cast, range 36-48 donut
    SelfDestruct = 18748 // MediumSelfDestruct->self, no cast, range 10 circle
}

// 全方位能量彈：圓 12 → 12～24 → 24～36 → 36～48 依序間隔 2 秒判定，每圈各有自己的讀條。
// 沒有模組時三個甜甜圈都被猜成「3 碼到外徑」，AI 只能一路往外逃；這裡只把下一圈當危險、後面幾圈交給閃避預判，圓炸完就回內圈。
sealed class OmnidirectionalEnergyShells(BossModule module) : Components.ConcentricAOEs(module, shapes, stepIntervals: [Step, Step, Step])
{
    private const double Step = 2d;
    private static readonly AOEShape[] shapes = [new AOEShapeCircle(12f), new AOEShapeDonut(12f, 24f), new AOEShapeDonut(24f, 36f), new AOEShapeDonut(36f, 48f)];

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.OmnidirectionalEnergyShell1)
            AddSequence(spell.LocXZ, Module.CastFinishAt(spell));
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        var order = spell.Action.ID switch
        {
            (uint)AID.OmnidirectionalEnergyShell1 => 0,
            (uint)AID.OmnidirectionalEnergyShell2 => 1,
            (uint)AID.OmnidirectionalEnergyShell3 => 2,
            (uint)AID.OmnidirectionalEnergyShell4 => 3,
            _ => -1
        };
        if (order >= 0)
            AdvanceSequence(order, caster.Position, WorldState.FutureTime(Step));
    }

    // 下一圈的判定沒來（首領倒地中斷讀條）就收掉，不讓整串卡著。
    public override void Update()
    {
        var now = WorldState.CurrentTime;
        for (var i = Sequences.Count - 1; i >= 0; --i)
            if ((now - Sequences[i].NextActivation).TotalSeconds > 1.5d)
                Sequences.RemoveAt(i);
    }
}

// 中型自爆沒有讀條：出生後約 10.8 秒原地炸 10 碼，期間會走動；剩 5 秒內才交給 AI 閃，之前只畫出來。
sealed class SelfDestruct(BossModule module) : Components.GenericAOEs(module)
{
    private const double Fuse = 10.8d, RiskyWithin = 5d;
    private static readonly AOEShapeCircle circle = new(10f);
    private readonly List<(Actor Bomb, DateTime Activation)> _bombs = new(3);
    private readonly List<AOEInstance> _aoes = new(3);

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    public override void OnActorCreated(Actor actor)
    {
        if (actor.OID == (uint)OID.MediumSelfDestruct)
            _bombs.Add((actor, WorldState.FutureTime(Fuse)));
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.SelfDestruct)
            _bombs.RemoveAll(b => b.Bomb.InstanceID == caster.InstanceID);
    }

    public override void Update()
    {
        _aoes.Clear();
        var now = WorldState.CurrentTime;
        for (var i = _bombs.Count - 1; i >= 0; --i)
        {
            var (bomb, activation) = _bombs[i];
            if (bomb.IsDestroyed || bomb.IsDead || (now - activation).TotalSeconds > 2d)
            {
                _bombs.RemoveAt(i);
                continue;
            }
            _aoes.Add(new(circle, bomb.Position, default, activation, risky: (activation - now).TotalSeconds <= RiskyWithin));
        }
    }
}

sealed class A10GoliathTankStates : StateMachineBuilder
{
    public A10GoliathTankStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<OmnidirectionalEnergyShells>()
            .ActivateOnEnter<SelfDestruct>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}

[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 700, NameID = 9138)]
public sealed class A10GoliathTank(WorldState ws, Actor primary) : A10TrashModule(ws, primary)
{
    protected override void DrawEnemies(int pcSlot, Actor pc)
    {
        Arena.Actor(PrimaryActor);
        Arena.Actors(Enemies((uint)OID.MediumSelfDestruct));
    }
}
