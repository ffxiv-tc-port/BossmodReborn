namespace BossMod.RealmReborn.Dungeon.D21HalataliHard.D211Pyracmon;

public enum OID : uint
{
    Boss = 0xAC5, // R4.0
    MammetAdmirer = 0xAC8, // R0.15
    Helper = 0x1B2 // R0.5
}

public enum AID : uint
{
    AutoAttack = 870, // Boss->player, no cast, single-target
    Microwall = 2074, // MammetAdmirer->self, 6.5s cast, range 6 circle, gives Manawall
    ThousandTonzeSwing = 2075, // Boss->self, 16.0s cast, range 20+R circle, covers the whole arena
    PredatorialInstinct = 2076, // Boss->self, no cast, range 50+R circle
    PiercingGlower = 2077, // Boss->self, 2.3s cast, range 17+R width 7 rect
    HundredTonzeSwipe = 2079, // Boss->self, 2.5s cast, range 6+R 120-degree cone
    HundredTonzeSwing = 2080, // Boss->self, 4.0s cast, range 8+R circle
    EyeOfTheBeholder = 2081, // Boss->self, 1.0s cast, range 8-15+R 270-degree donut sector
    IronBall = 2141 // Helper->self, 0.7s cast, range 2+R circle
}

public enum SID : uint
{
    Manawall = 169
}

sealed class PiercingGlower(BossModule module) : Components.SimpleAOEs(module, (uint)AID.PiercingGlower, new AOEShapeRect(21f, 3.5f));
sealed class HundredTonzeSwipe(BossModule module) : Components.SimpleAOEs(module, (uint)AID.HundredTonzeSwipe, new AOEShapeCone(10f, 60f.Degrees()));
sealed class HundredTonzeSwing(BossModule module) : Components.SimpleAOEs(module, (uint)AID.HundredTonzeSwing, 12f);
sealed class EyeOfTheBeholder(BossModule module) : Components.SimpleAOEs(module, (uint)AID.EyeOfTheBeholder, new AOEShapeDonutSector(8f, 19f, 135f.Degrees()));
sealed class IronBall(BossModule module) : Components.SimpleAOEs(module, (uint)AID.IronBall, 2.5f);

// 範圍蓋滿整個場地，躲不掉 ⇒ 不畫危險區（免得 AI 往場邊跑、離拉桿更遠）；拉桿叫出的幻象人偶讀條時進它的圈拿堅壁。
sealed class ThousandTonzeSwing(BossModule module) : Components.CastHint(module, (uint)AID.ThousandTonzeSwing, "Use the lever for Manawall!", true)
{
    private const float BubbleRadius = 6f;
    private readonly List<(Actor Mammet, DateTime Activation)> _bubbles = [];

    private bool NeedsBubble(Actor actor) => Active && _bubbles.Count != 0 && actor.FindStatus((uint)SID.Manawall) == null;

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        base.OnCastStarted(caster, spell);
        if (spell.Action.ID == (uint)AID.Microwall)
            _bubbles.Add((caster, Module.CastFinishAt(spell)));
    }

    public override void OnCastFinished(Actor caster, ActorCastInfo spell)
    {
        base.OnCastFinished(caster, spell);
        if (spell.Action.ID == (uint)AID.Microwall)
            _bubbles.RemoveAll(b => b.Mammet == caster);
    }

    public override void Update()
    {
        if (_bubbles.Count != 0)
            _bubbles.RemoveAll(b => b.Mammet.IsDeadOrDestroyed || b.Activation.AddSeconds(1d) < WorldState.CurrentTime);
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (!NeedsBubble(actor))
            return;
        var inside = false;
        var count = _bubbles.Count;
        for (var i = 0; i < count; ++i)
            inside |= actor.Position.InCircle(_bubbles[i].Mammet.Position, BubbleRadius);
        hints.Add(Loc.T("Stand in the Mammet Admirer bubble!"), !inside);
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (NeedsBubble(actor))
        {
            var b = _bubbles[0];
            hints.AddForbiddenZone(ShapeDistance.InvertedCircle(b.Mammet.Position, BubbleRadius - 0.5f), b.Activation);
        }
    }

    public override void DrawArenaBackground(int pcSlot, Actor pc)
    {
        var count = Active ? _bubbles.Count : 0;
        for (var i = 0; i < count; ++i)
            Arena.ZoneCircle(_bubbles[i].Mammet.Position, BubbleRadius, Colors.SafeFromAOE);
    }
}

sealed class D211PyracmonStates : StateMachineBuilder
{
    public D211PyracmonStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<ThousandTonzeSwing>()
            .ActivateOnEnter<PiercingGlower>()
            .ActivateOnEnter<HundredTonzeSwipe>()
            .ActivateOnEnter<HundredTonzeSwing>()
            .ActivateOnEnter<EyeOfTheBeholder>()
            .ActivateOnEnter<IronBall>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}

// 沒有錄影：場地＝碰撞地板裡放得下的最大圓（比房間小，保守側）。
[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "Nonu (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 21, NameID = 2597)]
public sealed class D211Pyracmon(WorldState ws, Actor primary) : BossModule(ws, primary, new(-68f, -104f), new ArenaBoundsCircle(19f));
