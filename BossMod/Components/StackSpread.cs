namespace BossMod.Components;

// generic 'stack/spread' mechanic has some players that have to spread away from raid, some other players that other players need to stack with
// there are various variants (e.g. everyone should spread, or everyone should stack in one or more groups, or some combination of that)
public abstract class GenericStackSpread(BossModule module, bool alwaysShowSpreads = false, bool raidwideOnResolve = true, bool includeDeadTargets = false) : BossComponent(module)
{
    public struct Stack(Actor target, float radius, int minSize = 2, int maxSize = int.MaxValue, DateTime activation = default, BitMask forbiddenPlayers = default)
    {
        public Actor Target = target;
        public float Radius = radius;
        public int MinSize = minSize;
        public int MaxSize = maxSize;
        public DateTime Activation = activation;
        public BitMask ForbiddenPlayers = forbiddenPlayers; // raid members that aren't allowed to participate in the stack

        public readonly int NumInside(BossModule module)
        {
            var count = 0;
            var party = module.Raid.WithSlot();
            var len = party.Length;
            for (var i = 0; i < len; ++i)
            {
                var indexActor = party[i];
                if (!ForbiddenPlayers[indexActor.Item1] && indexActor.Item2.Position.InCircle(Target.Position.Quantized(), Radius))
                {
                    ++count;
                }
            }
            return count;
        }
        public readonly bool CorrectAmountInside(BossModule module) => NumInside(module) is var count && count >= MinSize && count <= MaxSize;
        public readonly bool InsufficientAmountInside(BossModule module) => NumInside(module) is var count && count < MaxSize;
        public readonly bool TooManyInside(BossModule module) => NumInside(module) is var count && count > MaxSize;
        public readonly bool IsInside(WPos pos) => pos.InCircle(Target.Position.Quantized(), Radius);
        public readonly bool IsInside(Actor actor) => IsInside(actor.Position);
    }

    public struct Spread(Actor target, float radius, DateTime activation = default)
    {
        public Actor Target = target;
        public float Radius = radius;
        public DateTime Activation = activation;
    }

    public readonly bool AlwaysShowSpreads = alwaysShowSpreads; // if false, we only shown own spread radius for spread targets - this reduces visual clutter
    public readonly bool RaidwideOnResolve = raidwideOnResolve; // if true, assume even if mechanic is correctly resolved everyone will still take damage
    public readonly bool IncludeDeadTargets = includeDeadTargets; // if false, stacks & spreads with dead targets are ignored
    public int ExtraAISpreadThreshold = 1;

    public const float AllySpreadLeadMinSpeed = 1f; // 低於這個速度當成站著：畫圓、不交詠唱讓位（與舊版相同）
    public const float AllySpreadLeadMaxSeconds = 1.5f, AllySpreadLeadSettleSeconds = 1f;

    /// <summary>
    /// 移動中的別人身上的分散圈：從當下位置沿速度往前伸 min(1.5 秒, 距判定−1 秒) 的膠囊，後方不加大；
    /// 判定前 1 秒起退回當下位置的圓，判定瞬間的口徑與舊版相同。純函式，離線探針直接呼叫。
    /// </summary>
    public static Func<WPos, float> AllySpreadLeadZone(WPos center, WDir velocity, float radius, double secondsToActivation)
    {
        var lead = Math.Clamp((float)secondsToActivation - AllySpreadLeadSettleSeconds, 0f, AllySpreadLeadMaxSeconds);
        var speed = velocity.Length();
        if (!(lead > 0f) || speed < AllySpreadLeadMinSpeed)
            return ShapeDistance.Circle(center, radius);
        return ShapeDistance.Capsule(center, velocity / speed, speed * lead, radius);
    }
    private static readonly AI.AIConfig _aiConfig = Service.Config.Get<AI.AIConfig>();
    public readonly List<Stack> Stacks = [];
    public List<Spread> Spreads = [];
    public const string StackHint = "Stack!";

    // 傷害預告帶的來源技能（給 DamageSeverityTable 查危險度）；0＝不知道
    protected virtual uint PredictedSpreadSource => 0u;
    protected virtual uint PredictedStackSource => 0u;

    /// <summary>非分攤目標的玩家要不要被提示「進這個分攤圈」。回 false 只拿掉這一條提示（其餘提示與傷害預告照舊）；預設一律要。</summary>
    protected virtual bool ShouldJoinStack(int slot, Actor actor, in Stack stack) => true;

    public bool Active => Stacks.Count + Spreads.Count > 0;
    public List<Stack> ActiveStacks
    {
        get
        {
            if (IncludeDeadTargets)
                return Stacks;
            else
            {
                var count = Stacks.Count;
                var activeStacks = new List<Stack>(count);
                for (var i = 0; i < count; ++i)
                {
                    var stack = Stacks[i];
                    if (!stack.Target.IsDead)
                        activeStacks.Add(stack);
                }
                return activeStacks;
            }
        }
    }

    public List<Spread> ActiveSpreads
    {
        get
        {
            if (IncludeDeadTargets)
                return Spreads;
            else
            {
                var count = Spreads.Count;
                var activeSpreads = new List<Spread>(count);
                for (var i = 0; i < count; ++i)
                {
                    var spread = Spreads[i];
                    if (!spread.Target.IsDead)
                        activeSpreads.Add(spread);
                }
                return activeSpreads;
            }
        }
    }

    public bool IsStackTarget(Actor? actor)
    {
        var count = Stacks.Count;
        for (var i = 0; i < count; ++i)
        {
            if (Stacks[i].Target == actor)
                return true;
        }
        return false;
    }

