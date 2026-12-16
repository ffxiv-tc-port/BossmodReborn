namespace BossMod.RealmReborn.Trial.T13Chimera;

// 本檔假設與契約（只有一場等級同步下很快打完的錄影佐證，數字是近似）：
// - 首領會被坦克拉著走；場地固定以首領出生位置為中心、半徑 30，地形交給障礙物圖。
// - 冰凍咆哮、慢版雷電咆哮、讀條的雷鳴吐息沒有錄影，形狀照同名招式與表列範圍；列舉以外的讀條交給 Components.UnclaimedCastAOEs。
public enum OID : uint
{
    Boss = 0x6A3, // R3.7
    CacophonyA = 0x8AE, // R2.0，嘈雜的噪音（無序的和聲的施放者），由 Cacophony1 召喚
    CacophonyB = 0x6A4, // R1.0，同名，由 Cacophony2 召喚；兩種出現順序不固定
}

public enum IconID : uint
{
    Cacophony = 1, // player；被點名的人會引走嘈雜的噪音
}

public enum AID : uint
{
    AutoAttack = 870, // Boss->player, no cast, single-target
    TheDragonsBreath = 1337, // Boss->self, no cast, range 6+R 120-degree cone
    TheDragonsBreathSlow = 1103, // Boss->self, 1.7s cast, range 6+R 120-degree cone
    TheRamsBreath = 1102, // Boss->self, 1.7s cast, range 6+R 120-degree cone
    TheRamsBreathInstant = 1336, // Boss->self, no cast, range 6+R 120-degree cone；三種瞬發吐息由 HeadBreath 一起標示
    TheLionsBreath = 1342, // Boss->self, no cast, range 6+R 120-degree cone；同上
    TheRamsVoice = 1104, // Boss->self, 2.7s cast, range 6+R circle
    TheRamsVoiceCharged = 1285, // Boss->self, 2.2s cast, range 50+R circle, raidwide；可打斷
    TheDragonsVoiceSlow = 1105, // Boss->self, 4.2s cast, range 8-30 donut
    ScorpionsTail = 1282, // Boss->self, 1.7s cast, range 6+R 90-degree cone
    TheRamsEye1 = 1106, // Boss->location, 2.7s cast, range 6 circle
    TheRamsEye2 = 1339, // Boss->location, 2.2s cast, range 6 circle
    TheDragonsVoice = 1338, // Boss->self, 1.7s cast, range 8-30 donut；可打斷
    Cacophony1 = 1340, // Boss->self, no cast；召喚嘈雜的噪音
    Cacophony2 = 1107, // Boss->self, no cast；同上
    ChaoticChorus = 1108, // Cacophony->self, no cast, range 6 circle
    Electrify = 1283, // Boss->self, no cast；自身強化，HeadBreath 看它給的狀態
    Freeze = 1284, // Boss->self, no cast；同上
}

public enum SID : uint
{
    Electrified = 326, // Boss->Boss；帶電：瞬發吐息改由龍頭吐（雷鳴吐息）
    Frozen = 327, // Boss->Boss；帶冰：瞬發吐息改由羊頭吐（冰寒吐息）
}

// 瞬發吐息從哪顆頭吐看首領身上的強化：沒有＝獅頭朝正前方，帶冰＝羊頭偏右 45°，帶電＝龍頭偏左 45°。
// 偏移量取自讀條版冰寒吐息的讀條方向（首領面向 -45°），龍頭照對稱取 +45°。
// 側頭的扇形以首領當下面向為準、不以「朝向目標」為準：首領沒轉正時兩者差得出被打到的人。
class HeadBreath(BossModule module) : Components.Cleave(module, (uint)AID.TheDragonsBreath, new AOEShapeCone(9.7f, 60f.Degrees()))
{
    private Angle HeadOffset()
    {
        var boss = Module.PrimaryActor;
        return boss.FindStatus((uint)SID.Frozen) != null ? -45f.Degrees() : boss.FindStatus((uint)SID.Electrified) != null ? 45f.Degrees() : default;
    }

    public override List<(Actor origin, Actor target, Angle angle)> OriginsAndTargets()
    {
        var origins = base.OriginsAndTargets();
        var offset = HeadOffset();
        if (offset != default)
            for (var i = 0; i < origins.Count; ++i)
                origins[i] = (origins[i].origin, origins[i].target, origins[i].origin.Rotation + offset);
        return origins;
    }

