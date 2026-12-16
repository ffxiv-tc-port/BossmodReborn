namespace BossMod.AI;

[ConfigDisplay(Name = "AI configuration (AI is very experimental, use at your own risk!)", Order = 7)]
sealed class AIConfig : ConfigNode
{
    [PropertyDisplay("Enable AI automatically when the plugin loads", tooltip: "Starts AI in follow mode (using the configured follow slot) as soon as party/world data is available after plugin load, instead of starting idle and requiring a manual /bmrai on or UI toggle every session.")]
    public bool AutoEnableOnLoad = true;

    [PropertyDisplay("Show status in DTR bar")]
    public bool ShowDTR = false;

    [PropertyDisplay("Show AI interface")]
    public bool DrawUI = false;

    [PropertyDisplay("Focus target master")]
    public bool FocusTargetMaster = false;

    [PropertyDisplay("Broadcast keypresses to other windows", tooltip: "Can cause hitching on some computers. Only enable it if it is actually needed! It is only useful for multiboxers.")]
    public bool BroadcastToSlaves = false;

    [PropertyDisplay("Follow party slot")]
    public int FollowSlot = 0;

    [PropertyDisplay("Forbid actions")]
    public bool ForbidActions = false;

    // 🔴 預設 false（opt-in）。BMR 的新設定欄位預設值會直接落到既有使用者身上，
    //    而有人是靠 BMR 的自動循環打一般副本的 —— 預設 true 會讓他們在深牢以外靜默停火。
    [PropertyDisplay("Only use the autorotation preset inside deep dungeons",
        tooltip: "The AI keeps doing movement, dodging and targeting everywhere, but only presses rotation actions while you are inside a deep dungeon.\n\nUse this when another plugin handles your rotation in normal content and you only want BMR to take over in deep dungeons.")]
    public bool AutorotOnlyInDeepDungeon = false;

    [PropertyDisplay("Manual targeting")]
    public bool ManualTarget = false;

    [PropertyDisplay("Forbid movement")]
    public bool ForbidMovement = false;

    [PropertyDisplay("Follow during combat")]
    public bool FollowDuringCombat = false;

    [PropertyDisplay("Follow during active boss module")]
    public bool FollowDuringActiveBossModule = false;

    [PropertyDisplay("Follow out of combat")]
    public bool FollowOutOfCombat = false;

    [PropertyDisplay("Follow target")]
    public bool FollowTarget = false;

    [PropertyDisplay("Desired positional when following target")]
    [PropertyCombo(["Any", "Flank", "Rear", "Front"])]
    public Positional DesiredPositional = Positional.Any;

    [PropertyDisplay("Max distance to slot")]
    public float MaxDistanceToSlot = 1f;

    [PropertyDisplay("Max distance to target")]
    public float MaxDistanceToTarget = 2.6f;

    [PropertyDisplay("Minimum distance to hitbox")]
    public float MinDistance = default;

    [PropertyDisplay("Preferred distance to forbidden zones")]
    public float PreferredDistance = default;

    [PropertyDisplay("Extra safety margin in Gold Saucer minigames", tooltip: "Adds extra distance-from-danger buffer on top of \"Preferred distance to forbidden zones\", so the AI stands further into a safe zone when there's room to spare instead of hugging the edge of danger.\nOnly applies in Gold Saucer minigames - never in dungeons/trials/raids, where positioning still needs to stay precise.")]
    public float CasualSafetyMargin = default;

    [PropertyDisplay("Enable auto AFK", tooltip: "Enables auto AFK if out of combat. While AFK AI will not use autorotation or target anything")]
    public bool AutoAFK = false;

    [PropertyDisplay("Auto AFK timer", tooltip: "Time in seconds out of combat until AFK mode enables. Any movement will reset timer or disable AFK mode if already active.")]
    public float AFKModeTimer = 10f;

    [PropertyDisplay("Disable loading obstacle maps", tooltip: "Might be required to be enabled for some some content such as deep dungeons.")]
    public bool DisableObstacleMaps = false;

