namespace BossMod.RealmReborn.Dungeon.D24TamTaraHard.D243AvereBravearm;

public enum OID : uint
{
    Boss = 0xBF3, // R1.8
    EddaPureheart = 0xBF4, // R0.5
    GroomToBe = 0xBF0, // R0.5
    BestGargoyle = 0xBF1, // R2.3
    BestVodoriga = 0xBF2, // R1.2
    EddaCircle = 0x1E963E // R0.5
}

public enum AID : uint
{
    AutoAttack = 872, // Boss->player, no cast, single-target
    RedWedding = 2402, // EddaPureheart->self, no cast, range 50+R circle
    EyesForYou = 2403, // Boss->self, no cast, range 6+R cone
    HeadOverHeels = 2404, // Boss->player, no cast, single-target
    Desolation = 2406, // BestGargoyle->self, 2.5s cast, range 55+R width 6 rect
    TerrorEye = 2407 // BestVodoriga->location, 2.5s cast, range 6 circle
}

sealed class EyesForYou(BossModule module) : Components.Cleave(module, (uint)AID.EyesForYou, new AOEShapeCone(7.8f, 45f.Degrees()));
sealed class Desolation(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Desolation, new AOEShapeRect(57.3f, 3f));
sealed class TerrorEye(BossModule module) : Components.SimpleAOEs(module, (uint)AID.TerrorEye, 6f);
sealed class EddaCircle(BossModule module) : Components.Voidzone(module, 5.5f, m => m.Enemies((uint)OID.EddaCircle).Where(z => z.EventState != 7));

// 艾妲開始唸咒（模型狀態 12）到傷害生效約 36 秒，期間沒有讀條。
sealed class RedWedding(BossModule module) : Components.RaidwideInstant(module, (uint)AID.RedWedding, 36.1d)
{
    public override void OnActorModelStateChange(Actor actor, byte modelState, byte animState1, byte animState2)
    {
        if (actor.OID == (uint)OID.EddaPureheart && modelState == 12)
            Activation = WorldState.FutureTime(Delay);
    }

    public override void Update()
    {
        if (Activation != default && Activation.AddSeconds(3d) < WorldState.CurrentTime)
            Activation = default;
    }
}

sealed class Grooms(BossModule module) : Components.AddsMulti(module, [(uint)OID.GroomToBe, (uint)OID.BestGargoyle, (uint)OID.BestVodoriga])
{
    private readonly List<Actor> _grooms = module.Enemies((uint)OID.GroomToBe);

    public override void AddGlobalHints(GlobalHints hints)
    {
        var count = _grooms.Count;
        for (var i = 0; i < count; ++i)
        {
            if (!_grooms[i].IsDeadOrDestroyed)
            {
                hints.Add(Loc.T("Kill the zombies before they reach the center!"));
                return;
            }
        }
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
        => hints.PrioritizeTargetsByOID((uint)OID.GroomToBe, 1);
}

sealed class D243AvereBravearmStates : StateMachineBuilder
{
    public D243AvereBravearmStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<EyesForYou>()
            .ActivateOnEnter<Desolation>()
            .ActivateOnEnter<TerrorEye>()
            .ActivateOnEnter<EddaCircle>()
            .ActivateOnEnter<RedWedding>()
            .ActivateOnEnter<Grooms>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}

// 沒有錄影：場地＝碰撞地板裡放得下的最大圓（比房間小，保守側）。
[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "LTS (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 24, NameID = 2860)]
public sealed class D243AvereBravearm(WorldState ws, Actor primary) : BossModule(ws, primary, new(-50f, -13.5f), new ArenaBoundsCircle(17.5f))
{
    protected override void DrawEnemies(int pcSlot, Actor pc)
    {
        Arena.Actor(PrimaryActor);
        Arena.Actors(Enemies((uint)OID.EddaPureheart), Colors.Object, true);
    }
}
