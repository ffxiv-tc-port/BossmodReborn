namespace BossMod.RealmReborn.Dungeon.D24TamTaraHard.D242SpareBody;

public enum OID : uint
{
    Boss = 0xBED, // R1.0
    PaiyoReiyo = 0xBEE, // R0.5
    NamelessSpirit = 0xBEB, // R1.0
    NamelessSoul = 0xBEC, // R2.0
    CloudcoverVoidzone = 0x1E963D // R0.5
}

public enum AID : uint
{
    AutoAttack = 1461, // Boss->player, no cast, single-target
    IronJustice1 = 2396, // Boss->self, no cast, range 8+R 120-degree cone
    IronJustice2 = 2320, // Boss->self, no cast, range 8+R 120-degree cone
    Cloudcover = 2397, // Boss->location, 3.0s cast, range 6 circle
    BlackNebula = 2398, // Boss->self, 2.5s cast, range 50+R circle
    SoulBurst = 2399, // NamelessSoul->self, no cast, range 12 circle
    SpiritBurst = 2400, // NamelessSpirit->self, no cast, range 6 circle
    SoulCharge = 2401 // NamelessSoul->Boss, no cast, single-target
}

sealed class IronJustice(BossModule module) : Components.Cleave(module, (uint)AID.IronJustice1, new AOEShapeCone(9.5f, 60f.Degrees()));
sealed class Cloudcover(BossModule module) : Components.SimpleAOEs(module, (uint)AID.Cloudcover, 6f);
sealed class BlackNebula(BossModule module) : Components.RaidwideCast(module, (uint)AID.BlackNebula);
sealed class CloudcoverVoidzone(BossModule module) : Components.Voidzone(module, 4f, m => m.Enemies((uint)OID.CloudcoverVoidzone).Where(z => z.EventState != 7));

// 靈魂碰到帕伊尤・雷伊尤會讓首領變強 ⇒ 其他人用身體先擋掉；首領面前的順劈會掃到他，坦克把首領拉遠。
sealed class ProtectPaiyoReiyo(BossModule module) : BossComponent(module)
{
    private readonly List<Actor> _paiyo = module.Enemies((uint)OID.PaiyoReiyo);
    private readonly List<Actor> _spirits = module.Enemies((uint)OID.NamelessSpirit);
    private readonly List<Actor> _souls = module.Enemies((uint)OID.NamelessSoul);

    private Actor? Paiyo => _paiyo.Count != 0 ? _paiyo[0] : null;
    private bool IsTank(Actor actor) => actor.InstanceID == Module.PrimaryActor.TargetID;

    private static bool AnyAlive(List<Actor> orbs)
    {
        var count = orbs.Count;
        for (var i = 0; i < count; ++i)
            if (!orbs[i].IsDeadOrDestroyed)
                return true;
        return false;
    }

    // 大靈魂的爆炸範圍大 ⇒ 只派最近的一個人去擋。
    private Actor? ClosestInterceptor(Actor orb)
    {
        Actor? best = null;
        var bestDist = float.MaxValue;
        foreach (var p in Raid.WithoutSlot(false, true, true))
        {
            var dist = (p.Position - orb.Position).LengthSq();
            if (dist < bestDist && !IsTank(p))
            {
                bestDist = dist;
                best = p;
            }
        }
        return best;
    }

    public override void AddGlobalHints(GlobalHints hints)
    {
        if (AnyAlive(_spirits) || AnyAlive(_souls))
            hints.Add(Loc.T("Intercept the orbs before they reach Paiyo Reiyo!"));
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (IsTank(actor) && Paiyo is { } paiyo && Module.PrimaryActor.Position.InCircle(paiyo.Position, 10f))
            hints.Add(Loc.T("Pull the boss away from Paiyo Reiyo!"));
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (Paiyo is not { } paiyo)
            return;
        hints.SetPriority(paiyo, AIHints.Enemy.PriorityForbidden);
        if (IsTank(actor))
        {
            hints.AddForbiddenZone(ShapeDistance.Circle(paiyo.Position, 13f), DateTime.MaxValue);
            return;
        }
        Intercept(_spirits, 1.5f, false);
        Intercept(_souls, 2f, true);

        void Intercept(List<Actor> orbs, float radius, bool onlyClosest)
        {
            var count = orbs.Count;
            for (var i = 0; i < count; ++i)
            {
                var orb = orbs[i];
                if (orb.IsDeadOrDestroyed || onlyClosest && ClosestInterceptor(orb) != actor)
                    continue;
                var toPaiyo = paiyo.Position - orb.Position;
                hints.GoalZones.Add(hints.GoalSingleTarget(orb.Position + toPaiyo.Normalized(), radius, Math.Max(1f, 20f - toPaiyo.Length())));
            }
        }
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        Arena.Actor(Paiyo, Colors.Vulnerable, true);
        Arena.Actors(_spirits, Colors.Object);
        Arena.Actors(_souls, Colors.Object);
        var count = _souls.Count;
        for (var i = 0; i < count; ++i)
            if (!_souls[i].IsDeadOrDestroyed)
                Arena.AddCircle(_souls[i].Position, 12f, Colors.Danger);
    }
}

sealed class D242SpareBodyStates : StateMachineBuilder
{
    public D242SpareBodyStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<IronJustice>()
            .ActivateOnEnter<Cloudcover>()
            .ActivateOnEnter<BlackNebula>()
            .ActivateOnEnter<CloudcoverVoidzone>()
            .ActivateOnEnter<ProtectPaiyoReiyo>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}

// 沒有錄影：場地＝碰撞地板裡放得下的最大圓（比房間小，保守側）。
[ModuleInfo(BossModuleInfo.Maturity.Contributed, Contributors = "LTS (ported from upstream), ffxiv-tc-port", GroupType = BossModuleInfo.GroupType.CFC, GroupID = 24, NameID = 2855)]
public sealed class D242SpareBody(WorldState ws, Actor primary) : BossModule(ws, primary, new(88f, -41.5f), new ArenaBoundsCircle(19f));
