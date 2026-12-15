namespace BossMod.Stormblood.Alliance.A33ThunderGod;

// 同一點的圓與環各自讀條、先後不固定，讀條也可能被中斷 ⇒ 每一發跟著自己的讀條出現與消失，同一點只顯示先到的那一發。
class HallowedBolt(BossModule module) : Components.GenericAOEs(module)
{
    private static readonly AOEShapeCircle _circle = new(15f);
    private static readonly AOEShapeDonut _donut = new(15f, 30f);
    private readonly List<(ulong Caster, AOEInstance AOE)> _casts = [];
    private readonly List<AOEInstance> _shown = [];

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_shown);

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        AOEShape? shape = spell.Action.ID switch
        {
            (uint)AID.HallowedBolt1 => _circle,
            (uint)AID.HallowedBolt2 => _donut,
            _ => null
        };
        if (shape != null)
        {
            _casts.Add((caster.InstanceID, new(shape, spell.LocXZ, default, Module.CastFinishAt(spell))));
            Refresh();
        }
    }

    public override void OnCastFinished(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID is (uint)AID.HallowedBolt1 or (uint)AID.HallowedBolt2)
        {
            var id = caster.InstanceID;
            _casts.RemoveAll(c => c.Caster == id);
            Refresh();
        }
    }

    private void Refresh()
    {
        _shown.Clear();
        var count = _casts.Count;
        for (var i = 0; i < count; ++i)
        {
            var aoe = _casts[i].AOE;
            var first = true;
            for (var j = 0; j < count; ++j)
            {
                var other = _casts[j].AOE;
                if (j != i && other.Origin.AlmostEqual(aoe.Origin, 1f) && (other.Activation < aoe.Activation || other.Activation == aoe.Activation && j < i))
                {
                    first = false;
                    break;
                }
            }
            if (first)
                _shown.Add(aoe);
        }
    }
}

// 雷神式聖劍技：只有首領本體讀條（單體），判定在讀條結束後由 Helper 無讀條放出 ⇒ 依讀條 AID 從讀條開始就畫。
//   14153／14154：隔一座的三座平台各一發 15 圓（兩種 AID 各對應固定的三座，不看首領面向）；
//   14159：中央 26 圓；14160：中央 20～40 環；
//   14156／14157：從首領面向兩側的平台起、每 3 秒一座共三座的 16 圓（14156 往角度增加方向、14157 往減少方向）。
sealed class HolySword(BossModule module) : Components.GenericAOEs(module)
{
    private static readonly WPos center = new(-600f, -600f);
    private static readonly AOEShapeCircle bolt = new(15f), ruination = new(16f), northswain = new(26f);
    private static readonly AOEShapeDonut judgment = new(20f, 40f);
    private readonly List<(uint AID, AOEInstance AOE)> _aoes = new(3);
    private AOEInstance[] _shown = [];