    [PropertyDisplay("Movement decision delay", tooltip: "Only change this at your own risk and keep this value low! Too high and it won't move in time for some mechanics. Make sure to readjust the value for different content.")]
    public double MoveDelay = default;

    [PropertyDisplay("Idle while mounted")]
    public bool ForbidAIMovementMounted = false;

    [PropertyDisplay("Stay within arena bounds", tooltip: "When following, do not move outside the current arena/pathfind map boundary (useful in boss modules to prevent walking out of the arena)")]
    public bool StayWithinArenaBounds = true;

    [PropertyDisplay("Treat all forbidden zones as immediate", tooltip: "Never move into an AOE zone even if you could pass through before it activates; safer but may reduce uptime")]
    public bool AvoidFutureAOEs = false;

    [PropertyDisplay("Plan dodges for the next AOEs of a chain", tooltip: "When a module announces what comes next (for example a circle followed by a donut a couple of seconds later), prefer safe spots from which the next safe area can still be reached in time. Turn off to only consider AOEs that are already marked dangerous.")]
    public bool DodgeLookahead = true;

    [PropertyDisplay("Plan dodges for the not-yet-shown part of moving AOE lines", tooltip: "Moving AOE lines (\"exaflares\") only show their next few explosions; the rest of each line is passed to dodge planning as well, so the AI prefers stepping across into already-exploded ground or sideways out of the line instead of retreating along it and being chased. Requires 'Plan dodges for the next AOEs of a chain'.\nTurn off to only consider the shown explosions (previous behavior).")]
    public bool ExaflareLookahead = true;

    [PropertyDisplay("24-player raids: no extra margin around other players' spread markers", tooltip: "In 24-player alliance raids (while the other two parties are in the alliance), the AI keeps out of other players' spread markers by their actual radius instead of radius + 1 yalm, so two dozen spread circles do not fill up the arena. When you have a spread marker yourself, you still keep the extra yalm away from everyone else. Content with 8 players or fewer is not affected.\nTurn off to keep the extra yalm everywhere (previous behavior).")]
    public bool AllianceNoExtraOtherSpread = true;

    [PropertyDisplay("Stretch other players' spread markers in the direction they are moving", tooltip: "While another player with a spread marker is moving, the AI treats their circle as stretched up to 1.5 seconds ahead along their path (never behind them), so it prefers slipping past behind them instead of retreating the same way and being chased. The stretch shrinks back to the plain circle during the last second before it goes off.\nAlso holds a hard cast when such a circle is expected to reach you before the cast finishes, so the cast is not started and then cancelled.\nTurn off to use the plain circle at their current position and not hold casts for it (previous behavior).")]
    public bool AllySpreadLead = true;

    [PropertyDisplay("Hold casts before a knockback or pull that will move you", tooltip: "When a boss module shows a knockback or pull that will move you (you are inside its area and no knockback-prevention effect covers it) and it goes off before a hard cast would finish, the cast is held until afterwards instead of being interrupted by the knockback.\nTurn off to ignore upcoming knockbacks when deciding whether a cast fits (previous behavior).")]
    public bool CastYieldForKnockback = true;

    [PropertyDisplay("Dodge timing safety cushion (seconds)", tooltip: "How many seconds before a mechanic actually resolves the AI still treats it as \"safe to be in\" for pathfinding purposes. Lower = dodges later/closer to the last safe moment (more uptime, less margin for lag/hitching). Higher = dodges earlier/more conservatively. Default is 1s; try 0.1-0.2 for aggressive uptime, only if you trust your connection and this fight's pathfinding.")]
    [PropertySlider(0f, 2f)]
    public float ActivationTimeCushion = Pathfinding.NavigationDecision.ActivationTimeCushion;

    [PropertyDisplay("Keep the order of danger zones when already in a hurry", tooltip: "While you stand in a danger zone that goes off within the dodge timing safety cushion, the cushion treats every zone going off within it as already going off, so the pathfinder cannot tell a zone hitting in 0.3 seconds from one hitting in 1.9 seconds and may walk through the earlier one.\nOn: such zones keep at least a quarter of their real remaining time, so the path avoids the ones that go off first. Only zones going off within about 1.33 times the cushion are affected; everything else is identical. In those moments cast cancel and cast hold deadlines also come slightly later (still before the zone actually goes off).\nOnly applies while the AI itself is moving your character, not the preset's automatic movement.\nOff = previous behavior.")]
    public bool KeepUrgentZoneOrder = false;