    public bool IsSpreadTarget(Actor? actor)
    {
        var count = Spreads.Count;
        for (var i = 0; i < count; ++i)
        {
            if (Spreads[i].Target == actor)
                return true;
        }
        return false;
    }

    // 每幀路徑不用 LINQ／ActiveStacks／ActiveSpreads（那兩個每次讀都新配一份清單）：直接走 Stacks／Spreads 並以 Counts 過濾，順序與原式相同
    private bool Counts(in Stack s) => IncludeDeadTargets || !s.Target.IsDead;
    private bool Counts(in Spread s) => IncludeDeadTargets || !s.Target.IsDead;

    private int IndexOfSpread(Actor actor)
    {
        var count = Spreads.Count;
        for (var i = 0; i < count; ++i)
        {
            if (Spreads[i].Target == actor)
                return i;
        }
        return -1;
    }

    private int IndexOfStack(Actor actor)
    {
        var count = Stacks.Count;
        for (var i = 0; i < count; ++i)
        {
            if (Stacks[i].Target == actor)
                return i;
        }
        return -1;
    }

    private bool IsActiveSpreadTarget(Actor actor)
    {
        var count = Spreads.Count;
        for (var i = 0; i < count; ++i)
        {
            var s = Spreads[i];
            if (Counts(s) && s.Target == actor)
                return true;
        }
        return false;
    }