    // 被首領鎖定的人：避免讓偏移後的扇形掃到其他隊員（基底的同類提示假設扇形正對目標）。
    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        var offset = HeadOffset();
        if (offset == default)
        {
            base.AddAIHints(slot, actor, assignment, hints);
            return;
        }
        var origins = OriginsAndTargets();
        var halfAngle = ((AOEShapeCone)Shape).HalfAngle;
        for (var i = 0; i < origins.Count; ++i)
        {
            var (origin, target, angle) = origins[i];
            var src = origin.Position.Quantized();
            if (actor != target)
            {
                hints.AddForbiddenZone(Shape, src, angle, NextExpected);
                continue;
            }
            foreach (var a in Raid.WithoutSlot())
                if (a != actor)
                    hints.AddForbiddenZone(ShapeDistance.Cone(src, 100f, origin.AngleTo(a) - offset, halfAngle));
        }
    }
}
class TheRamsBreath(BossModule module) : Components.SimpleAOEGroups(module, [(uint)AID.TheRamsBreath, (uint)AID.TheDragonsBreathSlow], new AOEShapeCone(9.7f, 60f.Degrees()));
class TheRamsVoice(BossModule module) : Components.SimpleAOEs(module, (uint)AID.TheRamsVoice, 9.7f);
class TheRamsVoiceCharged(BossModule module) : Components.RaidwideCast(module, (uint)AID.TheRamsVoiceCharged);
// 兩招讀條都標可打斷；CastInterruptHint 一個元件只認一個招式，所以各掛一個。
class RamsVoiceInterrupt(BossModule module) : Components.CastInterruptHint(module, (uint)AID.TheRamsVoiceCharged);
class DragonsVoiceInterrupt(BossModule module) : Components.CastInterruptHint(module, (uint)AID.TheDragonsVoice);
class ScorpionsTail(BossModule module) : Components.SimpleAOEs(module, (uint)AID.ScorpionsTail, new AOEShapeCone(9.7f, 45f.Degrees()));
class TheRamsEye(BossModule module) : Components.SimpleAOEGroups(module, [(uint)AID.TheRamsEye1, (uint)AID.TheRamsEye2], 6f);
// 錄影：判定時離首領中心 9.3～16.1 碼的人中、6.3 碼以內的都沒中。
class TheDragonsVoice(BossModule module) : Components.SimpleAOEGroups(module, [(uint)AID.TheDragonsVoice, (uint)AID.TheDragonsVoiceSlow], new AOEShapeDonut(8f, 30f));

// 嘈雜的噪音出現後爆開（無序的和聲，半徑 6）：大顆約 4.7 秒、小顆約 6.7 秒；危險區跟著球的當下位置。
// 被點名的人也要離開球，所以危險區對他照畫，另外提示把球帶離隊伍。
class ChaoticChorus(BossModule module) : Components.GenericAOEs(module, (uint)AID.ChaoticChorus)
{
    private static readonly AOEShapeCircle circle = new(6f);
    private readonly List<Actor> _orbs = new(2);
    private readonly List<AOEInstance> _aoes = new(2);
    private BitMask _targets;
    private DateTime _targetsExpire;

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    public override void Update()
    {
        var aoes = CollectionsMarshal.AsSpan(_aoes);
        for (var i = 0; i < aoes.Length; ++i)
            aoes[i].Origin = _orbs[i].Position.Quantized();
        if (_targets.Any() && WorldState.CurrentTime > _targetsExpire)
            _targets.Reset();
    }

    public override void OnEventIcon(Actor actor, uint iconID, ulong targetID)
    {
        if (iconID == (uint)IconID.Cacophony && Raid.FindSlot(actor.InstanceID) is var slot && slot >= 0)
        {
            _targets.Set(slot);
            _targetsExpire = WorldState.FutureTime(10d);
        }
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        base.AddHints(slot, actor, hints);
        if (_targets[slot])
            hints.Add("Kite the orb away from the party!");
    }

    public override void OnActorCreated(Actor actor)
    {
        if (actor.OID is (uint)OID.CacophonyA or (uint)OID.CacophonyB)
        {
            _orbs.Add(actor);
            _aoes.Add(new(circle, actor.Position.Quantized(), default, WorldState.FutureTime(actor.OID == (uint)OID.CacophonyA ? 4.7d : 6.7d), actorID: actor.InstanceID));
        }
    }

    public override void OnActorDestroyed(Actor actor) => Remove(actor);

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == WatchedAction)
        {
            ++NumCasts;
            Remove(caster);
        }
    }

    private void Remove(Actor orb)
    {
        var i = _orbs.IndexOf(orb);
        if (i >= 0)
        {
            _orbs.RemoveAt(i);
            _aoes.RemoveAt(i);
            if (_orbs.Count == 0)
                _targets.Reset();
        }
    }
}

class T13ChimeraStates : StateMachineBuilder
{
    public T13ChimeraStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<HeadBreath>()
            .ActivateOnEnter<TheRamsBreath>()
            .ActivateOnEnter<TheRamsVoice>()
            .ActivateOnEnter<TheRamsVoiceCharged>()
            .ActivateOnEnter<ScorpionsTail>()
            .ActivateOnEnter<TheRamsEye>()
            .ActivateOnEnter<TheDragonsVoice>()
            .ActivateOnEnter<RamsVoiceInterrupt>()
            .ActivateOnEnter<DragonsVoiceInterrupt>()
            .ActivateOnEnter<ChaoticChorus>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}

[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 74, NameID = 2162)]
public class T13Chimera(WorldState ws, Actor primary) : BossModule(ws, primary, primary.Position, new ArenaBoundsCircle(30f, AllowObstacleMap: true))
{
    protected override void DrawEnemies(int pcSlot, Actor pc)
    {
        Arena.Actor(PrimaryActor);
        Arena.Actors(Enemies((uint)OID.CacophonyA));
        Arena.Actors(Enemies((uint)OID.CacophonyB));
    }
}
