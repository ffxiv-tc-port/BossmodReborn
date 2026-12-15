namespace BossMod;

// a set of existing actors in world; part of the world state structure
// TODO: consider indexing by spawnindex?..
public sealed class ActorState : IEnumerable<Actor>
{
    public readonly Dictionary<ulong, Actor> Actors = [];

    // foreach 走這個公開的結構列舉器（不裝箱、每次 foreach 不配置）；LINQ 等走介面的呼叫照舊。順序與介面版相同（同一個字典的 Values）。
    public Dictionary<ulong, Actor>.ValueCollection.Enumerator GetEnumerator() => Actors.Values.GetEnumerator();
    IEnumerator<Actor> IEnumerable<Actor>.GetEnumerator() => Actors.Values.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => Actors.Values.GetEnumerator();

    public const uint StatusIDDirectionalDisregard = 3808u;

    /// <summary>待生效效果（傷害、治療、狀態）沒等到確認時，從收到招式效果起保留的秒數。</summary>
    public const double PendingEffectLifetime = 3d;

    public Actor? Find(ulong instanceID) => instanceID is not 0u and not 0xE0000000 ? Actors.GetValueOrDefault(instanceID) : null;

    // all actor-related operations have instance ID to which they are applied
    // in addition to worldstate's modification event, extra event with actor pointer is dispatched for all actor events
    public abstract record class Operation(ulong InstanceID) : WorldState.Operation
    {
        public ulong InstanceID { get; private protected set; } = InstanceID; // 可寫只為了 OpMove.Refill
        protected abstract void ExecActor(WorldState ws, Actor actor);
        protected override void Exec(WorldState ws)
        {
            if (ws.Actors.Actors.TryGetValue(InstanceID, out var actor))
                ExecActor(ws, actor);
        }
    }

    public List<Operation> CompareToInitial()
    {
        List<Operation> ops = new(Actors.Count * 5);
        foreach (var act in Actors.Values)
        {
            ref readonly var instanceID = ref act.InstanceID;
            ops.Add(new OpCreate(instanceID, act.OID, act.SpawnIndex, act.LayoutID, act.Name, act.NameID, act.Type, act.Class, act.Level, act.PosRot, act.HitboxRadius, act.HPMP, act.IsTargetable, act.IsAlly, act.OwnerID, act.FateID, act.Renderflags));
            if (act.IsDead)
                ops.Add(new OpDead(instanceID, true));
            if (act.InCombat)
                ops.Add(new OpCombat(instanceID, true));
            if (act.IsTreasureFlagOpened)
                ops.Add(new OpTreasureFlagOpened(instanceID));
            if (act.ModelState != default)
                ops.Add(new OpModelState(instanceID, act.ModelState));
            if (act.EventState != default)
                ops.Add(new OpEventState(instanceID, act.EventState));
            if (act.TargetID != default)
                ops.Add(new OpTarget(instanceID, act.TargetID));
            if (act.MountId != default)
                ops.Add(new OpMount(instanceID, act.MountId));
            if (act.ForayInfo != default)
                ops.Add(new OpForayInfo(act.InstanceID, act.ForayInfo));
            if (act.Tether.ID != default)
                ops.Add(new OpTether(instanceID, act.Tether));
            if (act.CastInfo != null)
                ops.Add(new OpCastInfo(instanceID, act.CastInfo));
            var statuslen = act.Statuses.Length;
            for (var i = 0; i < statuslen; ++i)
            {
                ref readonly var status = ref act.Statuses[i];
                if (status.ID != default)
                    ops.Add(new OpStatus(instanceID, i, status));
            }
            var effectlen = act.IncomingEffects.Length;
            for (var i = 0; i < effectlen; ++i)
            {
                ref readonly var effect = ref act.IncomingEffects[i];
                if (effect.GlobalSequence != default)
                    ops.Add(new OpIncomingEffect(act.InstanceID, i, effect));
            }
        }
        return ops;
    }