    // 24 人團隊任務的判準＝另外兩個小隊的格位（8～23）有人；不看 ContentType，它把 8 人零式也算進去
    private bool HasAllianceMembers()
    {
        var members = Raid.Members;
        for (var i = PartyState.MaxPartySize; i < PartyState.MaxAllianceSize; ++i)
        {
            if (members[i].IsValid())
                return true;
        }
        return false;
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (IndexOfSpread(actor) is var iSpread && iSpread >= 0)
        {
            hints.Add(Loc.T("Spread!"), Raid.WithoutSlot().InRadiusExcluding(actor, Spreads[iSpread].Radius).Any());
        }
        else if (IndexOfStack(actor) is var iStack && iStack >= 0)
        {
            var stack = Stacks[iStack];
            var numStacked = 1; // always stacked with self
            var stackedWithOtherStackOrAvoid = false;
            foreach (var (j, other) in Raid.WithSlot().InRadiusExcluding(actor, stack.Radius))
            {
                ++numStacked;
                stackedWithOtherStackOrAvoid |= stack.ForbiddenPlayers[j] || IsStackTarget(other);
            }
            hints.Add(Loc.T(StackHint), stackedWithOtherStackOrAvoid || numStacked < stack.MinSize || numStacked > stack.MaxSize);
        }
        else
        {
            var numParticipatingStacks = 0;
            var numUnsatisfiedStacks = 0;
            var count = Stacks.Count;
            for (var i = 0; i < count; ++i)
            {
                var s = Stacks[i];
                if (!Counts(s) || s.ForbiddenPlayers[slot])
                    continue;
                if (actor.Position.InCircle(s.Target.Position.Quantized(), s.Radius))
                    ++numParticipatingStacks;
                else if (Raid.WithoutSlot().InRadiusExcluding(s.Target, s.Radius).Count() + 1 < s.MinSize)
                    ++numUnsatisfiedStacks;
            }

            if (numParticipatingStacks > 1)
                hints.Add(Loc.T(StackHint));
            else if (numParticipatingStacks == 1)
                hints.Add(Loc.T(StackHint), false);
            else if (numUnsatisfiedStacks > 0)
                hints.Add(Loc.T(StackHint));
            // else: don't show anything, all potential stacks are already satisfied without a player
            //hints.Add(Loc.T("Stack!"), ActiveStacks.Count(s => !s.ForbiddenPlayers[slot] && actor.Position.InCircle(s.Target.Position, s.Radius)) != 1);
        }

        var inSpread = false;
        var countSp = Spreads.Count;
        for (var i = 0; i < countSp; ++i)
        {
            var s = Spreads[i];
            if (Counts(s) && s.Target != actor && actor.Position.InCircle(s.Target.Position.Quantized(), s.Radius))
            {
                inSpread = true;
                break;
            }
        }
        if (inSpread)
        {
            hints.Add(Loc.T("GTFO from spreads!"));
        }
        else
        {
            var countSt = Stacks.Count;
            for (var i = 0; i < countSt; ++i)
            {
                var s = Stacks[i];
                if (Counts(s) && s.Target != actor && s.ForbiddenPlayers[slot] && actor.Position.InCircle(s.Target.Position.Quantized(), s.Radius))
                {
                    hints.Add(Loc.T("GTFO from forbidden stacks!"));
                    break;
                }
            }
        }
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        // forbid standing next to spread markers
        // TODO: think how to improve this, current implementation works, but isn't particularly good - e.g. nearby players tend to move to same spot, turn around, etc.
        // ideally we should provide per-mechanic spread spots, but for simple cases we should try to let melee spread close and healers/rdd spread far from main target...
        var countSp = Spreads.Count;
        var otherSpreadExtra = countSp != 0 && _aiConfig.AllianceNoExtraOtherSpread && HasAllianceMembers() ? 0 : ExtraAISpreadThreshold;
        var velocities = _aiConfig.AllySpreadLead ? hints.Velocities : null;
        var now = WorldState.CurrentTime;
        for (var i = 0; i < countSp; ++i)
        {
            var spreadFrom = Spreads[i];
            if (Counts(spreadFrom) && spreadFrom.Target != actor)
            {
                var center = spreadFrom.Target.Position.Quantized();
                var radius = spreadFrom.Radius + otherSpreadExtra;
                if (velocities != null && velocities.TryGetVelocity(spreadFrom.Target.InstanceID, now, out var v) && v.LengthSq() >= AllySpreadLeadMinSpeed * AllySpreadLeadMinSpeed)
                {
                    hints.AllySpreadApproaches.Add(new(center, v, radius, spreadFrom.Activation));
                    hints.AddForbiddenZone(AllySpreadLeadZone(center, v, radius, (spreadFrom.Activation - now).TotalSeconds), spreadFrom.Activation);
                }
                else
                    hints.AddForbiddenZone(ShapeDistance.Circle(center, radius), spreadFrom.Activation);
            }
        }
        for (var i = 0; i < countSp; ++i)
        {
            var spreadFrom = Spreads[i];
            if (Counts(spreadFrom) && spreadFrom.Target == actor)
                foreach (var x in Raid.WithoutSlot())
                    if (!IsActiveSpreadTarget(x))
                        hints.AddForbiddenZone(ShapeDistance.Circle(x.Position.Quantized(), spreadFrom.Radius + ExtraAISpreadThreshold), spreadFrom.Activation);
        }
        var countSt = Stacks.Count;
        for (var i = 0; i < countSt; ++i)
        {
            var s = Stacks[i];
            // 外面的人只在已滿（>= 上限）時擋；未滿時下面會叫他加入，兩支同時成立＝全場沒有安全格（例：最少 7、最多不限）。
            if (Counts(s) && s.Target != actor && (s.ForbiddenPlayers[slot] || !s.IsInside(actor) && s.NumInside(Module) >= s.MaxSize || s.IsInside(actor) && s.TooManyInside(Module)))
                hints.AddForbiddenZone(ShapeDistance.Circle(s.Target.Position.Quantized(), s.Radius), s.Activation);
        }

        if (IndexOfStack(actor) is var iActorStack && iActorStack >= 0)
        {
            var actorStack = Stacks[iActorStack];
            // forbid standing next to other stack markers or overlapping them
            for (var i = 0; i < countSt; ++i)
            {
                var stackWith = Stacks[i];
                if (Counts(stackWith) && stackWith.Target != actor)
                    hints.AddForbiddenZone(ShapeDistance.Circle(stackWith.Target.Position.Quantized(), stackWith.Radius * 2), stackWith.Activation);
            }
            // if player got stackmarker and is playing with NPCs, go to a NPC to stack with them since they will likely not come to you
            if (Raid.WithoutSlot().Any(x => x.Type == ActorType.Buddy))
            {
                var forbidden = new List<Func<WPos, float>>();
                for (var i = 0; i < countSt; ++i)
                {
                    var stackWith = Stacks[i];
                    if (Counts(stackWith) && stackWith.Target == actor)
                        forbidden.Add(ShapeDistance.InvertedCircle(Raid.WithoutSlot().FirstOrDefault(x => !x.IsDead && !IsSpreadTarget(x) && !IsStackTarget(x))!.Position, actorStack.Radius * 0.33f));
                }
                if (forbidden.Count > 0)
                    hints.AddForbiddenZone(ShapeDistance.Intersection(forbidden), actorStack.Activation);
            }
        }
        else if (!IsSpreadTarget(actor) && !IsStackTarget(actor))
        {
            List<Func<WPos, float>>? forbidden = null;
            var firstActive = -1;
            for (var i = 0; i < countSt; ++i)
            {
                var x = Stacks[i];
                if (!Counts(x))
                    continue;
                if (firstActive < 0)
                    firstActive = i;
                if (!x.ForbiddenPlayers[slot] && (x.IsInside(actor) && !x.TooManyInside(Module) || !x.IsInside(actor) && x.InsufficientAmountInside(Module)) && ShouldJoinStack(slot, actor, x))
                    (forbidden ??= []).Add(ShapeDistance.InvertedCircle(x.Target.Position.Quantized(), x.Radius - 0.25f));
            }
            if (forbidden != null)
                hints.AddForbiddenZone(ShapeDistance.Intersection(forbidden), Stacks[firstActive].Activation);
        }

        if (RaidwideOnResolve)
        {
            var firstActivation = DateTime.MaxValue;

            BitMask spreadMask = default;
            for (var i = 0; i < countSp; ++i)
            {
                var s = Spreads[i];
                if (!Counts(s))
                    continue;
                spreadMask.Set(Raid.FindSlot(s.Target.InstanceID));
                firstActivation = firstActivation < s.Activation ? firstActivation : s.Activation;
            }
            if (spreadMask != default)
            {
                hints.AddPredictedDamage(spreadMask, firstActivation, AIHints.PredictedDamageType.Raidwide, PredictedSpreadSource, spread: true);
            }

            BitMask stackMask = default;
            BitMask mask = default;
            mask.Raw = 0xFFFFFFFFFFFFFFFF;
            var anyStack = false;
            for (var i = 0; i < countSt; ++i)
            {
                var s = Stacks[i];
                if (!Counts(s))
                    continue;
                anyStack = true;
                stackMask |= mask & ~s.ForbiddenPlayers; // assume everyone will take damage except forbidden players (so-so assumption really...)
                firstActivation = firstActivation < s.Activation ? firstActivation : s.Activation;
            }
            if (anyStack && stackMask != mask)
            {
                hints.AddPredictedDamage(stackMask, firstActivation, AIHints.PredictedDamageType.Shared, PredictedStackSource);
            }
        }
    }