    private static WPos Platform(float deg) => center + 25f * deg.Degrees().ToDirection();

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor)
    {
        var count = _aoes.Count;
        if (_shown.Length != count)
            _shown = new AOEInstance[count];
        var earliest = DateTime.MaxValue;
        for (var i = 0; i < count; ++i)
            if (_aoes[i].AOE.Activation < earliest)
                earliest = _aoes[i].AOE.Activation;
        for (var i = 0; i < count; ++i)
        {
            var aoe = _aoes[i].AOE;
            // 依序落下的那串只把最近一發畫成危險色；後面的仍照實際生效時間交給 AI。
            aoe.Color = aoe.Activation <= earliest.AddSeconds(1d) ? Colors.Danger : default;
            _shown[i] = aoe;
        }
        return _shown;
    }

    private void Add(uint aid, AOEShape shape, WPos origin, DateTime activation) => _aoes.Add((aid, new(shape, origin, default, activation)));

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        switch (spell.Action.ID)
        {
            case (uint)AID.TGHolySword1:
            case (uint)AID.TGHolySword2:
                var sign = spell.Action.ID == (uint)AID.TGHolySword1 ? 1f : -1f;
                Add((uint)AID.HallowedBoltAOE2, bolt, Platform(30f * sign), Module.CastFinishAt(spell, 1d));
                Add((uint)AID.HallowedBoltAOE2, bolt, Platform(-90f * sign), Module.CastFinishAt(spell, 1.65d));
                Add((uint)AID.HallowedBoltAOE2, bolt, Platform(150f * sign), Module.CastFinishAt(spell, 2d));
                break;
            case (uint)AID.TGHolySword5:
                Add((uint)AID.NorthswainsStrike, northswain, center, Module.CastFinishAt(spell, 0.1d));
                break;
            case (uint)AID.TGHolySword6:
                Add((uint)AID.JudgmentBlade, judgment, center, Module.CastFinishAt(spell, 0.3d));
                break;
            case (uint)AID.TGHolySword3:
            case (uint)AID.TGHolySword4:
                var step = spell.Action.ID == (uint)AID.TGHolySword3 ? 60f : -60f;
                var start = spell.Rotation.Deg - step * 0.5f;
                for (var i = 0; i < 3; ++i)
                    Add((uint)AID.DivineRuination1, ruination, Platform(start + step * i), Module.CastFinishAt(spell, 0.9d + 3.1d * i));
                break;
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        var id = spell.Action.ID;
        if (id is not ((uint)AID.HallowedBoltAOE2 or (uint)AID.NorthswainsStrike or (uint)AID.JudgmentBlade or (uint)AID.DivineRuination1))
            return;
        var pos = caster.Position;
        var best = -1;
        var bestDistSq = 9f;
        var count = _aoes.Count;
        for (var i = 0; i < count; ++i)
        {
            var (aid, aoe) = _aoes[i];
            var d = (aoe.Origin - pos).LengthSq();
            if (aid == id && d < bestDistSq)
            {
                best = i;
                bestDistSq = d;
            }
        }
        if (best >= 0)
            _aoes.RemoveAt(best);
        else if (id == (uint)AID.DivineRuination1)
            _aoes.RemoveAll(a => a.AID == id); // 落點對不上推算＝規則不成立，整串撤掉，不留錯的危險區
    }

    public override void Update()
    {
        // 判定事件沒來（讀條被打斷等）時不讓範圍一直留著。
        var limit = WorldState.FutureTime(-2d);
        _aoes.RemoveAll(a => a.AOE.Activation < limit);
    }
}

// 劍鬥技場（瞬發）把場地換成一整片圓形競技場（玩家約 1 秒後被抬上去）；平衡崩壞第二段判定後回到花形平台。
sealed class ColosseumArena(BossModule module) : BossComponent(module)
{
    private static readonly ArenaBoundsCircle colosseum = new(34.5f);

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.Colosseum)
            Arena.Bounds = colosseum;
        else if (spell.Action.ID == (uint)AID.BalanceAsunder2)
            Arena.Bounds = A33ThunderGod.DefaultArena;
    }
}

// 平衡崩壞：首領瞬發第一段，約 10 秒後 Helper 放全場傷害。
sealed class BalanceAsunder(BossModule module) : Components.RaidwideInstant(module, (uint)AID.BalanceAsunder2, 10.1d)
{
    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.BalanceAsunder1)
            Activation = WorldState.FutureTime(Delay);
        base.OnEventCast(caster, spell);
    }
}

// 冥界恐叫打：先在目標腳下讀條一發 6 圓，之後無讀條追同一人再打三發（每發約 5 碼、0.8 秒）。
// 追誰以頭上標記（197）為準：只在被點名的人裡挑離讀條點最近的，不會被剛好站旁邊的隊友搶走。
sealed class CrushWeapon(BossModule module) : Components.StandardChasingAOEs(module, 6f, (uint)AID.CrushWeapon2, (uint)AID.CrushWeapon3, 5f, 0.8f, 4, true)
{
    private BitMask _marked;

