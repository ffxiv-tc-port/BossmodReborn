namespace BossMod.Endwalker.Trial.T06Golbez;

// 兩個坦克頭上的標記：先連續四下半徑 4、最後一下半徑 6；以半徑 6 畫到最後一下打完。
sealed class VoidMeteor(BossModule module) : Components.GenericBaitAway(module, (uint)AID.VoidMeteorAOE, centerAtTarget: true, tankbuster: true)
{
    private static readonly AOEShapeCircle _shape = new(6f);

    public override void OnEventIcon(Actor actor, uint iconID, ulong targetID)
    {
        if (iconID == (uint)IconID.VoidMeteor)
            CurrentBaits.Add(new(Module.PrimaryActor, actor, _shape, WorldState.FutureTime(5.2d)));
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        base.OnEventCast(caster, spell);
        if (spell.Action.ID != (uint)AID.VoidMeteorAOE)
            return;
        for (var i = CurrentBaits.Count - 1; i >= 0; --i)
            if (CurrentBaits[i].Target.InstanceID == spell.MainTargetID)
                CurrentBaits.RemoveAt(i);
    }

    // 被點名的人死了就不會有最後一下：預計第一下之後 10 秒還在的清掉。
    public override void Update()
    {
        var cutoff = WorldState.FutureTime(-10d);
        for (var i = CurrentBaits.Count - 1; i >= 0; --i)
            if (CurrentBaits[i].Activation < cutoff)
                CurrentBaits.RemoveAt(i);
    }
}

// 被點名的人是擊退源，自己不被擊退。距離照錄影量約 10（極版是 13）。
sealed class DragonsDescent(BossModule module) : Components.GenericKnockback(module, (uint)AID.DragonsDescent)
{
    private Actor? _source;
    private DateTime _activation;

    public override ReadOnlySpan<Knockback> ActiveKnockbacks(int slot, Actor actor)
    {
        if (_source != null && _source != actor)
            return new Knockback[1] { new(_source.Position, 10f, _activation, ignoreImmunes: true) };
        return [];
    }

    public override void OnEventIcon(Actor actor, uint iconID, ulong targetID)
    {
        if (iconID == (uint)IconID.DragonsDescent)
        {
            _source = actor;
            _activation = WorldState.FutureTime(8.1d);
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        base.OnEventCast(caster, spell);
        if (spell.Action.ID == (uint)AID.DragonsDescent)
            _source = null;
    }
}

// 擊退源（之後也是黑炎俯衝的連線對象）不踩塔。
sealed class Explosion(BossModule module) : Components.GenericTowers(module)
{
    private BitMask _forbidden;

    public override void OnEventIcon(Actor actor, uint iconID, ulong targetID)
    {
        if (iconID != (uint)IconID.DragonsDescent)
            return;
        var slot = Raid.FindSlot(actor.InstanceID);
        if (slot < 0)
            return;
        _forbidden.Set(slot);
        var towers = CollectionsMarshal.AsSpan(Towers);
        for (var i = 0; i < towers.Length; ++i)
            towers[i].ForbiddenSoakers.Set(slot);
    }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        var minSoakers = MinSoakers(spell.Action.ID);
        if (minSoakers != 0)
            Towers.Add(new(spell.LocXZ, 4f, minSoakers, PartyState.MaxPartySize, _forbidden, Module.CastFinishAt(spell), actorID: caster.InstanceID));
    }

    public override void OnCastFinished(Actor caster, ActorCastInfo spell)
    {
        if (MinSoakers(spell.Action.ID) == 0)
            return;
        ++NumCasts;
        var id = caster.InstanceID;
        for (var i = Towers.Count - 1; i >= 0; --i)
            if (Towers[i].ActorID == id)
                Towers.RemoveAt(i);
        if (Towers.Count == 0)
            _forbidden = default;
    }

    // 33945 的人數沒有標示：錄影裡與三人塔同時出現、扣掉擊退源剩七人，假設要四人（多踩無害、少踩會全體大爆炸）。
    private static int MinSoakers(uint aid) => aid switch
    {
        (uint)AID.ExplosionQuad => 4,
        (uint)AID.ExplosionDouble => 2,
        (uint)AID.ExplosionTriple => 3,
        _ => 0
    };
}

