namespace BossMod.Components;

// generic 'shared tankbuster' component; assumes only 1 concurrent cast is active
// TODO: revise and improve (track invuln, ai hints, num stacked tanks?)
public class GenericSharedTankbuster(BossModule module, uint aid, AOEShape shape, bool originAtTarget = false) : CastCounter(module, aid)
{
    public readonly AOEShape Shape = shape;
    public readonly bool OriginAtTarget = originAtTarget;
    protected Actor? Source;
    protected Actor? Target;
    protected DateTime Activation;

    public bool Active => Source != null;

    // circle shapes typically have origin at target
    public GenericSharedTankbuster(BossModule module, uint aid, float radius) : this(module, aid, new AOEShapeCircle(radius), true) { }

    // 神聖領域、死鬥、行屍走肉、死而不僵、超火流星、失傳卓異
    private static readonly uint[] InvulnStatuses = [82u, 409u, 810u, 811u, 1836u, 2564u];

    public static bool IsInvulnerableAt(Actor actor, DateTime time)
    {
        var statuses = actor.Statuses;
        for (var i = 0; i < statuses.Length; ++i)
        {
            ref readonly var s = ref statuses[i];
            if (s.ID != 0u && Array.IndexOf(InvulnStatuses, s.ID) >= 0 && s.ExpireAt > time)
                return true;
        }
        return false;
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (Target == null)
            return;
        if (Target == actor)
        {
            // 只收掉文字提示；AI 仍照舊讓另一位坦克來分擔（多擋一下無害）
            if (IsInvulnerableAt(actor, Activation))
                return;
            var otherTanksInAOE = false;
            var party = Raid.WithoutSlot();
            var len = party.Length;
            for (var i = 0; i < len; ++i)
            {
                ref readonly var a = ref party[i];
                if (a != actor && a.Role == Role.Tank && InAOE(a))
                {
                    otherTanksInAOE = true;
                    break;
                }
            }
            hints.Add(Loc.T("Stack with other tanks or press invuln!"), !otherTanksInAOE);
        }
        else if (actor.Role == Role.Tank)
        {
            hints.Add(Loc.T("Stack with tank!"), !InAOE(actor));
        }
        else
        {
            hints.Add(Loc.T("GTFO from tank!"), InAOE(actor));
        }
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (Source != null && Target != null && Target != actor)
        {
            if (actor.Role == Role.Tank)
            {
                hints.AddForbiddenZone(OriginAtTarget ? Shape.InvertedDistance(Target.Position, Target.Rotation) : Shape.InvertedDistance(Source.Position, Angle.FromDirection(Target.Position - Source.Position)), Activation);
            }
            else
            {
                hints.AddForbiddenZone(OriginAtTarget ? Shape.Distance(Target.Position, Target.Rotation) : Shape.Distance(Source.Position, Angle.FromDirection(Target.Position - Source.Position)), Activation);
            }
        }
        else if (Source != null && Target != null && Target == actor && Shape is AOEShapeCircle circle)
        {
            var radius = circle.Radius;
            var party = Raid.WithoutSlot();
            var len = party.Length;
            for (var i = 0; i < len; ++i)
            {
                var p = party[i];
                if (p.Role != Role.Tank && p != Target)
                {
                    hints.AddForbiddenZone(ShapeDistance.Circle(p.Position, radius), Activation);
                }
            }
        }
        if (Source != null)
        {
            BitMask predictedDamage = default;
            var party = Raid.WithSlot();
            var len = party.Length;
            for (var i = 0; i < len; ++i)
            {
                ref readonly var p = ref party[i];
                if (p.Item2.Role == Role.Tank)
                {
                    predictedDamage.Set(p.Item1);
                }
            }
            if (predictedDamage != default)
            {
                hints.AddPredictedDamage(predictedDamage, Activation, AIHints.PredictedDamageType.Tankbuster, WatchedAction);
            }
        }
    }

    public override PlayerPriority CalcPriority(int pcSlot, Actor pc, int playerSlot, Actor player, ref uint customColor) => Target == player ? PlayerPriority.Interesting : PlayerPriority.Irrelevant;

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        if (Source != null && Target != null && pc.Role == Role.Tank)
        {
            if (OriginAtTarget)
                Shape.Outline(Arena, Target, Target == pc ? default : Colors.Safe);
            else
                Shape.Outline(Arena, Source.Position, Angle.FromDirection(Target.Position - Source.Position), Target == pc ? default : Colors.Safe);
        }
    }

    public override void DrawArenaBackground(int pcSlot, Actor pc)
    {
        if (Source != null && Target != null && pc.Role != Role.Tank)
        {
            if (OriginAtTarget)
                Shape.Draw(Arena, Target);
            else
                Shape.Draw(Arena, Source.Position, Angle.FromDirection(Target.Position - Source.Position));
        }
    }

    private bool InAOE(Actor actor) => Source != null && Target != null && (OriginAtTarget ? Shape.Check(actor.Position, Target) : Shape.Check(actor.Position, Source.Position, Angle.FromDirection(Target.Position - Source.Position)));
}

// shared tankbuster at cast target
public class CastSharedTankbuster(BossModule module, uint aid, AOEShape shape, bool originAtTarget = false) : GenericSharedTankbuster(module, aid, shape, originAtTarget)
{
    public CastSharedTankbuster(BossModule module, uint aid, float radius) : this(module, aid, new AOEShapeCircle(radius), true) { }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == WatchedAction)
        {
            Source = caster;
            Target = WorldState.Actors.Find(spell.TargetID);
            Activation = Module.CastFinishAt(spell);
        }
    }

    public override void OnCastFinished(Actor caster, ActorCastInfo spell)
    {
        if (caster == Source)
            Source = Target = null;
    }
}

// shared tankbuster at icon
public class IconSharedTankbuster(BossModule module, uint iconId, uint aid, AOEShape shape, float activationDelay = 5.1f, bool originAtTarget = false) : GenericSharedTankbuster(module, aid, shape, originAtTarget)
{
    public IconSharedTankbuster(BossModule module, uint iconId, uint aid, float radius, float activationDelay = 5.1f) : this(module, iconId, aid, new AOEShapeCircle(radius), activationDelay, true) { }

    public virtual Actor? BaitSource(Actor target) => Module.PrimaryActor;

    public override void OnEventIcon(Actor actor, uint iconID, ulong targetID)
    {
        if (iconID == iconId)
        {
            Source = BaitSource(actor);
            Target = actor;
            Activation = WorldState.FutureTime(activationDelay);
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        base.OnEventCast(caster, spell);
        if (spell.Action.ID == WatchedAction)
            Source = Target = null;
    }
}