    public override void OnEventIcon(Actor actor, uint iconID, ulong targetID)
    {
        base.OnEventIcon(actor, iconID, targetID);
        if (iconID == (uint)IconID.Nox && Raid.FindSlot(actor.InstanceID) is var slot && slot >= 0)
        {
            _marked.Set(slot);
            ExcludedTargets = ~_marked;
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        base.OnEventCast(caster, spell);
        if (Chasers.Count == 0 && spell.Action.ID is (uint)AID.CrushWeapon2 or (uint)AID.CrushWeapon3)
            _marked = default;
    }
}
sealed class HallowedBoltStack(BossModule module) : Components.StackWithIcon(module, (uint)IconID.Icon62, (uint)AID.HallowedBolt5, 6f, 5.1d, 4);
sealed class CleansingStrike(BossModule module) : Components.RaidwideCast(module, (uint)AID.CleansingStrike, "Raidwide (1 HP + Doom - heal to full!)");
sealed class Burst(BossModule module) : Components.RaidwideCast(module, (uint)AID.Burst);
sealed class EphemeralDivineRuination(BossModule module) : Components.BaitAwayTethers(module, new AOEShapeRect(70f, 3f), (uint)TetherID.Tether50, (uint)AID.DivineRuination3, (uint)OID.EphemeralKnight, 5.1d);
sealed class Adds(BossModule module) : Components.AddsMulti(module, [(uint)OID.EphemeralKnight, (uint)OID.Icewolf], 1);

sealed class Shadowblade(BossModule module) : Components.SpreadFromIcon(module, (uint)IconID.Icon170, (uint)AID.Shadowblade2, 5f, 8.2d)
{
    // 留在腳下的黑球最後會脹到半徑 12，兩顆相疊＝全員流血 ⇒ 點名期間先把最終大小描出來。
    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        base.DrawArenaForeground(pcSlot, pc);
        var count = Spreads.Count;
        for (var i = 0; i < count; ++i)
            Arena.AddCircle(Spreads[i].Target.Position, ShadowbladePuddles.MaxRadius);
    }
}

// 黑球落下約 4 秒後開始脹大，每次擴張（無讀條、不命中人）放一次 Shadowblade3，第 12 次到最大。
sealed class ShadowbladePuddles(BossModule module) : Components.GenericAOEs(module)
{
    public const float MaxRadius = 12f;
    private readonly List<(WPos Origin, int Ticks, DateTime Expire)> _puddles = [];
    private readonly List<AOEInstance> _aoes = [];

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor)
    {
        _aoes.Clear();
        var count = _puddles.Count;
        for (var i = 0; i < count; ++i)
        {
            var p = _puddles[i];
            _aoes.Add(new(new AOEShapeCircle(Math.Clamp(p.Ticks + 1f, 1f, MaxRadius)), p.Origin));
        }
        return CollectionsMarshal.AsSpan(_aoes);
    }

    public override void Update()
    {
        var now = WorldState.CurrentTime;
        _puddles.RemoveAll(p => p.Expire <= now);
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        switch (spell.Action.ID)
        {
            case (uint)AID.Shadowblade2:
                _puddles.Add((caster.Position, 0, WorldState.FutureTime(21d)));
                break;
            case (uint)AID.Shadowblade3:
                var index = Find(caster.Position);
                if (index >= 0)
                {
                    var p = _puddles[index];
                    _puddles[index] = (p.Origin, p.Ticks + 1, p.Expire);
                }
                break;
        }
    }

    public override void OnActorEAnim(Actor actor, uint state)
    {
        if (actor.OID == (uint)OID.Actor1eaa54 && state == 0x00040008u && Find(actor.Position) is var index && index >= 0)
            _puddles.RemoveAt(index);
    }

    private int Find(WPos position) => _puddles.FindIndex(p => p.Origin.AlmostEqual(position, 2f));
}

// 四下輕擊先落在每隊一名坦克身上，約 4 秒後同一人再吃一發死刑 ⇒ 以輕擊的對象預告死刑。
sealed class CrushHelm(BossModule module) : BossComponent(module)
{
    private BitMask _targets;
    private DateTime _activation;

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.CrushHelm1)
        {
            _targets = default;
            _activation = Module.CastFinishAt(spell, 1.2d);
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.CrushHelm2)
        {
            if (Raid.FindSlot(spell.MainTargetID) is var slot && slot >= 0)
                _targets.Set(slot);
        }
        else if (spell.Action.ID == (uint)AID.CrushHelm3)
        {
            _targets = default;
            _activation = default;
        }
    }

    public override void Update()
    {
        if (_activation != default && _activation < WorldState.FutureTime(-2d))
        {
            _targets = default;
            _activation = default;
        }
    }

    public override void AddGlobalHints(GlobalHints hints)
    {
        if (_activation != default)
            hints.Add(Loc.T("Tankbusters"));
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (_activation != default && _targets[slot])
            hints.Add(Loc.T("Tankbuster on you!"), false);
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (_activation != default && _targets != default)
            hints.AddPredictedDamage(_targets, _activation, AIHints.PredictedDamageType.Tankbuster);
    }
}

