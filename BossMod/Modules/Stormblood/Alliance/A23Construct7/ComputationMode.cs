namespace BossMod.Stormblood.Alliance.A23Construct7;

// 算術題：執行減算把最大HP降到一位數，站進第 N 個圈會加 N，結算時最大HP要符合題目；本來就符合的人不進圈。
// 最大HP與加值狀態不保證同一刻更新 ⇒ 兩者相減的原始值要穩定一小段時間才採信；算不出一位數就不給提示。
sealed class ComputationMode(BossModule module) : BossComponent(module)
{
    private const float CircleRadius = 5.5f;
    private const double SettleTime = 0.5d;
    private static readonly WPos[] _circles = [new(782.5f, -137f), new(794f, -137f), new(806f, -137f), new(817.5f, -137f)];

    private int _divisor; // 0 = 沒有題目，1 = 質數
    private DateTime _activation;
    private readonly (uint Seen, DateTime Since, uint Stable)[] _base = new (uint, DateTime, uint)[PartyState.MaxAllianceSize];

    private static uint Boost(Actor actor)
    {
        foreach (ref readonly var s in actor.Statuses.AsSpan())
        {
            switch (s.ID)
            {
                case (uint)SID.HPBoost1: return 1;
                case (uint)SID.HPBoost2: return 2;
                case (uint)SID.HPBoost3: return 3;
                case (uint)SID.HPBoost4: return 4;
            }
        }
        return 0;
    }

    private bool Correct(uint hp) => _divisor == 1 ? hp is 2 or 3 or 5 or 7 or 11 or 13 : hp % (uint)_divisor == 0;

    // 位元 0 = 不進圈，位元 N = 第 N 個圈；0 = 判不出來
    private int Answers(int slot)
    {
        var hp = slot >= 0 && slot < _base.Length ? _base[slot].Stable : 0;
        if (_divisor == 0 || hp == 0)
            return 0;
        var mask = 0;
        for (var i = 0u; i <= 4u; ++i)
            if (Correct(hp + i))
                mask |= 1 << (int)i;
        return mask;
    }

    public override void Update()
    {
        if (_divisor != 0 && WorldState.CurrentTime > _activation.AddSeconds(2d))
            _divisor = 0;

        for (var i = 0; i < _base.Length; ++i)
        {
            ref var b = ref _base[i];
            if (Raid[i] is not { IsDead: false } p)
            {
                b = default;
                continue;
            }
            var max = p.HPMP.MaxHP;
            var boost = Boost(p);
            var value = max > boost && max - boost < 10 ? max - boost : 0;
            if (value != b.Seen)
            {
                b.Seen = value;
                b.Since = WorldState.CurrentTime;
            }
            else if (value != b.Stable && (WorldState.CurrentTime - b.Since).TotalSeconds >= SettleTime)
            {
                b.Stable = value;
            }
        }
    }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        var divisor = spell.Action.ID switch
        {
            (uint)AID.DivideByThree => 3,
            (uint)AID.DivideByFour => 4,
            (uint)AID.DivideByFive => 5,
            (uint)AID.Indivisible => 1,
            _ => 0
        };
        if (divisor != 0)
        {
            _divisor = divisor;
            _activation = Module.CastFinishAt(spell);
        }
    }

    public override void OnCastFinished(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID is (uint)AID.DivideByThree or (uint)AID.DivideByFour or (uint)AID.DivideByFive or (uint)AID.Indivisible)
            _divisor = 0;
    }

    private static int CurrentCircle(Actor actor)
    {
        for (var i = 0; i < 4; ++i)
            if (actor.Position.InCircle(_circles[i], CircleRadius))
                return i + 1;
        return 0;
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        var answers = Answers(slot);
        if (answers == 0)
            return;
        var stayOut = (answers & 1) != 0;
        var ok = (answers & (1 << CurrentCircle(actor))) != 0;
        hints.Add(stayOut ? Loc.T("Stay out of the number circles!") : Loc.T("Stand in the highlighted number circle!"), !ok);
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        var answers = Answers(slot);
        if (answers == 0)
            return;

        if ((answers & 1) != 0)
        {
            foreach (var c in _circles)
                hints.AddForbiddenZone(ShapeDistance.Circle(c, CircleRadius), _activation);
            return;
        }

        List<Func<WPos, float>> safe = [];
        for (var i = 0; i < 4; ++i)
            if ((answers & (2 << i)) != 0)
                safe.Add(ShapeDistance.Circle(_circles[i], CircleRadius - 1f));
        if (safe.Count != 0)
            hints.AddForbiddenZone(ShapeDistance.InvertedUnion(safe), _activation);
    }

    public override void DrawArenaBackground(int pcSlot, Actor pc)
    {
        if (_divisor == 0)
            return;
        var answers = Answers(pcSlot);
        for (var i = 0; i < 4; ++i)
        {
            if ((answers & 1) != 0)
                Arena.ZoneCircle(_circles[i], CircleRadius, Colors.AOE);
            else if ((answers & (2 << i)) != 0)
                Arena.ZoneCircle(_circles[i], CircleRadius, Colors.SafeFromAOE);
        }
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        if (_divisor != 0)
            foreach (var c in _circles)
                Arena.AddCircle(c, CircleRadius, Colors.Border);
    }
}