    [PropertyDisplay("Separate dodge cushion while casting", tooltip: "Use the cushion below instead of the dodge timing safety cushion only when deciding whether to cancel a hard cast that is already being cast, or to let movement interrupt it. Which way to dodge and when to start moving while not casting stay on the main cushion.\nOnly applies while the AI itself is moving your character; while the preset's automatic movement is in control, casts are handled as before. A value at or above the main cushion changes nothing; a lower value only makes cancels fewer, never more.\nOff = casts use the main cushion too (previous behavior).")]
    public bool SeparateCastCushion = false;

    [PropertyDisplay("Dodge cushion while casting (seconds)", tooltip: "How many seconds before a mechanic resolves the AI treats it as resolved when deciding whether a cast already in progress can still finish before walking out. Lower = finishes more casts and leaves later (less margin for lag).")]
    [PropertyDependsOn(nameof(SeparateCastCushion))]
    [PropertySlider(0f, 2f)]
    public float CastActivationTimeCushion = Pathfinding.NavigationDecision.ActivationTimeCushion;

    [PropertyDisplay("Keep walking after leaving a danger zone (yalms)", tooltip: "After the AI walks out of a danger zone it was standing in, keep going the same way until this far from the nearest danger-zone edge instead of stopping right on the edge, so a zone that grows or a next wave next to it does not push you again.\nStops early if the spot ahead is outside the arena, inside or closer to a danger zone, or lower on the boss module's positioning hints; never while casting. Only applies while the AI itself is moving your character, not the preset's automatic movement.\n0 = stop at the edge (previous behavior).")]
    [PropertySlider(0f, 3f)]
    public float DodgeCommitDistance = 0f;

    [PropertyDisplay("Start dodging right away while a cast is being held", tooltip: "When a hard cast is being held because it would not finish before you have to walk out, start walking out right away instead of waiting for the movement urgency threshold, since the cast cannot be used meanwhile anyway.\nOnly applies while the AI itself is moving your character; has no effect when the movement urgency threshold is 0.\nOff = keep standing until the urgency threshold is reached (previous behavior).")]
    public bool MoveWhileCastHeld = false;

    [PropertyDisplay("Return to pre-dodge position", tooltip: "After a forced dodge is over, try to walk back to the spot you were standing at right before it started, for better uptime/positioning. Abandoned immediately if that spot is currently inside a forbidden zone or outside the arena bounds.")]
    public bool ReturnToPreDodgePosition = false;

    [PropertyDisplay("Return to pre-dodge position timeout (seconds)", tooltip: "How long to keep trying to walk back to the pre-dodge position before giving up and letting normal positioning take over.")]
    [PropertySlider(0.5f, 15f)]
    public float ReturnToPreDodgePositionTimeout = 4f;

    [PropertyDisplay("Movement urgency threshold (seconds)", tooltip: "The pathfinder often finds a marginally \"safer\" spot to stand at the moment a new AOE telegraph appears, even though there's no need to move yet. This keeps the AI standing still (for uptime) until fewer than this many seconds of safety margin remain, instead of relocating right away. Does not delay movement that's actually needed to stay in range of your target/master.")]
    [PropertySlider(0f, 3f)]
    public float MovementUrgencyThreshold = 0f;

    [PropertyDisplay("Pathfinding reversal debounce", tooltip: "When the pathfinder suddenly wants to go the opposite way (for example around the left side of a danger zone instead of the right), keep going the previous way until the new direction has held for the time below. Switches immediately whenever the previous way, or the path to it, is no longer safe.\nHelps with standing in place while the route flips between two sides. It does not fix running into walls or wobbling on the spot after arriving.")]
    public bool NavigationReversalDebounce = false;