    public void Tick(in FrameState frame)
    {
        var ts = frame.Timestamp;
        foreach (var act in Actors.Values)
        {
            act.PrevPosRot = act.PosRot;
            var castinfo = act.CastInfo;
            if (castinfo != null)
                act.CastInfo!.ElapsedTime = Math.Min(castinfo.ElapsedTime + frame.Duration, castinfo.AdjustedTotalTime);
            RemoveExpiredPendingEffects(act, ts);
        }
    }

    private void AddPendingEffects(Actor source, ActorCastEvent ev, DateTime timestamp)
    {
        var expiration = timestamp.AddSeconds(PendingEffectLifetime);
        var count = ev.Targets.Count;
        for (var i = 0; i < count; ++i)
        {
            var targeti = ev.Targets[i];
            var targetID = targeti.ID;
            var target = targetID == source.InstanceID ? source : Find(targetID); // most common case by far is self-target
            if (target == null)
                continue;

            foreach (var eff in targeti.Effects)
            {
                var effSource = eff.FromTarget ? target : source;
                var effTarget = eff.AtSource ? source : target;
                var header = new PendingEffect(ev.GlobalSequence, i, effSource.InstanceID, expiration);
                switch (eff.Type)
                {
                    case ActionEffectType.Damage:
                    case ActionEffectType.BlockedDamage:
                    case ActionEffectType.ParriedDamage:
                        // note: if actual damage will not result in hp change (eg overkill by other pending effects, invulnerability effects), we won't get confirmation
                        effTarget.PendingHPDifferences.Add(new(header, -eff.DamageHealValue));
                        break;
                    case ActionEffectType.Heal:
                        // note: if actual heal will not result in hp change (eg 100% overheal), we won't get confirmation
                        effTarget.PendingHPDifferences.Add(new(header, +eff.DamageHealValue));
                        break;
                    case ActionEffectType.MpLoss:
                        effTarget.PendingMPDifferences.Add(new(header, -eff.Value));
                        break;
                    case ActionEffectType.MpGain:
                        effTarget.PendingMPDifferences.Add(new(header, +eff.Value));
                        break;
                    case ActionEffectType.ApplyStatusEffectTarget:
                    case ActionEffectType.ApplyStatusEffectSource:
                        // note: effect reapplication (eg kardia) or some 'instant' effects (eg ast draw/earthly star) won't get confirmations
                        effTarget.PendingStatuses.Add(new(header, eff.Value, eff.Param2));
                        break;
                    case ActionEffectType.RecoveredFromStatusEffect:
                    case ActionEffectType.LoseStatusEffectTarget:
                    case ActionEffectType.LoseStatusEffectSource:
                        effTarget.PendingDispels.Add(new(header, eff.Value));
                        break;
                }
            }
        }
    }

    private delegate bool RemovePendingEffectPredicate(in PendingEffect effect);
    private void RemovePendingEffects(Actor target, RemovePendingEffectPredicate predicate)
    {
        target.PendingHPDifferences.RemoveAll(e => predicate(e.Effect));
        target.PendingMPDifferences.RemoveAll(e => predicate(e.Effect));
        target.PendingStatuses.RemoveAll(e => predicate(e.Effect));
        target.PendingDispels.RemoveAll(e => predicate(e.Effect));
        target.PendingKnockbacks.RemoveAll(e => predicate(e));
    }

    // Tick 每幀對每個 actor 都呼叫，走 RemovePendingEffects 每次要配 1 個閉包＋5 個委派；這裡是不配置的版本。
    // 結果與 RemovePendingEffects(target, (in p) => p.Expiration < ts) 逐項相同，五個清單的處理順序也相同。
    private static void RemoveExpiredPendingEffects(Actor target, DateTime ts)
    {
        RemoveExpired<PendingEffectDelta, DeltaExpiration>(target.PendingHPDifferences, ts);
        RemoveExpired<PendingEffectDelta, DeltaExpiration>(target.PendingMPDifferences, ts);
        RemoveExpired<PendingEffectStatusExtra, StatusExtraExpiration>(target.PendingStatuses, ts);
        RemoveExpired<PendingEffectStatus, StatusExpiration>(target.PendingDispels, ts);
        RemoveExpired<PendingEffect, KnockbackExpiration>(target.PendingKnockbacks, ts);
    }

