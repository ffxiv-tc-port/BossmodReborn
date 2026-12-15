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
// GenericKnockback 不給 AI 禁區：這裡自己把「被推 10 米後會出界」的位置列成禁區。
sealed class DragonsDescent(BossModule module) : Components.GenericKnockback(module, (uint)AID.DragonsDescent)
{
    private const float Distance = 10f;
    private Actor? _source;
    private DateTime _activation;

    public override ReadOnlySpan<Knockback> ActiveKnockbacks(int slot, Actor actor)
    {
        if (_source != null && _source != actor)
            return new Knockback[1] { new(_source.Position, Distance, _activation, ignoreImmunes: true) };
        return [];
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (_source == null || _source == actor)
            return;
        var origin = _source.Position;
        var module = Module;
        hints.AddForbiddenZone(p => module.InBounds(AwayFromSource(p, origin, Distance)) ? 1f : default, _activation);
    }

    // 漏掉擊退事件時的備援：預計擊退後 2 秒還在就清掉。
    public override void Update()
    {
        if (_source != null && WorldState.CurrentTime > _activation.AddSeconds(2d))
            _source = null;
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
            Towers.Add(new(spell.LocXZ, 4f, minSoakers, minSoakers, _forbidden, Module.CastFinishAt(spell), actorID: caster.InstanceID));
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

    // 上限＝下限：GenericTowers 把「人數 < 上限」當不足，上限放寬會讓 AI 不在兩座塔間分人。
    // 33945 沒有人數標示：錄影裡它與三人塔同時出現、扣掉擊退源剩七人，暫定四人（4 人踩過、沒失敗）。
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
    private DateTime _untethered; // default＝還連著或沒有誘導

    public override void OnTethered(Actor source, ActorTetherInfo tether)
    {
        if (tether.ID == (uint)TetherID.Cauterize && WorldState.Actors.Find(tether.Target) is Actor target)
        {
            CurrentBaits.Add(new(source, target, _shape, WorldState.FutureTime(8.3d)));
            _untethered = default;
        }
    }

    // 解除連線後黑龍約 0.1 秒內開始讀條；解除後 1 秒還沒讀條、或過了預計判定 2 秒，就清掉誘導。
    public override void OnUntethered(Actor source, ActorTetherInfo tether)
    {
        if (CurrentBaits.Count != 0)
            _untethered = WorldState.CurrentTime;
    }

    public override void Update()
    {
        if (CurrentBaits.Count == 0)
            return;
        var now = WorldState.CurrentTime;
        if (_untethered != default && now > _untethered.AddSeconds(1d) || now > CurrentBaits[0].Activation.AddSeconds(2d))
        {
            CurrentBaits.Clear();
            _untethered = default;
        }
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
        if (count == 0)
            return [];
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
        // 首領的風幻光球讀條＝新一輪：不論上一輪有沒有收齊事件，一律從頭算
        if (spell.Action.ID == (uint)AID.GaleSphere)
        {
            _wave = 0;
            _sides.Clear();
            foreach (var s in _spheres)
                s.Clear();
            return;
        }
        var order = CastOrder(spell.Action.ID);
        if (order < 0)
            return;
        // 備援：首領讀條沒收到時，上一輪四波都判定過才算新一輪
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

    // 漏掉判定事件時的備援：過了生效時間 1.5 秒還在的格子清掉。
    public override void Update()
    {
        var cutoff = WorldState.FutureTime(-1.5d);
        for (var i = _aoes.Count - 1; i >= 0; --i)
            if (_aoes[i].Activation < cutoff)
                _aoes.RemoveAt(i);
    }
}

// 兩條從場中心拉出的直線分攤，依標記順序相隔約 3 秒判定；被第一條打到會帶魔法受傷加重，所以每人只進一條。
// 不是被點名的人：兩條都點名後（或第一個點名後 0.5 秒）鎖定離自己最近、還能進的那條，其餘的線當禁區。
// 兩個點名不在同一幀到（錄影相隔約 0.05 秒），只看到第一條就鎖會讓所有人擠進第一條。
sealed class EventideFall(BossModule module) : Components.GenericBaitStack(module)
{
    private const int NumLines = 2;
    private static readonly AOEShapeRect _shape = new(50f, 3f);
    private readonly ulong[] _choice = new ulong[PartyState.MaxPartySize];
    private DateTime _firstMarker;
    private int _numMarkers;

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        switch (spell.Action.ID)
        {
            case (uint)AID.EventideFallMarker:
                if (_numMarkers == 0)
                    _firstMarker = WorldState.CurrentTime;
                if (WorldState.Actors.Find(spell.MainTargetID) is Actor target)
                    CurrentBaits.Add(new(caster, target, _shape, _firstMarker.AddSeconds(8.6d + 3d * _numMarkers)));
                ++_numMarkers;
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
            Reset();
    }

    // 漏掉判定事件時的備援：過了預計判定 2 秒還在的線清掉。
    public override void Update()
    {
        if (CurrentBaits.Count == 0)
            return;
        var cutoff = WorldState.FutureTime(-2d);
        for (var i = CurrentBaits.Count - 1; i >= 0; --i)
            if (CurrentBaits[i].Activation < cutoff)
                CurrentBaits.RemoveAt(i);
        if (CurrentBaits.Count == 0)
            Reset();
    }

    private void Reset()
    {
        Array.Clear(_choice);
        _numMarkers = 0;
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
        var settled = len >= NumLines || WorldState.CurrentTime > _firstMarker.AddSeconds(0.5d);
        if (best >= 0 && settled && slot is >= 0 and < PartyState.MaxPartySize)
            _choice[slot] = baits[best].Target.InstanceID;
        return best;
    }
}