    public override PlayerPriority CalcPriority(int pcSlot, Actor pc, int playerSlot, Actor player, ref uint customColor)
    {
        var shouldSpread = IsSpreadTarget(player);
        var shouldStack = IsStackTarget(player);
        var shouldAvoid = false;
        if (!shouldSpread && !shouldStack)
        {
            var count = Stacks.Count;
            for (var i = 0; i < count; ++i)
            {
                var s = Stacks[i];
                if (Counts(s) && s.ForbiddenPlayers[playerSlot])
                {
                    shouldAvoid = true;
                    break;
                }
            }
        }
        if (shouldAvoid)
            customColor = Colors.Vulnerable;
        return shouldAvoid || shouldSpread ? PlayerPriority.Danger
            : shouldStack ? PlayerPriority.Interesting
            : Active ? PlayerPriority.Normal : PlayerPriority.Irrelevant;
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        void DrawCircle(WPos position, float radius, uint color = 0) => Arena.AddCircle(position, radius, color);
        if (!AlwaysShowSpreads && IndexOfSpread(pc) is var iSpread && iSpread >= 0)
        {
            // Draw only own circle if spreading; no one should be inside.
            DrawCircle(pc.Position.Quantized(), Spreads[iSpread].Radius);
        }
        else
        {
            var count = Stacks.Count;
            // Handle safe stack circles
            for (var i = 0; i < count; ++i)
            {
                var x = Stacks[i];
                if (Counts(x) && (x.Target == pc || !x.ForbiddenPlayers[pcSlot]
                    && !IsSpreadTarget(pc) && !IsStackTarget(pc) && (x.IsInside(pc)
                    && !x.TooManyInside(Module) || !x.IsInside(pc) && x.InsufficientAmountInside(Module))))
                    DrawCircle(x.Target.Position.Quantized(), x.Radius, Colors.Safe);
            }

            // Handle dangerous stack circles
            for (var i = 0; i < count; ++i)
            {
                var x = Stacks[i];
                if (Counts(x) && x.Target != pc && (IsStackTarget(pc) || x.ForbiddenPlayers[pcSlot] || IsSpreadTarget(pc) ||
                    !x.IsInside(pc) && x.NumInside(Module) >= x.MaxSize ||
                    x.IsInside(pc) && x.TooManyInside(Module)))
                    DrawCircle(x.Target.Position.Quantized(), x.Radius);
            }

            // Handle spread circles
            var countSp = Spreads.Count;
            for (var i = 0; i < countSp; ++i)
            {
                var s = Spreads[i];
                if (Counts(s))
                    DrawCircle(s.Target.Position.Quantized(), s.Radius);
            }
        }
    }
}

// stack/spread with same properties for all stacks and all spreads (most common variant)
public abstract class UniformStackSpread(BossModule module, float stackRadius, float spreadRadius, int minStackSize = 2, int maxStackSize = int.MaxValue, bool alwaysShowSpreads = false, bool raidwideOnResolve = true, bool includeDeadTargets = false)
    : GenericStackSpread(module, alwaysShowSpreads, raidwideOnResolve, includeDeadTargets)
{
    public float StackRadius = stackRadius;
    public float SpreadRadius = spreadRadius;
    public int MinStackSize = minStackSize;
    public int MaxStackSize = maxStackSize;

    public void AddStack(Actor target, DateTime activation = default, BitMask forbiddenPlayers = default) => Stacks.Add(new(target, StackRadius, MinStackSize, MaxStackSize, activation, forbiddenPlayers));
    public void AddStacks(IEnumerable<Actor> targets, DateTime activation = default) => Stacks.AddRange(targets.Select(target => new Stack(target, StackRadius, MinStackSize, MaxStackSize, activation)));
    public void AddSpread(Actor target, DateTime activation = default) => Spreads.Add(new(target, SpreadRadius, activation));
    public void AddSpreads(IEnumerable<Actor> targets, DateTime activation = default) => Spreads.AddRange(targets.Select(target => new Spread(target, SpreadRadius, activation)));
}

// spread/stack mechanic that selects targets by casts
public class CastStackSpread(BossModule module, uint stackAID, uint spreadAID, float stackRadius, float spreadRadius, int minStackSize = 2, int maxStackSize = int.MaxValue, bool alwaysShowSpreads = false)
    : UniformStackSpread(module, stackRadius, spreadRadius, minStackSize, maxStackSize, alwaysShowSpreads)
{
    public readonly uint StackAction = stackAID;
    public readonly uint SpreadAction = spreadAID;
    public int NumFinishedStacks;
    public int NumFinishedSpreads;
    protected override uint PredictedSpreadSource => SpreadAction;
    protected override uint PredictedStackSource => StackAction;

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        var id = spell.Action.ID;
        if (id == StackAction && WorldState.Actors.Find(spell.TargetID) is Actor stackTarget)
        {
            AddStack(stackTarget, Module.CastFinishAt(spell));
        }
        else if (id == SpreadAction && WorldState.Actors.Find(spell.TargetID) is Actor spreadTarget)
        {
            AddSpread(spreadTarget, Module.CastFinishAt(spell));
        }
    }

    public override void OnCastFinished(Actor caster, ActorCastInfo spell)
    {
        var aid = spell.Action.ID;
        if (aid == StackAction)
        {
            var count = Stacks.Count;
            var id = spell.TargetID;
            var stacks = CollectionsMarshal.AsSpan(Stacks);
            for (var i = 0; i < count; ++i)
            {
                ref var stack = ref stacks[i];
                if (stack.Target.InstanceID == id)
                {
                    ++NumFinishedStacks;
                    Stacks.RemoveAt(i);
                    return;
                }
            }
        }
        else if (aid == SpreadAction)
        {
            var count = Spreads.Count;
            var id = spell.TargetID;
            var spreads = CollectionsMarshal.AsSpan(Spreads);
            for (var i = 0; i < count; ++i)
            {
                ref var spread = ref spreads[i];
                if (spread.Target.InstanceID == id)
                {
                    ++NumFinishedSpreads;
                    Spreads.RemoveAt(i);
                    return;
                }
            }
        }
    }
}