// 每隊一條線、連續四發，挨過一發就有物理易傷 ⇒ 帶易傷者要讓別人接走。
// 看不出哪條線屬於自己這隊，只提示線上的人；不叫其他人去搶線，也不給 AI 移動。
sealed class CrushArmor(BossModule module) : Components.InterceptTetherStatus(module, (uint)AID.CrushArmor2, (uint)TetherID.Tether84, (uint)SID.PhysicalVulnerabilityUp2)
{
    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        var count = Tethers.Count;
        for (var i = 0; i < count; ++i)
        {
            if (Tethers[i].Player == actor)
            {
                hints.Add(actor.FindStatus((uint)SID.PhysicalVulnerabilityUp2) != null ? Loc.T("Pass the tether!") : Loc.T("Tankbuster on you (tether)"));
                return;
            }
        }
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints) { }
}

// 冰面判定後留在地上，直到冰狼全倒；六座平台各留中央半徑 5 的落腳處。
sealed class CrushAccessory(BossModule module) : Components.GenericAOEs(module, warningText: "Get off the ice!")
{
    private static readonly AOEShapeDonut _shape = new(5f, 20f);
    private readonly List<AOEInstance> _aoes = new(6);

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.CrushAccessory2)
            _aoes.Add(new(_shape, spell.LocXZ, default, Module.CastFinishAt(spell)));
    }

    public override void OnActorEAnim(Actor actor, uint state)
    {
        if (state == 0x00040008u && actor.OID == (uint)OID.ArenaCollision && actor.Position.AlmostEqual(Arena.Center, 1f))
            _aoes.Clear();
    }

    public override void OnActorDeath(Actor actor)
    {
        if (actor.OID == (uint)OID.Icewolf && Module.Enemies((uint)OID.Icewolf).TrueForAll(w => w.IsDead))
            _aoes.Clear();
    }

    public override void Update()
    {
        // 冰狼約 24 秒後自爆；沒收到清除訊號也不能讓冰面一直留著。
        var limit = WorldState.FutureTime(-40d);
        _aoes.RemoveAll(a => a.Activation < limit);
    }
}

// 六座塔在讀條開始時同時出現，各要至少 3 人；讀條本身也是全體傷害。
sealed class Duskblade(BossModule module) : AllianceTowers(module, (uint)AID.Duskblade)
{
    private static readonly WPos[] _positions = [new(-609f, -584.4f), new(-591f, -584.4f), new(-582f, -600f), new(-618f, -600f), new(-591f, -615.6f), new(-609f, -615.6f)];

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID != WatchedAction)
            return;
        Towers.Clear();
        var activation = Module.CastFinishAt(spell);
        for (var i = 0; i < 6; ++i)
            Towers.Add(new(_positions[i], 3f, 3, PartyState.MaxAllianceSize, activation: activation));
    }

    public override void OnCastFinished(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == WatchedAction)
            Towers.Clear();
    }

    public override void AddGlobalHints(GlobalHints hints)
    {
        if (Towers.Count != 0)
            hints.Add(Loc.T("Raidwide"));
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        base.AddAIHints(slot, actor, assignment, hints);
        if (Towers.Count != 0)
            hints.AddPredictedDamage(Raid.WithSlot().Mask(), Towers.Ref(0).Activation, AIHints.PredictedDamageType.Raidwide, WatchedAction);
    }
}

[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "The Combat Reborn Team (LTS)", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 636, NameID = 7899)] //7917
public class A33ThunderGod(WorldState ws, Actor primary) : BossModule(ws, primary, new(-600, -600), DefaultArena)
{
    public static readonly ArenaBoundsComplex DefaultArena = new([new Circle(new(-612.5f, -578.4f), 10), new Circle(new(-587.5f, -578.4f), 10), new Circle(new(-575, -600), 10), new Circle(new(-587.5f, -621.5f), 10), new Circle(new(-612.5f, -621.5f), 10), new Circle(new(-625, -600), 10), new Donut(new(-600, -600), 20, 27)]);
}