// 連線期間照連線對象畫誘導；黑龍開始讀條後方向已定，改由 CauterizeAOE 照讀條畫。
sealed class Cauterize(BossModule module) : Components.GenericBaitAway(module, (uint)AID.Cauterize)
{
    private static readonly AOEShapeRect _shape = new(50f, 6f);

    public override void OnTethered(Actor source, ActorTetherInfo tether)
    {
        if (tether.ID == (uint)TetherID.Cauterize && WorldState.Actors.Find(tether.Target) is Actor target)
            CurrentBaits.Add(new(source, target, _shape, WorldState.FutureTime(8.3d)));
    }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.Cauterize)
            CurrentBaits.Clear();
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        base.OnEventCast(caster, spell);
        if (spell.Action.ID == (uint)AID.Cauterize)
            CurrentBaits.Clear();
    }
}

// 四面各四顆風球同時開始讀條、依序 4／7.5／11／14.5 秒判定：只畫下一波。
sealed class GaleSphere(BossModule module) : Components.GenericAOEs(module)
{
    public enum Side { S, E, N, W }

    private readonly List<Side> _sides = [];
    private readonly List<Actor>[] _spheres = [[], [], [], []];
    private int _wave;

    private static readonly AOEShapeRect _shape = new(30f, 2.5f);

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor)
    {
        if (_wave >= _spheres.Length)
            return [];
        var spheres = _spheres[_wave];
        var count = spheres.Count;
        var aoes = new AOEInstance[count];
        for (var i = 0; i < count; ++i)
        {
            var s = spheres[i];
            aoes[i] = new(_shape, s.Position.Quantized(), s.CastInfo?.Rotation ?? s.Rotation, Module.CastFinishAt(s.CastInfo));
        }
        return aoes;
    }

    public override void AddGlobalHints(GlobalHints hints)
    {
        if (_sides.Count > _wave)
            hints.Add($"Order: {string.Join(" -> ", _sides.Skip(_wave))}");
    }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        var order = CastOrder(spell.Action.ID);
        if (order < 0)
            return;
        // 新一輪開始：上一輪的波次與方向清掉
        if (_wave >= _spheres.Length)
        {
            _wave = 0;
            _sides.RemoveRange(0, Math.Min(_sides.Count, _spheres.Length));
        }
        _spheres[order].Add(caster);
    }

    public override void OnCastFinished(Actor caster, ActorCastInfo spell)
    {
        var order = CastOrder(spell.Action.ID);
        if (order < 0)
            return;
        _spheres[order].Remove(caster);
        ++NumCasts;
        if (order >= _wave)
            _wave = order + 1;
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        switch (spell.Action.ID)
        {
            case (uint)AID.GaleSpherePrepareN:
                _sides.Add(Side.N);
                break;
            case (uint)AID.GaleSpherePrepareE:
                _sides.Add(Side.E);
                break;
            case (uint)AID.GaleSpherePrepareW:
                _sides.Add(Side.W);
                break;
            case (uint)AID.GaleSpherePrepareS:
                _sides.Add(Side.S);
                break;
        }
    }

    private static int CastOrder(uint aid) => aid switch
    {
        (uint)AID.GaleSphereAOE1 => 0,
        (uint)AID.GaleSphereAOE2 => 1,
        (uint)AID.GaleSphereAOE3 => 2,
        (uint)AID.GaleSphereAOE4 => 3,
        _ => -1
    };
}

// 後續各格的讀條只是預告，真正的判定在預告讀條結束 2.9 秒後、沒有讀條；不照這個延後畫，預告一結束那格就會被當成安全。
sealed class VoidStardust(BossModule module) : Components.GenericAOEs(module)
{
    private readonly List<AOEInstance> _aoes = [];

    private static readonly AOEShapeCircle _shape = new(6f);

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor)
    {
        var count = _aoes.Count;
        if (count == 0)
            return [];
        var max = count > 12 ? 12 : count;
        var aoes = new AOEInstance[max];
        for (var i = 0; i < max; ++i)
        {
            var aoe = _aoes[i];
            aoes[i] = i < 2 && count > 2 ? aoe with { Color = Colors.Danger } : aoe;
        }
        return aoes;
    }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        switch (spell.Action.ID)
        {
            case (uint)AID.VoidStardustFirst:
                _aoes.Add(new(_shape, spell.LocXZ, spell.Rotation, Module.CastFinishAt(spell)));
                break;
            case (uint)AID.VoidStardustRestVisual:
                _aoes.Add(new(_shape, spell.LocXZ, spell.Rotation, Module.CastFinishAt(spell, 2.9d)));
                break;
        }
    }

    // 同一刻成對判定：照落點收掉對應的那一格，找不到才收最早的。
    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID is not ((uint)AID.VoidStardustFirst or (uint)AID.VoidStardustRestAOE))
            return;
        ++NumCasts;
        var count = _aoes.Count;
        if (count == 0)
            return;
        var pos = caster.Position;
        for (var i = 0; i < count; ++i)
        {
            if (_aoes[i].Origin.InCircle(pos, 1f))
            {
                _aoes.RemoveAt(i);
                return;
            }
        }
        _aoes.RemoveAt(0);
    }
}