// generic 'spread from targets of specific cast' mechanic
public class SpreadFromCastTargets(BossModule module, uint aid, float radius, bool drawAllSpreads = true) : CastStackSpread(module, default, aid, default, radius, alwaysShowSpreads: drawAllSpreads);

// generic 'stack with targets of specific cast' mechanic
public class StackWithCastTargets(BossModule module, uint aid, float radius, int minStackSize = 2, int maxStackSize = int.MaxValue) : CastStackSpread(module, aid, default, radius, default, minStackSize, maxStackSize);

// spread/stack mechanic that selects targets by icon and finishes by cast event
public class IconStackSpread(BossModule module, uint stackIcon, uint spreadIcon, uint stackAID, uint spreadAID, float stackRadius, float spreadRadius, double activationDelay, int minStackSize = 2, int maxStackSize = int.MaxValue, bool alwaysShowSpreads = false, int maxCasts = 1)
    : UniformStackSpread(module, stackRadius, spreadRadius, minStackSize, maxStackSize, alwaysShowSpreads)
{
    public readonly uint StackIcon = stackIcon;
    public readonly uint SpreadIcon = spreadIcon;
    public readonly uint StackAction = stackAID;
    public readonly uint SpreadAction = spreadAID;
    public readonly double ActivationDelay = activationDelay;
    public int NumFinishedStacks;
    public int NumFinishedSpreads;
    public readonly int MaxCasts = maxCasts; // for stacks where the final AID hits multiple times
    public int CastCounter;
    protected override uint PredictedSpreadSource => SpreadAction;
    protected override uint PredictedStackSource => StackAction;

    public override void OnEventIcon(Actor actor, uint iconID, ulong targetID)
    {
        if (iconID == StackIcon)
        {
            AddStack(actor, WorldState.FutureTime(ActivationDelay));
        }
        else if (iconID == SpreadIcon)
        {
            AddSpread(actor, WorldState.FutureTime(ActivationDelay));
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        var aid = spell.Action.ID;
        if (aid == StackAction)
        {
            var id = spell.MainTargetID;
            if (MaxCasts != 1 && Stacks.Count == 1 && Stacks.Ref(0).Target.InstanceID != id) // multi hit stack target died and new target got selected
            {
                Stacks.Ref(0).Target = WorldState.Actors.Find(id)!;
            }
            if (++CastCounter == MaxCasts)
            {
                var count = Stacks.Count;
                var stacks = CollectionsMarshal.AsSpan(Stacks);
                for (var i = 0; i < count; ++i)
                {
                    ref var stack = ref stacks[i];
                    if (stack.Target.InstanceID == id)
                    {
                        ++NumFinishedStacks;
                        CastCounter = 0;
                        Stacks.RemoveAt(i);
                        return;
                    }
                }
                // stack not found, probably due to being self targeted
                // 這一輪的結算已數滿，不論有沒有找到都要歸零，否則下一次同技能永遠數不到 MaxCasts
                CastCounter = 0;
                if (count != 0)
                {
                    ++NumFinishedStacks;
                    Stacks.RemoveAt(0);
                }
            }
        }
        else if (aid == SpreadAction)
        {
            var count = Spreads.Count;
            var id = spell.MainTargetID;
            var spreads = CollectionsMarshal.AsSpan(Spreads);
            for (var i = 0; i < count; ++i)
            {
                ref var spread = ref spreads[i];
                if (spread.Target.InstanceID == id)
                {
                    Spreads.RemoveAt(i);
                    ++NumFinishedSpreads;
                    return;
                }
            }
            // 主目標不是玩家（打地點的散開，主目標＝E0000000）時才改看命中清單、再退回最舊一筆；主目標是別的玩家時照舊不動
            if (count == 0 || WorldState.Actors.Find(id) is Actor { Type: ActorType.Player })
                return;
            Spreads.RemoveAt(FirstSpreadHitBy(spell));
            ++NumFinishedSpreads;
        }
    }

    // 命中清單裡第一個是散開目標的那一筆；都不是就回 0（最舊一筆）。呼叫端保證 Spreads 非空
    private int FirstSpreadHitBy(ActorCastEvent spell)
    {
        var targets = spell.Targets;
        var count = Spreads.Count;
        for (var j = 0; j < targets.Count; ++j)
        {
            var id = targets[j].ID;
            for (var i = 0; i < count; ++i)
            {
                if (Spreads[i].Target.InstanceID == id)
                {
                    return i;
                }
            }
        }
        return 0;
    }

    public override void Update()
    {
        var count = Spreads.Count - 1;
        for (var i = count; i >= 0; --i)
        {
            ref var spread = ref Spreads.Ref(i);
            if (spread.Target.IsDead)
            {
                Spreads.RemoveAt(i);
            }
        }
    }
}

// generic 'spread from actors with specific icon' mechanic
public class SpreadFromIcon(BossModule module, uint icon, uint aid, float radius, double activationDelay, bool drawAllSpreads = true) :
IconStackSpread(module, default, icon, default, aid, default, radius, activationDelay, alwaysShowSpreads: drawAllSpreads);

// generic 'stack with actors with specific icon' mechanic
public class StackWithIcon(BossModule module, uint icon, uint aid, float radius, double activationDelay, int minStackSize = 2, int maxStackSize = int.MaxValue, int maxCasts = 1) :
IconStackSpread(module, icon, default, aid, default, radius, default, activationDelay, minStackSize, maxStackSize, false, maxCasts);

// generic 'donut stack' mechanic
public class DonutStack(BossModule module, uint aid, uint icon, float innerRadius, float outerRadius, double activationDelay, int minStackSize = 2, int maxStackSize = int.MaxValue) :
UniformStackSpread(module, innerRadius / 3f, default, minStackSize, maxStackSize)
{
    // this is a donut targeted on each player, it is best solved by stacking
    // regular stack component won't work because this is self targeted
    public readonly AOEShapeDonut Donut = new(innerRadius, outerRadius);
    public readonly double ActivationDelay = activationDelay;
    public readonly uint Icon = icon;
    public readonly uint Aid = aid;

    public override void OnEventIcon(Actor actor, uint iconID, ulong targetID)
    {
        if (iconID == Icon)
        {
            AddStack(actor, WorldState.FutureTime(ActivationDelay));
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == Aid)
        {
            var count = Stacks.Count;
            var t = spell.MainTargetID;
            var stacks = CollectionsMarshal.AsSpan(Stacks);
            for (var i = 0; i < count; ++i)
            {
                ref var stack = ref stacks[i];
                if (stack.Target.InstanceID == t)
                {
                    Stacks.RemoveAt(i);
                    return;
                }
            }
            Stacks.Clear(); // stack was not found, just clear all - this can happen if donut stacks is self targeted instead of player targeted
        }
    }

    public override void Update()
    {
        var count = Stacks.Count - 1;
        for (var i = count; i >= 0; --i)
        {
            ref var stack = ref Stacks.Ref(i);
            if (stack.Target.IsDead)
            {
                Stacks.RemoveAt(i);
            }
        }
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        var count = Stacks.Count;
        if (count == 0)
            return;
        var forbidden = new List<Func<WPos, float>>(count);
        var radius = Donut.InnerRadius * 0.25f;
        for (var i = 0; i < count; ++i)
        {
            var s = Stacks[i];
            if (s.Target == actor)
            {
                continue;
            }
            forbidden.Add(ShapeDistance.InvertedCircle(s.Target.Position, radius));
        }
        if (forbidden.Count != 0)
        {
            hints.AddForbiddenZone(ShapeDistance.Intersection(forbidden), Stacks[0].Activation);
        }
    }

    public override void DrawArenaBackground(int pcSlot, Actor pc)
    {
        var count = Stacks.Count;
        for (var i = 0; i < count; ++i)
        {
            Donut.Draw(Arena, Stacks[i].Target.Position);
        }
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc) { }
}

// generic single hit "line stack" component, usually do not have an iconID, instead players get marked by cast event
// usually these have 50 range and 4 halfWidth, but it can be modified
public abstract class GenericBaitStack(BossModule module, uint aid = default, bool onlyShowOutlines = false) : GenericBaitAway(module, aid)
{
    // TODO: add logic for min and max stack size
    public const string HintStack = "Stack!";
    public const string HintAvoidOther = "GTFO from other stacks!";
    public const string HintAvoid = "GTFO from stack!";

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        var baits = CollectionsMarshal.AsSpan(ActiveBaits);
        var len = baits.Length;
        if (len == 0)
            return;
        var isBaitTarget = false; // determine if target of any stack
        for (var i = 0; i < len; ++i)
        {
            ref readonly var b = ref baits[i];
            if (b.Target == actor)
            {
                isBaitTarget = true;
                break;
            }
        }
        var forbiddenInverted = new List<Func<WPos, float>>();
        var forbidden = new List<Func<WPos, float>>();

        var hasBuddies = false;
        var p = Raid.WithoutSlot(false, true);
        var lenP = p.Length;
        for (var i = 0; i < lenP; ++i)
        {
            if (p[i].OID != default)
            {
                hasBuddies = true;
                break;
            }
        }

        for (var i = 0; i < len; ++i)
        {
            ref readonly var b = ref baits[i];
            var origin = BaitOrigin(b);
            var angle = Angle.FromDirection(b.Target.Position - origin);
            if (b.Target != actor && !isBaitTarget)
            {
                if (!b.Forbidden[slot])
                {
                    forbiddenInverted.Add(b.Shape.InvertedDistance(origin, angle));
                }
                else
                {
                    forbidden.Add(b.Shape.Distance(origin, angle));
                }
            }
            else if (b.Target != actor && isBaitTarget)
            {   // prevent overlapping if there are multiple stacks
                if (b.Shape is AOEShapeCone cone)
                {
                    forbidden.Add(ShapeDistance.Cone(origin, cone.Radius, angle, cone.HalfAngle * 2f));
                }
                else if (b.Shape is AOEShapeRect rect)
                {
                    forbidden.Add(ShapeDistance.Rect(origin, angle, rect.LengthFront, rect.LengthBack, rect.HalfWidth * 2f));
                }
                else if (b.Shape is AOEShapeCircle circle)
                {
                    forbiddenInverted.Add(ShapeDistance.Circle(origin, circle.Radius * 2f));
                }
            }
            else if (hasBuddies && b.Target == actor) // try to go to NPCs since they usually will not actively come to your stack
            {
                for (var j = 0; j < lenP; ++j)
                {
                    var member = p[j];
                    if (member.OID != default)
                    {
                        forbiddenInverted.Add(ShapeDistance.InvertedCircle(member.Position, 1f));
                    }
                }
            }
        }
        ref var bait = ref baits[0];
        if (forbiddenInverted.Count != 0)
            hints.AddForbiddenZone(ShapeDistance.Intersection(forbiddenInverted), bait.Activation);
        if (forbidden.Count != 0)
            hints.AddForbiddenZone(ShapeDistance.Union(forbidden), bait.Activation);

        var firstActivation = DateTime.MaxValue;
        BitMask baitMask = default;
        BitMask mask = default;
        mask.Raw = 0xFFFFFFFFFFFFFFFF;
        for (var i = 0; i < len; ++i)
        {
            ref var b = ref baits[i];
            baitMask |= mask & ~b.Forbidden; // assume everyone will take damage except forbidden players (so-so assumption really...)
            firstActivation = firstActivation < b.Activation ? firstActivation : b.Activation;
        }
        if (baitMask != default)
        {
            hints.AddPredictedDamage(baitMask, firstActivation, AIHints.PredictedDamageType.Shared);
        }
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        var baits = CollectionsMarshal.AsSpan(ActiveBaits);
        var len = baits.Length;
        if (len == 0)
            return;
        var isBaitTarget = false; // determine if target of any stack
        var isInBaitShape = false; // determine if inside of any stack
        var isInWrongBait = false; // determine if inside of any forbidden stack
        var allForbidden = true; // determine if all stacks are forbidden
        var id = actor.InstanceID;
        for (var i = 0; i < len; ++i)
        {
            ref readonly var b = ref baits[i];
            if (!b.Forbidden[slot])
            {
                allForbidden = false;
            }
            if (b.Target.InstanceID == id)
            {
                isBaitTarget = true;
                continue;
            }
            if (b.Shape.Check(actor.Position, BaitOrigin(b), b.Rotation))
            {
                isInBaitShape = true;
                if (b.Forbidden[slot])
                    isInWrongBait = true;
            }
        }
        var isBaitTargetAndInExtraStack = false;
        if (isBaitTarget)
        {
            for (var i = 0; i < len; ++i)
            {
                ref readonly var b = ref baits[i];
                if (b.Target.InstanceID == id)
                    continue;
                if (b.Shape.Check(actor.Position, BaitOrigin(b), b.Rotation))
                {
                    isBaitTargetAndInExtraStack = true;
                    break;
                }
            }
        }
        if (isInWrongBait || allForbidden)
        {
            hints.Add(Loc.T(HintAvoid), isInWrongBait);
            return;
        }
        if (!isBaitTarget && !isInBaitShape)
        {
            hints.Add(Loc.T(HintStack));
        }
        else if (isBaitTarget || !isBaitTarget && isInBaitShape)
        {
            hints.Add(Loc.T(HintStack), false);
        }
        if (isBaitTarget && isBaitTargetAndInExtraStack)
        {
            hints.Add(Loc.T(HintAvoidOther));
        }
    }

    public override void DrawArenaBackground(int pcSlot, Actor pc)
    {
        if (onlyShowOutlines)
            return;
        var baits = CollectionsMarshal.AsSpan(ActiveBaits);
        var len = baits.Length;
        if (len == 0)
            return;
        var isBaitTarget = false; // determine if target of any stack
        var id = pc.InstanceID;
        for (var i = 0; i < len; ++i)
        {
            ref readonly var b = ref baits[i];
            if (b.Target.InstanceID == id)
            {
                isBaitTarget = true;
                break;
            }
        }
        for (var i = 0; i < len; ++i)
        {
            ref readonly var b = ref baits[i];
            var color = !b.Forbidden[pcSlot] && (isBaitTarget && b.Target.InstanceID == id || !isBaitTarget && b.Target.InstanceID != id) ? Colors.SafeFromAOE : default;
            b.Shape.Draw(Arena, BaitOrigin(b), b.Rotation, color);
        }
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        if (!onlyShowOutlines)
            return;
        var baits = CollectionsMarshal.AsSpan(ActiveBaits);
        var len = baits.Length;
        if (len == 0)
            return;
        var isBaitTarget = false; // determine if target of any stack
        var id = pc.InstanceID;
        for (var i = 0; i < len; ++i)
        {
            ref readonly var b = ref baits[i];
            if (b.Target.InstanceID == id)
            {
                isBaitTarget = true;
                break;
            }
        }
        for (var i = 0; i < len; ++i)
        {
            ref readonly var b = ref baits[i];
            var color = !b.Forbidden[pcSlot] && (isBaitTarget && b.Target.InstanceID == id || !isBaitTarget && b.Target.InstanceID != id) ? Colors.Safe : default;
            b.Shape.Outline(Arena, BaitOrigin(b), b.Rotation, color);
        }
    }
}

