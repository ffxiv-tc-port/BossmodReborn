namespace BossMod.Heavensward.Alliance.A24Ozma;

class A24OzmaStates : StateMachineBuilder
{
    public A24OzmaStates(BossModule module) : base(module)
    {
        // 首領消失後人還在主場地或分割／奧斯瑪之影那一區時，要等全隊與首領都脫戰、奧斯瑪之影也清掉才算團滅結束（同上游）；離開這些區域或離開副本就結束。
        bool IsWipedOrLeftRaid()
        {
            if (module.WorldState.CurrentCFCID != 168u)
                return true;
            if (module.Raid.Player() is { } player && !(player.Position.InSquare(new(300f, 265f), 80f) || player.Position.InSquare(new(280f, -404.5f), 40f)))
                return true;
            foreach (var p in module.Raid.WithoutSlot(false, true, true))
                if (p.InCombat)
                    return false;
            foreach (var b in module.Enemies((uint)OID.Boss))
                if (b.InCombat)
                    return false;
            foreach (var s in module.Enemies((uint)OID.Ozmashade))
                if (!s.IsDeadOrDestroyed)
                    return false;
            return true;
        }
        bool AnyBossDead()
        {
            foreach (var b in module.Enemies((uint)OID.Boss))
                if (b.IsDead)
                    return true;
            return false;
        }
        TrivialPhase()
            .ActivateOnEnter<ArenaChanges>()
            .ActivateOnEnter<MeteorImpact>()
            .ActivateOnEnter<HolyKB>()
            .ActivateOnEnter<Holy>()
            .ActivateOnEnter<AccelerationBomb>()
            .ActivateOnEnter<BlackHole>()
            .ActivateOnEnter<Assimilation>()
            .ActivateOnEnter<Meteor>()
            .ActivateOnEnter<MeteorStack>()
            .ActivateOnEnter<Tornado>()
            .ActivateOnEnter<FlareStar>()
            .ActivateOnEnter<Execration>()
            .ActivateOnEnter<OzmasphereOrbs>()
            .ActivateOnEnter<Adds>()
            .Raw.Update = () => module.PrimaryActor.IsDead || AnyBossDead() || (module.PrimaryActor.IsDestroyed && IsWipedOrLeftRaid());
    }
}