// 兩條從場中心拉出的直線分攤，依標記順序相隔約 3 秒判定；被第一條打到會帶魔法受傷加重，所以每人只進一條。
// 不是被點名的人：固定跟第一次看到時離自己最近、還能進的那條，其餘的線當禁區。
sealed class EventideFall(BossModule module) : Components.GenericBaitStack(module)
{
    private static readonly AOEShapeRect _shape = new(50f, 3f);
    private readonly ulong[] _choice = new ulong[PartyState.MaxPartySize];

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        switch (spell.Action.ID)
        {
            case (uint)AID.EventideFallMarker:
                if (WorldState.Actors.Find(spell.MainTargetID) is Actor target)
                    CurrentBaits.Add(new(caster, target, _shape, WorldState.FutureTime(8.6d + 3d * CurrentBaits.Count)));
                break;
            case (uint)AID.EventideFallAOE:
                ++NumCasts;
                Resolve(spell);
                break;
        }
    }

    private void Resolve(ActorCastEvent spell)
    {
        var count = CurrentBaits.Count;
        if (count == 0)
            return;
        var index = 0;
        for (var i = 0; i < count; ++i)
        {
            var tid = CurrentBaits[i].Target.InstanceID;
            if (spell.Targets.Any(t => t.ID == tid))
            {
                index = i;
                break;
            }
        }
        CurrentBaits.RemoveAt(index);
        var baits = CollectionsMarshal.AsSpan(CurrentBaits);
        foreach (var t in spell.Targets)
        {
            var slot = Raid.FindSlot(t.ID);
            if (slot < 0)
                continue;
            for (var i = 0; i < baits.Length; ++i)
                baits[i].Forbidden.Set(slot);
        }
        if (CurrentBaits.Count == 0)
            Array.Clear(_choice);
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        var baits = CollectionsMarshal.AsSpan(CurrentBaits);
        var len = baits.Length;
        if (len == 0)
            return;
        var chosen = Choose(slot, actor, baits);
        BitMask damaged = default;
        for (var i = 0; i < len; ++i)
        {
            ref readonly var b = ref baits[i];
            var origin = b.Source.Position;
            var rot = b.Rotation;
            if (i != chosen)
            {
                hints.AddForbiddenZone(_shape.Distance(origin, rot), b.Activation);
            }
            else
            {
                if (b.Target != actor)
                    hints.AddForbiddenZone(_shape.InvertedDistance(origin, rot), b.Activation);
                damaged.Set(slot);
                hints.AddPredictedDamage(damaged, b.Activation, AIHints.PredictedDamageType.Shared);
            }
        }
    }

    private int Choose(int slot, Actor actor, ReadOnlySpan<Bait> baits)
    {
        var len = baits.Length;
        for (var i = 0; i < len; ++i)
            if (baits[i].Target == actor)
                return i;
        if (slot is >= 0 and < PartyState.MaxPartySize && _choice[slot] != 0)
        {
            for (var i = 0; i < len; ++i)
                if (baits[i].Target.InstanceID == _choice[slot])
                    return baits[i].Forbidden[slot] ? -1 : i;
        }
        var best = -1;
        var bestDist = float.MaxValue;
        for (var i = 0; i < len; ++i)
        {
            ref readonly var b = ref baits[i];
            if (b.Forbidden[slot])
                continue;
            var d = (b.Target.Position - actor.Position).LengthSq();
            if (d < bestDist)
            {
                bestDist = d;
                best = i;
            }
        }
        if (best >= 0 && slot is >= 0 and < PartyState.MaxPartySize)
            _choice[slot] = baits[best].Target.InstanceID;
        return best;
    }
}