    // 與 List<T>.RemoveAll 同語意：依索引順序逐項判斷、留下的項維持原相對順序、沒刪到東西時不動 list（version 也不變）。
    private static void RemoveExpired<T, TExpiration>(List<T> list, DateTime ts) where TExpiration : struct, IPendingExpiration<T>
    {
        var items = CollectionsMarshal.AsSpan(list);
        var kept = 0;
        for (var i = 0; i < items.Length; ++i)
        {
            if (TExpiration.Of(in items[i]) < ts)
                continue;
            if (kept != i)
                items[kept] = items[i];
            ++kept;
        }
        if (kept != items.Length)
            list.RemoveRange(kept, items.Length - kept);
    }

    // OpEffectResult 每次確認都走：與 RemovePendingEffects(target, (in p) => p.GlobalSequence == seq && p.TargetIndex == targetIndex) 逐項相同、處理順序相同，不配置。
    private static void RemoveConfirmedPendingEffects(Actor target, uint seq, int targetIndex)
    {
        RemoveConfirmed<PendingEffectDelta, DeltaHeader>(target.PendingHPDifferences, seq, targetIndex);
        RemoveConfirmed<PendingEffectDelta, DeltaHeader>(target.PendingMPDifferences, seq, targetIndex);
        RemoveConfirmed<PendingEffectStatusExtra, StatusExtraHeader>(target.PendingStatuses, seq, targetIndex);
        RemoveConfirmed<PendingEffectStatus, StatusHeader>(target.PendingDispels, seq, targetIndex);
        RemoveConfirmed<PendingEffect, KnockbackHeader>(target.PendingKnockbacks, seq, targetIndex);
    }

    // 與 RemoveExpired 同一套就地壓縮（＝List<T>.RemoveAll 的語意），只是判斷換成序號與目標索引。
    private static void RemoveConfirmed<T, THeader>(List<T> list, uint seq, int targetIndex) where THeader : struct, IPendingHeader<T>
    {
        var items = CollectionsMarshal.AsSpan(list);
        var kept = 0;
        for (var i = 0; i < items.Length; ++i)
        {
            var h = THeader.Of(in items[i]);
            if (h.GlobalSequence == seq && h.TargetIndex == targetIndex)
                continue;
            if (kept != i)
                items[kept] = items[i];
            ++kept;
        }
        if (kept != items.Length)
            list.RemoveRange(kept, items.Length - kept);
    }

    // 與 RemoveAll(s => s.StatusId == statusId && s.Effect.SourceInstanceId == sourceId) 同語意（同一套就地壓縮），不配置委派。
    private static void RemovePendingStatus(List<PendingEffectStatusExtra> list, uint statusId, ulong sourceId)
    {
        var items = CollectionsMarshal.AsSpan(list);
        var kept = 0;
        for (var i = 0; i < items.Length; ++i)
        {
            if (items[i].StatusId == statusId && items[i].Effect.SourceInstanceId == sourceId)
                continue;
            if (kept != i)
                items[kept] = items[i];
            ++kept;
        }
        if (kept != items.Length)
            list.RemoveRange(kept, items.Length - kept);
    }

    private interface IPendingHeader<T> { static abstract PendingEffect Of(in T item); }
    private readonly struct DeltaHeader : IPendingHeader<PendingEffectDelta> { public static PendingEffect Of(in PendingEffectDelta item) => item.Effect; }
    private readonly struct StatusExtraHeader : IPendingHeader<PendingEffectStatusExtra> { public static PendingEffect Of(in PendingEffectStatusExtra item) => item.Effect; }
    private readonly struct StatusHeader : IPendingHeader<PendingEffectStatus> { public static PendingEffect Of(in PendingEffectStatus item) => item.Effect; }
    private readonly struct KnockbackHeader : IPendingHeader<PendingEffect> { public static PendingEffect Of(in PendingEffect item) => item; }