    [PropertyDisplay("Pathfinding reversal debounce: delay (seconds)", tooltip: "How long a route in the opposite direction has to keep winning before the AI switches to it.")]
    [PropertySlider(0.1f, 1f)]
    public float NavigationReversalDelay = 0.3f;

    [PropertyDisplay("Arrival hold (no wobbling on the spot)", tooltip: "Automatic movement only gives the game a direction and the game always walks at full speed, so near the destination a frame can overshoot it and the next frame walks back - the character wobbles on the spot. With this on, once the destination is reached (or is within two frames of walking) the AI stops, and only starts again when the destination moves further away than the distance below.\nNever holds while you are inside or within 0.5 yalms of any danger zone; then it moves exactly as with this off. Applies to the AI and to the \"automatic movement\" module of a preset.")]
    public bool ArrivalHold = false;

    [PropertyDisplay("Arrival hold: distance before moving again (yalms)", tooltip: "After arriving, the destination has to be further away than this before the AI walks again. This is also the most you can end up standing away from the exact spot.")]
    [PropertySlider(0.2f, 1f)]
    public float ArrivalHoldDistance = 0.3f;

    // 預設開是使用者裁的；只發提示、不改移動。
    [PropertyDisplay("Pause key: warn when the danger under you is about to go off", tooltip: "While the \"pause automatic movement\" key (Action tweaks) is held and the AI works out that you have to start moving out of the danger zone under you within the time below, prints one short line in chat. Once per key press: let go and press again to be warned again.\nOnly a warning - nothing about movement changes. Needs the AI to be on.")]
    public bool PauseKeyDangerNotice = true;

    // 預設開是使用者裁的（暫停鍵兼用在 Alt+Tab）。
    [PropertyDisplay("Pause key: ignore it when the danger under you is about to go off", tooltip: "While the \"pause automatic movement\" key (Action tweaks) is held and the AI works out that you have to start moving out of the danger zone under you within the time below, the key is ignored and the AI dodges as usual, dash dodge included.\nOnce it has started dodging it keeps going until the spot under you is safe again, then the key pauses movement again as long as it is still held. Your own movement input always wins. Needs the AI to be on; the deep dungeon \"Walk to room\" route stays paused.")]
    public bool PauseKeyYieldsToDanger = true;

    [PropertyDisplay("Pause key: danger threshold (seconds)", tooltip: "How soon you have to start moving out of the danger zone under you, following the AI's own escape route, before the pause key options above react. It is the same deadline the AI uses to decide whether a cast still fits before you have to move.")]
    [PropertySlider(0.2f, 3f)]
    public float PauseKeyDangerSeconds = 1f;

    [PropertyDisplay("Squadron commands: order squadron members onto mechanic targets", tooltip: "Only in Squadron Command Missions, and only for bosses whose module names a target for the squadron (for example adds that explode if left alive). When fewer than two squadron members attack that target for 1.5 seconds, issues the \"Engage\" order on it. Never changes your own target.\nWorks whether or not the AI is enabled. Never issues Disengage, Re-engage or the squadron limit break.")]
    public bool SquadronCommands = true;

    [PropertyDisplay("Let other plugins ask the AI to walk into casting range / line of sight", tooltip: "When another plugin (for example WrathCombo) cannot use an action because you are too far from the target or cannot see it, it can ask the AI to walk you to a spot within range (and, if asked, with line of sight). The request only nudges the AI's choice between equally safe spots: dodging danger and the boss module's own positioning always come first, and it never starts walking while you are casting.\nThe request ends by itself a few seconds after the other plugin stops asking. Needs the AI to be on. Line of sight is an approximation based on terrain around the target.")]
    public bool ExternalApproachRequests = true;

    public string? AIAutorotPresetName;

    // 執行期解析用這個：其他插件的覆寫優先；存檔、AI 視窗的下拉選單、/bmrai 看的仍是上面的使用者值。
    public string? AIAutorotPresetNameEffective => TransientConfigOverrides.AIAutorotPresetName is { } o ? o.Value : AIAutorotPresetName;
}
