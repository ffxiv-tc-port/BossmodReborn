namespace BossMod.Dawntrail.Alliance.A22UltimaOmega;

sealed class MultiMissileSmall(BossModule module) : Components.SimpleAOEs(module, (uint)AID.MultiMissileSmall, 6f, riskyWithSecondsLeft: 1.5d);
sealed class MultiMissileBig(BossModule module) : Components.SimpleAOEs(module, (uint)AID.MultiMissileBig, 10f, riskyWithSecondsLeft: 2.5d);

sealed class CitadelSiege(BossModule module) : Components.GenericAOEs(module)
{
    private readonly List<AOEInstance> _aoes = new(2);
    private static readonly AOEShapeRect rect = new(48f, 5f);
    private ArenaBoundsRect? currentArena1Bounds;
    private WPos currentArena1Center;

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.CitadelSiege)
        {
            _aoes.Add(new(rect, spell.LocXZ, spell.Rotation, Module.CastFinishAt(spell)));
        }
    }

    public override void OnEventEnvControl(byte index, uint state)
    {
        switch (index)
        {
            case 0x19:
                switch (state)
                {
                    case 0x00020001u:
                        GenerateArenaBounds(0);
                        break;
                    case 0x00080004u:
                        Arena.Bounds = new ArenaBoundsRect(20f, 23.5f);
                        Arena.Center = A22UltimaOmega.ArenaCenter2;
                        break;
                }
                break;
            case 0x18:
                switch (state)
                {
                    case 0x00020001u:
                        GenerateArenaBounds(1);
                        break;
                    case 0x00200010u:
                        GenerateArenaBounds(2);
                        break;
                    case 0x00800040u:
                        GenerateArenaBounds(3);
                        break;
                    case 0x02000100u: // last part of the arena starts burning, ship explodes shortly after
                        _aoes.Clear();
                        break;
                }
                break;
        }
        void GenerateArenaBounds(int stage)
        {
            Arena.Bounds = currentArena1Bounds = new ArenaBoundsRect(20f - 5f * stage, 23.5f);
            Arena.Center = currentArena1Center = A22UltimaOmega.ArenaCenter1 - new WDir(5f * stage, default);
            if (_aoes.Count != 0)
            {
                _aoes.RemoveAt(0);
            }
        }
    }

    // the burning ship and the escape platform are shown one at a time, depending on which side of x=780 the player is
    // 在 Update 切而不是在畫雷達時切：AI 的尋路視窗取自模組場地，雷達沒畫時也要跟著換。
    public override void Update()
    {
        base.Update();
        if (Raid.Player() is not { } pc || currentArena1Bounds == null)
        {
            return;
        }
        var posX = pc.PosRot.X;
        var curBounds = Arena.Bounds == currentArena1Bounds;
        if (posX > 780f && !curBounds)
        {
            Arena.Bounds = currentArena1Bounds;
            Arena.Center = currentArena1Center;
        }
        else if (posX < 780f && curBounds)
        {
            Arena.Bounds = new ArenaBoundsRect(20f, 23.5f);
            Arena.Center = A22UltimaOmega.ArenaCenter2;
        }
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints) { }
}

sealed class CitadelSiegeHint(BossModule module) : Components.GenericAOEs(module)
{
    private AOEInstance[] _hint = [];
    private static readonly AOEShapeRect rect = new(47f, 2f);
    private readonly A22UltimaOmegaConfig _config = Service.Config.Get<A22UltimaOmegaConfig>();
    private bool active;

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => active && actor.PosRot.X > 780f ? _hint : [];

    public override void OnEventEnvControl(byte index, uint state)
    {
        if (index == 0x19)
        {
            switch (state)
            {
                case 0x00020001u:
                    _hint = [new(rect, new(782f, 776.5f), default, WorldState.FutureTime(20.5d), Colors.SafeFromAOE)];
                    active = true;
                    break;
                case 0x00080004u:
                    _hint = [];
                    active = false;
                    break;
            }
        }
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (active && actor.PosRot.X > 780f)
        {
            hints.Add(Loc.T("Go towards edge to escape platform!"), false);
        }
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (active && actor.PosRot.X > 780f)
        {
            if (_config.EscapeSlope)
            {
                hints.GoalZones.Add(EscapeSlope);
            }
            else
            {
                hints.GoalZones.Add(p => p.InRect(new WPos(782f, 800f), 2f, 23.5f) ? 99f : default);
            }
        }
    }

    // 長條外不能是平的：長條被飛彈圈隔開時，尋路只往比腳下權重高的格子走，平地＝原地不動。
    // 斜率 1.5／米要壓過閃避方向的後退懲罰；z 項只在平手時偏向場地中線，量級小於 x 項。
    private static float EscapeSlope(WPos p)
    {
        if (p.InRect(new WPos(782f, 800f), 2f, 23.5f))
        {
            return 99f;
        }
        return Math.Max(0f, 60f - 1.5f * (p.X - 784f)) - 0.25f * Math.Abs(p.Z - 800f);
    }
}