    private interface IPendingExpiration<T> { static abstract DateTime Of(in T item); }
    private readonly struct DeltaExpiration : IPendingExpiration<PendingEffectDelta> { public static DateTime Of(in PendingEffectDelta item) => item.Effect.Expiration; }
    private readonly struct StatusExtraExpiration : IPendingExpiration<PendingEffectStatusExtra> { public static DateTime Of(in PendingEffectStatusExtra item) => item.Effect.Expiration; }
    private readonly struct StatusExpiration : IPendingExpiration<PendingEffectStatus> { public static DateTime Of(in PendingEffectStatus item) => item.Effect.Expiration; }
    private readonly struct KnockbackExpiration : IPendingExpiration<PendingEffect> { public static DateTime Of(in PendingEffect item) => item.Expiration; }

    // implementation of operations
    public Event<Actor> Added = new();
    public sealed record class OpCreate(ulong InstanceID, uint OID, int SpawnIndex, uint LayoutID, string Name, uint NameID, ActorType Type, Class Class, int Level, Vector4 PosRot, float HitboxRadius,
        ActorHPMP HPMP, bool IsTargetable, bool IsAlly, ulong OwnerID, uint FateID, int Renderflags)
        : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor) { }
        protected override void Exec(WorldState ws)
        {
            var actor = ws.Actors.Actors[InstanceID] = new Actor(InstanceID, OID, SpawnIndex, LayoutID, Name, NameID, Type, Class, Level, PosRot, HitboxRadius, HPMP, IsTargetable, IsAlly, OwnerID, FateID, Renderflags);
            ws.Actors.Added.Fire(actor);
        }
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("ACT+"u8)
            .Emit(InstanceID, "X8")
            .Emit(OID, "X")
            .Emit(SpawnIndex)
            .Emit(LayoutID, "X")
            .Emit(Name)
            .Emit(NameID)
            .Emit((ushort)Type, "X4")
            .Emit(Class)
            .Emit(Level)
            .Emit(PosRot.XYZ())
            .Emit(PosRot.W.Radians())
            .Emit(HitboxRadius, "f3")
            .Emit(HPMP.CurHP)
            .Emit(HPMP.MaxHP)
            .Emit(HPMP.Shield)
            .Emit(HPMP.CurMP)
            .Emit(HPMP.MaxMP)
            .Emit(IsTargetable)
            .Emit(IsAlly)
            .EmitActor(OwnerID)
            .Emit(FateID)
            .Emit(Renderflags);
    }

    public Event<Actor> Removed = new();
    public sealed record class OpDestroy(ulong InstanceID) : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor)
        {
            actor.IsDestroyed = true;
            var wsactors = ws.Actors;
            if (actor.InCombat) // exit combat
            {
                actor.InCombat = false;
                wsactors.InCombatChanged.Fire(actor);
            }
            if (actor.Tether.Target != default) // untether
            {
                wsactors.Untethered.Fire(actor);
                actor.Tether = default;
            }
            if (actor.CastInfo != null) // stop casting
            {
                wsactors.CastFinished.Fire(actor);
                actor.CastInfo = null;
            }
            var len = actor.Statuses.Length;
            for (var i = 0; i < len; ++i)
            {
                ref var status = ref actor.Statuses[i];
                if (status.ID != default) // clear statuses
                {
                    wsactors.StatusLose.Fire(actor, i);
                    status = default;
                }
            }
            wsactors.Removed.Fire(actor);
            wsactors.Actors.Remove(InstanceID);
        }
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("ACT-"u8).Emit(InstanceID, "X8");
    }

    public Event<Actor> Renamed = new();
    public sealed record class OpRename(ulong InstanceID, string Name, uint NameID) : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor)
        {
            actor.Name = Name;
            actor.NameID = NameID;
            ws.Actors.Renamed.Fire(actor);
        }
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("NAME"u8).Emit(InstanceID, "X8").Emit(Name).Emit(NameID);
    }

    public Event<Actor> ClassChanged = new();
    public sealed record class OpClassChange(ulong InstanceID, Class Class, int Level) : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor)
        {
            actor.Class = Class;
            actor.Level = Level;
            ws.Actors.ClassChanged.Fire(actor);
        }
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("CLSR"u8).EmitActor(InstanceID).Emit().Emit(Class).Emit(Level);
    }

    public Event<Actor> Moved = new();
    public sealed record class OpMove(ulong InstanceID, Vector4 PosRot) : Operation(InstanceID)
    {
        public Vector4 PosRot { get; private set; } = PosRot;

        // 契約同 WorldState.OpFrameStart.Refill：只給即時同步路徑重填同一個實例，收到它的訂閱者當場用完、不留著；重播路徑每筆仍各自新建。
        internal OpMove Refill(ulong instanceID, Vector4 posRot)
        {
            Timestamp = default;
            InstanceID = instanceID;
            PosRot = posRot;
            return this;
        }

        protected override void ExecActor(WorldState ws, Actor actor)
        {
            actor.PosRot = PosRot;
            ws.Actors.Moved.Fire(actor);
        }
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("MOVE"u8).Emit(InstanceID, "X8").Emit(PosRot.XYZ()).Emit(PosRot.W.Radians());
    }

    public Event<Actor> SizeChanged = new();
    public sealed record class OpSizeChange(ulong InstanceID, float HitboxRadius) : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor)
        {
            actor.HitboxRadius = HitboxRadius;
            ws.Actors.SizeChanged.Fire(actor);
        }
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("ACSZ"u8).EmitActor(InstanceID).Emit(HitboxRadius, "f3");
    }

    public Event<Actor> HPMPChanged = new();
    public sealed record class OpHPMP(ulong InstanceID, ActorHPMP HPMP) : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor)
        {
            actor.HPMP = HPMP;
            ws.Actors.HPMPChanged.Fire(actor);
        }
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("HP  "u8).EmitActor(InstanceID).Emit(HPMP.CurHP).Emit(HPMP.MaxHP).Emit(HPMP.Shield).Emit(HPMP.CurMP).Emit(HPMP.MaxMP);
    }

    public Event<Actor> IsTargetableChanged = new();
    public sealed record class OpTargetable(ulong InstanceID, bool Value) : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor)
        {
            actor.IsTargetable = Value;
            ws.Actors.IsTargetableChanged.Fire(actor);
        }
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC(Value ? "ATG+"u8 : "ATG-"u8).EmitActor(InstanceID);
    }

    public Event<Actor, int> RenderflagsChanged = new();
    public sealed record class OpRenderflags(ulong InstanceID, int Value) : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor)
        {
            actor.Renderflags = Value;
            ws.Actors.RenderflagsChanged.Fire(actor, Value);
        }
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("RFLG"u8).EmitActor(InstanceID).Emit(Value);
    }

    public Event<Actor> IsAllyChanged = new();
    public sealed record class OpAlly(ulong InstanceID, bool Value) : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor)
        {
            actor.IsAlly = Value;
            ws.Actors.IsAllyChanged.Fire(actor);
        }
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("ALLY"u8).EmitActor(InstanceID).Emit(Value);
    }

    public Event<Actor> IsDeadChanged = new();
    public sealed record class OpDead(ulong InstanceID, bool Value) : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor)
        {
            actor.IsDead = Value;
            ws.Actors.IsDeadChanged.Fire(actor);
        }
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC(Value ? "DIE+"u8 : "DIE-"u8).EmitActor(InstanceID);
    }

    public Event<Actor> InCombatChanged = new();
    public sealed record class OpCombat(ulong InstanceID, bool Value) : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor)
        {
            actor.InCombat = Value;
            ws.Actors.InCombatChanged.Fire(actor);
        }
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC(Value ? "COM+"u8 : "COM-"u8).EmitActor(InstanceID);
    }

    public Event<Actor> AggroPlayerChanged = new();
    public sealed record class OpAggroPlayer(ulong InstanceID, bool Has) : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor)
        {
            actor.AggroPlayer = Has;
            ws.Actors.AggroPlayerChanged.Fire(actor);
        }
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("NENP"u8).EmitActor(InstanceID).Emit(Has);
    }

    public Event<Actor> ModelStateChanged = new();
    public sealed record class OpModelState(ulong InstanceID, ActorModelState Value) : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor)
        {
            actor.ModelState = Value;
            ws.Actors.ModelStateChanged.Fire(actor);
        }
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("MDLS"u8).EmitActor(InstanceID).Emit(Value.ModelState).Emit(Value.AnimState1).Emit(Value.AnimState2);
    }

    public Event<Actor> EventStateChanged = new();
    public sealed record class OpEventState(ulong InstanceID, byte Value) : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor)
        {
            actor.EventState = Value;
            ws.Actors.EventStateChanged.Fire(actor);
        }
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("EVTS"u8).EmitActor(InstanceID).Emit(Value);
    }

    public Event<Actor> TargetChanged = new();
    public sealed record class OpTarget(ulong InstanceID, ulong Value) : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor)
        {
            actor.TargetID = Value;
            ws.Actors.TargetChanged.Fire(actor);
        }
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("TARG"u8).EmitActor(InstanceID).EmitActor(Value);
    }

    public Event<Actor> MountChanged = new();
    public sealed record class OpMount(ulong InstanceID, uint Value) : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor)
        {
            actor.MountId = Value;
            ws.Actors.MountChanged.Fire(actor);
        }
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("MNTD"u8).EmitActor(InstanceID).Emit(Value);
    }

    public Event<Actor> ForayInfoChanged = new();
    public sealed record class OpForayInfo(ulong InstanceID, ActorForayInfo Value) : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor)
        {
            actor.ForayInfo = Value;
            ws.Actors.ForayInfoChanged.Fire(actor);
        }
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("FORA"u8).EmitActor(InstanceID).Emit(Value.Level).Emit(Value.Element);
    }

    // note: this is currently based on network events rather than per-frame state inspection
    public Event<Actor> Tethered = new();
    public Event<Actor> Untethered = new(); // note that actor structure still contains previous tether info when this is invoked; invoked if actor disappears without untethering
    public sealed record class OpTether(ulong InstanceID, ActorTetherInfo Value) : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor)
        {
            if (actor.Tether.Target != default)
                ws.Actors.Untethered.Fire(actor);
            actor.Tether = Value;
            if (Value.Target != default)
                ws.Actors.Tethered.Fire(actor);
        }
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("TETH"u8).EmitActor(InstanceID).Emit(Value.ID).EmitActor(Value.Target);
    }

    public Event<Actor> CastStarted = new();
    public Event<Actor> CastFinished = new(); // note that actor structure still contains cast details when this is invoked; invoked if actor disappears without finishing cast
    public sealed record class OpCastInfo(ulong InstanceID, ActorCastInfo? Value) : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor)
        {
            var wsactors = ws.Actors;
            if (actor.CastInfo != null)
                wsactors.CastFinished.Fire(actor);
            actor.CastInfo = Value != null ? Value with { } : null;
            if (Value != null)
                wsactors.CastStarted.Fire(actor);
        }
        public override void Write(ReplayRecorder.Output output)
        {
            if (Value != null)
                output.EmitFourCC("CST+"u8).EmitActor(InstanceID).Emit(Value.Action).EmitActor(Value.TargetID).Emit(Value.Location).EmitFloatPair(Value.ElapsedTime, Value.TotalTime).Emit(Value.Interruptible).Emit(Value.Rotation);
            else
                output.EmitFourCC("CST-"u8).EmitActor(InstanceID);
        }
    }

    // note: this is inherently an event, it can't be accessed from actor fields
    public Event<Actor, ActorCastEvent> CastEvent = new();
    public sealed record class OpCastEvent(ulong InstanceID, ActorCastEvent Value) : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor)
        {
            var wsactors = ws.Actors;
            if (actor.CastInfo?.Action == Value.Action)
                actor.CastInfo.EventHappened = true;
            wsactors.AddPendingEffects(actor, Value, ws.CurrentTime);
            wsactors.CastEvent.Fire(actor, Value);
        }
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("CST!"u8)
            .EmitActor(InstanceID)
            .Emit(Value.Action)
            .EmitActor(Value.MainTargetID)
            .Emit(Value.AnimationLockTime, "f2")
            .Emit(Value.MaxTargets)
            .Emit(Value.TargetPos)
            .Emit(Value.GlobalSequence)
            .Emit(Value.SourceSequence)
            .Emit(Value.Rotation)
            .Emit(Value.Targets);
    }

    // note: this is inherently an event, it can't be accessed from actor fields
    public Event<Actor, uint, int> EffectResult = new();
    public sealed record class OpEffectResult(ulong InstanceID, uint Seq, int TargetIndex) : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor)
        {
            RemoveConfirmedPendingEffects(actor, Seq, TargetIndex);
            ws.Actors.EffectResult.Fire(actor, Seq, TargetIndex);
        }
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("ER  "u8).EmitActor(InstanceID).Emit(Seq).Emit(TargetIndex);
    }

    public Event<Actor, int> StatusGain = new(); // called when status appears -or- when extra or expiration time is changed
    public Event<Actor, int> StatusLose = new(); // note that status structure still contains details when this is invoked; invoked if actor disappears
    public sealed record class OpStatus(ulong InstanceID, int Index, ActorStatus Value) : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor)
        {
            ref readonly var prev = ref actor.Statuses[Index];
            var wsactors = ws.Actors;
            if (prev.ID != default && (prev.ID != Value.ID || prev.SourceID != Value.SourceID))
            {
                ws.Actors.StatusLose.Fire(actor, Index);
                if (prev.ID == StatusIDDirectionalDisregard)
                    actor.Omnidirectional = false;
            }
            actor.Statuses[Index] = Value;
            RemovePendingStatus(actor.PendingStatuses, Value.ID, Value.SourceID);
            if (Value.ID != default)
            {
                ws.Actors.StatusGain.Fire(actor, Index);
                if (Value.ID == StatusIDDirectionalDisregard)
                    actor.Omnidirectional = true;
            }
        }
        public override void Write(ReplayRecorder.Output output)
        {
            if (Value.ID != default)
                output.EmitFourCC("STA+"u8).EmitActor(InstanceID).Emit(Index).Emit(Value);
            else
                output.EmitFourCC("STA-"u8).EmitActor(InstanceID).Emit(Index);
        }
    }

    public Event<Actor, int> IncomingEffectAdd = new();
    public Event<Actor, int> IncomingEffectRemove = new();
    public sealed record class OpIncomingEffect(ulong InstanceID, int Index, ActorIncomingEffect Value) : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor)
        {
            ref readonly var prev = ref actor.IncomingEffects[Index];
            var prevSeq = prev.GlobalSequence;
            var prevIdx = prev.TargetIndex;
            if (prevSeq != 0 && (prevSeq != Value.GlobalSequence || prevIdx != Value.TargetIndex))
            {
                if (prev.Effects.AnyOfType(ActionEffectType.Knockback, ActionEffectType.AttractCustom3))
                    RemoveConfirmed<PendingEffect, KnockbackHeader>(actor.PendingKnockbacks, prevSeq, prevIdx);
                ws.Actors.IncomingEffectRemove.Fire(actor, Index);
            }
            actor.IncomingEffects[Index] = Value;
            if (Value.GlobalSequence != 0)
            {
                if (prev.Effects.AnyOfType(ActionEffectType.Knockback, ActionEffectType.AttractCustom3))
                    actor.PendingKnockbacks.Add(new(Value.GlobalSequence, Value.TargetIndex, Value.SourceInstanceId, ws.FutureTime(3d))); // note: sometimes effect can never be applied (eg if source dies shortly after actioneffect), so we need a timeout
                ws.Actors.IncomingEffectAdd.Fire(actor, Index);
            }
        }
        public override void Write(ReplayRecorder.Output output)
        {
            if (Value.GlobalSequence != 0)
                output.EmitFourCC("AIE+"u8).EmitActor(InstanceID).Emit(Index).Emit(Value.GlobalSequence).Emit(Value.TargetIndex).EmitActor(Value.SourceInstanceId).Emit(Value.Action).Emit(Value.Effects);
            else
                output.EmitFourCC("AIE-"u8).EmitActor(InstanceID).Emit(Index);
        }
    }

    // TODO: this should really be an actor field, but I have no idea what triggers icon clear...
    public Event<Actor, uint, ulong> IconAppeared = new();
    public sealed record class OpIcon(ulong InstanceID, uint IconID, ulong TargetID) : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor) => ws.Actors.IconAppeared.Fire(actor, IconID, TargetID);
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("ICON"u8).EmitActor(InstanceID).Emit(IconID).EmitActor(TargetID);
    }

    // TODO: this should be an actor field (?)
    public Event<Actor, ushort> EventObjectStateChange = new();
    public sealed record class OpEventObjectStateChange(ulong InstanceID, ushort State) : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor) => ws.Actors.EventObjectStateChange.Fire(actor, State);
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("ESTA"u8).EmitActor(InstanceID).Emit(State, "X4");
    }

    // TODO: this should be an actor field (?)
    public Event<Actor, ushort, ushort> EventObjectAnimation = new();
    public sealed record class OpEventObjectAnimation(ulong InstanceID, ushort Param1, ushort Param2) : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor) => ws.Actors.EventObjectAnimation.Fire(actor, Param1, Param2);
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("EANM"u8).EmitActor(InstanceID).Emit(Param1, "X4").Emit(Param2, "X4");
    }

    // TODO: this needs more reversing...
    public Event<Actor, ushort> PlayActionTimelineEvent = new();
    public sealed record class OpPlayActionTimelineEvent(ulong InstanceID, ushort ActionTimelineID) : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor) => ws.Actors.PlayActionTimelineEvent.Fire(actor, ActionTimelineID);
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("PATE"u8).EmitActor(InstanceID).Emit(ActionTimelineID, "X4");
    }

    public Event<Actor, ushort> EventNpcYell = new();
    public sealed record class OpEventNpcYell(ulong InstanceID, ushort Message) : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor) => ws.Actors.EventNpcYell.Fire(actor, Message);
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("NYEL"u8).EmitActor(InstanceID).Emit(Message);
    }

    public Event<Actor> EventOpenTreasure = new();
    public sealed record class OpEventOpenTreasure(ulong InstanceID) : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor) => ws.Actors.EventOpenTreasure.Fire(actor);
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("OPNT"u8).EmitActor(InstanceID);
    }

    // 和 EventOpenTreasure（開寶箱封包）分開發：深層迷宮要知道是哪一種訊號先到，才不會把小地圖那一格扣兩次。
    public Event<Actor> TreasureFlagOpened = new();
    public sealed record class OpTreasureFlagOpened(ulong InstanceID) : Operation(InstanceID)
    {
        protected override void ExecActor(WorldState ws, Actor actor)
        {
            if (actor.IsTreasureFlagOpened)
                return;
            actor.IsTreasureFlagOpened = true;
            ws.Actors.TreasureFlagOpened.Fire(actor);
        }
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("OPNF"u8).EmitActor(InstanceID);
    }
}