// generic single hit "line stack" component, usually do not have an iconID, instead players get marked by cast event
// usually these have 50 range and 4 halfWidth, but it can be modified
public class LineStack(BossModule module, uint aidMarker, uint aidResolve, double activationDelay = 5.1d, float range = 50f, float halfWidth = 4f, int minStackSize = 4, int maxStackSize = int.MaxValue, int maxCasts = 1, bool markerIsFinalTarget = true, uint iconID = default) : GenericBaitStack(module)
{
    public LineStack(BossModule module, uint iconID, uint aidResolve, double activationDelay = 5.1d, float range = 50f, float halfWidth = 4f, int minStackSize = 4, int maxStackSize = int.MaxValue, int maxCasts = 1, bool markerIsFinalTarget = true) : this(module, default, aidResolve, activationDelay, range, halfWidth, minStackSize, maxStackSize, maxCasts, markerIsFinalTarget, iconID) { }

    // TODO: add logic for min and max stack size
    public readonly uint AidMarker = aidMarker;
    public readonly uint AidResolve = aidResolve;
    public readonly double ActionDelay = activationDelay;
    public readonly float Range = range;
    public readonly float HalfWidth = halfWidth;
    public readonly int MaxStackSize = maxStackSize;
    public readonly int MinStackSize = minStackSize;
    public readonly int MaxCasts = maxCasts; // for stacks where the final AID hits multiple times
    public readonly bool MarkerIsFinalTarget = markerIsFinalTarget; // rarely the marked player is not the target of the line stack
    private int castCounter;
    public readonly uint IconId = iconID;
    private readonly AOEShape rect = new AOEShapeRect(range, halfWidth);

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (AidMarker == default && IconId == default)
        {
            return;
        }
        var id = spell.Action.ID;
        if (id == AidMarker && WorldState.Actors.Find(spell.MainTargetID) is Actor target)
        {
            CurrentBaits.Add(new(caster, target, rect, WorldState.FutureTime(ActionDelay), maxCasts: MaxCasts));
        }
        else if (id == AidResolve)
        {
            if (MarkerIsFinalTarget)
            {
                var tID = spell.MainTargetID;
                if (CurrentBaits.Count == 1 && CurrentBaits.Ref(0).Target.InstanceID != tID && WorldState.Actors.Find(tID) is Actor t)
                {
                    CurrentBaits.Ref(0).Target = t;
                }

                var count = CurrentBaits.Count;
                var baits = CollectionsMarshal.AsSpan(CurrentBaits);
                for (var i = 0; i < count; ++i)
                {
                    ref var b = ref baits[i];
                    if (b.Target.InstanceID == tID && --CurrentBaits.Ref(i).MaxCasts == 0)
                    {
                        CurrentBaits.RemoveAt(i);
                        ++NumCasts;
                        return;
                    }
                }
            }
            else
            {
                if (++castCounter >= MaxCasts && CurrentBaits.Count != 0)
                {
                    CurrentBaits.RemoveAt(0);
                    castCounter -= MaxCasts;
                    ++NumCasts;
                }
            }
        }
    }

    public override void OnEventIcon(Actor actor, uint iconID, ulong targetID)
    {
        if (IconId != default && iconID == IconId && WorldState.Actors.Find(targetID) is Actor target)
        {
            CurrentBaits.Add(new(actor, target, rect, WorldState.FutureTime(ActionDelay)));
        }
    }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (AidMarker != default || IconId != default)
            return;
        if (spell.Action.ID == AidResolve && WorldState.Actors.Find(spell.TargetID) is Actor target)
        {
            CurrentBaits.Add(new(caster, target, rect, Module.CastFinishAt(spell)));
        }
    }

    public override void OnCastFinished(Actor caster, ActorCastInfo spell)
    {
        if (AidMarker != default || IconId != default)
        {
            return;
        }
        if (spell.Action.ID == AidResolve)
        {
            var tID = spell.TargetID;
            if (MarkerIsFinalTarget)
            {
                if (CurrentBaits.Count == 1 && CurrentBaits[0].Target.InstanceID != tID && WorldState.Actors.Find(tID) is Actor t)
                {
                    CurrentBaits.Ref(0).Target = t;
                }
                if (++castCounter == MaxCasts)
                {
                    var count = CurrentBaits.Count;
                    var baits = CollectionsMarshal.AsSpan(CurrentBaits);
                    for (var i = 0; i < count; ++i)
                    {
                        ref var b = ref baits[i];
                        if (b.Target.InstanceID == tID)
                        {
                            CurrentBaits.RemoveAt(i);
                            castCounter = 0;
                            ++NumCasts;
                            return;
                        }
                    }
                }
            }
            else
            {
                if (++castCounter == MaxCasts && CurrentBaits.Count != 0)
                {
                    CurrentBaits.RemoveAt(0);
                    castCounter = 0;
                    ++NumCasts;
                }
            }
        }
    }
}

//Generic StackSpread implementation for Status-driven ones that fire on status expiry
public class StatusStackSpread(BossModule module, uint stackSid, uint spreadSid, float stackRadius, float spreadRadius, int minStackSize = 2, int maxStackSize = 2147483647, bool raidwideOnResolve = true, bool includeDeadTargets = false) : UniformStackSpread(module, stackRadius, spreadRadius, minStackSize, maxStackSize, false, raidwideOnResolve, includeDeadTargets)
{
    public override void OnStatusGain(Actor actor, ActorStatus status)
    {
        if (status.ID == stackSid)
        {
            AddStack(actor, status.ExpireAt);
        }
        if (status.ID == spreadSid)
        {
            AddSpread(actor, status.ExpireAt);
        }
    }
    public override void OnStatusLose(Actor actor, ActorStatus status)
    {
        if (status.ID == stackSid)
        {
            Stacks.Clear();
        }
        if (status.ID == spreadSid)
        {
            Spreads.Clear();
        }
    }
}
