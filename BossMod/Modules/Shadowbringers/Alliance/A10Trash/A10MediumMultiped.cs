namespace BossMod.Shadowbringers.Alliance.A10MediumMultiped;

// 契約：列舉＝模組知道的技能；列舉以外的敵方讀條由 Components.UnclaimedCastAOEs 照沒有模組時的猜法畫（高周波雷射、跳躍攻擊等）。
public enum OID : uint
{
    Boss = 0x2C7D, // R3.480 中型多腳
    SmallFlyer = 0x2C7C, // R1.320 小型飛行體，讀低功率能量彈放出能量球
    EnergyOrb = 0x2C79, // R1.000 能量球，沿出生面向直線慢慢飄、碰到人就爆
    SmallBiped = 0x2C7B, // R0.960 小型二足
    Helper = 0x233C
}

public enum AID : uint
{
    LowPowerEnergyShell = 18716, // SmallFlyer->self, 3.7s cast, single-target；放出能量球，本身不打人（不處理：沒有範圍）
    EnergyBlast = 18717 // EnergyOrb->player, no cast, single-target；能量球碰到人
}

// 能量球出生約 4.5 秒後沿出生面向直線前進（約每秒 2 碼），中心離人約 1.6 碼內就爆；畫成從球往前 3 碼的膠囊。
sealed class EnergyOrbs(BossModule module) : Components.GenericAOEs(module)
{
    private static readonly AOEShapeCapsule capsule = new(2.5f, 3f);
    private readonly List<Actor> _orbs = module.Enemies((uint)OID.EnergyOrb);
    private readonly HashSet<ulong> _exploded = [];
    private readonly List<AOEInstance> _aoes = new(8);

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    public override void Update()
    {
        _aoes.Clear();
        var activation = WorldState.FutureTime(0.5d);
        for (var i = 0; i < _orbs.Count; ++i)
        {
            var o = _orbs[i];
            if (!o.IsDestroyed && !o.IsDead && !_exploded.Contains(o.InstanceID))
                _aoes.Add(new(capsule, o.Position, o.Rotation, activation));
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.EnergyBlast)
            _exploded.Add(caster.InstanceID);
    }
}

sealed class A10MediumMultipedStates : StateMachineBuilder
{
    public A10MediumMultipedStates(A10MediumMultiped module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<EnergyOrbs>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>()
            .Raw.Update = () => !module.AnyGroupAlive();
    }
}

// 主體先倒時小型飛行體與還在飄的能量球仍有危險：整組都倒、球也消失才結束。
[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 700, NameID = 9137)]
public sealed class A10MediumMultiped(WorldState ws, Actor primary) : A10TrashModule(ws, primary)
{
    private static readonly uint[] group = [(uint)OID.Boss, (uint)OID.SmallFlyer, (uint)OID.SmallBiped];

    public bool AnyGroupAlive()
    {
        for (var g = 0; g < group.Length; ++g)
        {
            var enemies = Enemies(group[g]);
            for (var i = 0; i < enemies.Count; ++i)
                if (!enemies[i].IsDeadOrDestroyed)
                    return true;
        }
        var orbs = Enemies((uint)OID.EnergyOrb);
        for (var i = 0; i < orbs.Count; ++i)
            if (!orbs[i].IsDestroyed)
                return true;
        return false;
    }

    public override bool CheckReset()
    {
        for (var g = 0; g < group.Length; ++g)
        {
            var enemies = Enemies(group[g]);
            for (var i = 0; i < enemies.Count; ++i)
                if (enemies[i].InCombat)
                    return false;
        }
        return !AnyGroupAlive();
    }

    protected override void DrawEnemies(int pcSlot, Actor pc)
    {
        Arena.Actors(Enemies(group));
        Arena.Actors(Enemies((uint)OID.EnergyOrb), Colors.Object);
    }
}
