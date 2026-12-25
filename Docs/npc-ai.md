# NPC AI and fights

A map of the code that makes NPCs think, move and fight. The scripts decide (`ZS_*` states, `B_*` reactions,
perceptions), C# runs their externals and the engine rules around them. Paths are under `Assets/Gothic-Core/Scripts/`
unless a module is named. Decisions: `Docs/adr/2026-10-31-npc-ai-port.md`.

## The loop

1. `Adapters/Npc/AiHandler` (one per NPC, Update): runs the state loop (`ZS_*` / `_Loop` / `_End`), the active
   perception tick (`ExecuteActivePerceptions`: ASSESSPLAYER, ASSESSENEMY, ASSESSFIGHTER, ASSESSBODY, ...) and the
   queue of animation actions.
2. The scripts call externals. `Domain/Vm/VmExternalDomain` registers them all and owns one domain per Gothic family:
   `VmAiExternalDomain` (`AI_*`), `VmNpcExternalDomain` (`Npc_*`), `VmNpcInventoryExternalDomain` (items, weapons,
   armor), `VmWorldExternalDomain` (`Wld_*`), `VmModelExternalDomain` (`Mdl_*`), `VmUiExternalDomain` (`Doc_*`,
   `Info_*`, `Log_*`, `Print*`), `VmUtilityExternalDomain` (`Hlp_*`, `Mob_*`, `Perc_*`, ...). Shared helpers:
   `VmExternalSupport`, `VmExternalGuard` (no exception crosses into the VM).
3. The external calls the service of its area, mostly `Services/Npc/NpcAiService`. `AI_*` externals queue an
   action from `Domain/Npc/Actions/AnimationActions/` into `NpcProperties.AnimationQueue`.
4. The daily routine (`Services/Npc/NpcRoutineService`, every game minute): when a visible NPC's routine entry changes
   (time or `Npc_ExchangeRoutine`) and its state belongs to the routine (`Vob.CurrentStateIsRoutine`, also states the
   routine state started itself, e.g. G2 `ZS_GotoBed` -> `ZS_Sleep`), the state ends with its `_End` (`LoopState.End`)
   and the new entry's state starts. Perception/`AI_StartState` states and the dialog partner are left alone.
   After a time jump (`GameTimeSkipped`) `NpcService.ResetNpcsAfterTimeSkip` recalculates the routines without
   ending states (`RecalculateAllNpcRoutines(endRoutineStates: false)`): its reset starts the visible NPCs over.
   Decisions: `Docs/adr/2026-11-25-routine-change-ends-state.md`.

## Who owns what

| Class | Owns |
|---|---|
| `Services/Npc/NpcAiService` | the `AI_*`/`Npc_*` externals' logic, perceptions (send, deliver, passive broadcast), AI queue, attitudes, the hero's weapon state perceptions |
| `Domain/Npc/NpcTargetSelectionDomain` (owned by NpcAiService) | who an NPC fights or looks at: `Npc_GetNextTarget`, `UpdateEnemyNpc`, `FindClosestSensedBody` |
| `Domain/Npc/HeroSpellStateDomain` (NpcAiService) | sleep/freeze spells on the hero |
| `Services/Npc/NpcHelperService` | senses (`CanSenseNpc`, `CanSeeNpc`), perception ranges, person/guild attitude |
| `Services/Npc/FightService` | how an NPC goes down: a hit (`FightHit`), hit points gone, knockout, death, finishing moves (the NPCs' and the hero's), the hero's death; the hero's prehit swing |
| `Domain/Npc/HeroInterruptDomain` (FightService) | the hero cuts an NPC's move short: his swing (prehit) and his hit (the move ends, the next waits for the stumble: `NpcProperties.IsStumbling`) |
| `Domain/Npc/FightRangeDomain` (FightService) | the engine's fight distance (`prefferedAttackDistance`: guild bases + weapon range): W-range, run stop, strike reach, `AI_GotoNpc` stop |
| `Domain/Npc/MeleeDamageDomain` | melee damage: roll, damage types, protection; the formula comes from `IMeleeDamageRule` (G1/G2) |
| `Domain/Npc/SpellHitDomain` | an NPC casting its spell (`CastNpcSpell`) and spells reaching NPCs: ASSESSMAGIC, area/spread hits, burning, Windfist throw |
| `Domain/Npc/RangedHitDomain` | arrow/bolt damage via `IContextRangedCombatService` (G1/G2) |
| `Domain/Npc/HeroBlockDomain` | parries, jump backs, the hero's block via `IContextHeroBlockService` (VR/Flat), weapon clash |
| `Domain/Npc/DamagePerceptionDomain` | who reacts to a hit: victim, witnesses, party members |
| `Domain/Npc/NpcKnockoutDomain`, `NpcDeathDomain` | unconscious vs dead (G2 and mods: the scripts' `C_DropUnconscious`, self = victim, other = attacker; G1: our rule), XP, `ZS_Dead` |
| `Services/Npc/ProjectileService` | flying arrows/bolts, line of shot, hit chance |
| `Actions/AnimationActions/Attack` | `AI_Attack`: picks the fight move (`FightAiMove`) and queues `AttackPlayAni` |
| `Actions/AnimationActions/AttackPlayAni` | one fight move: hit frame, engine combo, run attack, strafe, ranged follow-up, swimming |
| `Domain/Npc/NpcChaseMovement` (one per AttackPlayAni) | running after the target: NavMesh steering, climb, ladder, drop, give-up timer |
| `Actions/AnimationActions/AbstractWalkAnimationAction2` | walking to WP/FP/NPC/item/mob, incl. ladders on the way |
| `Actions/AnimationActions/Flee` | `AI_Flee`: escape direction free of walls and deadly drops (probes via `NpcFallDomain`), stop and turn at an edge |
| `Adapters/Npc/NpcJumpFall` (via `INpcJumpFallFactory`) | falling, climbing, ladders, throws - only the tick; rules in `Domain/Npc/NpcFallDomain` and `Services/Movement/LedgeService` |
| `Services/Npc/NpcNavMeshService` | NavMesh steer points and ladder links |

Platform and game version ports (in `Services/Context/`, registered in the modules' `*ContextBootstrap`):

- `IContextHeroBlockService`: does the hero block now? `Gothic-VR/.../VRContextHeroBlockService` (player option
  `heroBlock` in Gothic.ini [GOTHIC_VR_IMMERSION]), Flat has its own.
- `IContextRangedCombatService`: ranged damage, hit chance and the bow's reference range (also its weapon range). `Gothic1/.../G1RangedCombatService`, `Gothic2/...`.
- `IMeleeDamageRule`: G1 critical hit vs G2 hit chance. `G1MeleeDamageRule`, `G2MeleeDamageRule`.

## Fight moves and their swings

`Attack` (one per `AI_Attack`) picks one move like the engine (OpenGothic `FightAlgo::fillQueue`), from the first
table with a move: after a hit the NPC took (`NpcProperties.HasTakenFightHit`, set by `FightService.OnHit`)
`FA_MY_W_STRAFE`, while the hero starts a hit `FA_ENEMY_(STORM)PREHIT`, else the table of range and focus (W, G, FK).
Not done: the `*_RUNTO` tables (the NPC runs) - our run ends in a run attack by chance instead. Decisions:
[NPC attack chains](adr/2026-12-22-npc-attack-chains.md).

An attack move queues its swings (OpenGothic `FightAlgo::nextFromQueue`), one `AttackPlayAni` each:

| Move | Swings (L/R = `T_*ATTACKL/R`, A = the front combo `S_*ATTACK`) |
|---|---|
| `Attack` | A |
| `AttackSide` | L, R |
| `AttackFront` | L or R, A |
| `AttackTriple` | A, R, L or L, R, A |
| `AttackWhirl` | L, R, L, R |
| `AttackMaster` | L, R, A, A, A, A |

- A side swing out of weapon range is left out. One the model doesn't have is A: Gothic's monsters and fist fighters
  have only `S_FISTATTACK`; The Chronicles Of Myrtana's monsters have `T_FISTATTACKL/R`.
- `AttackPlayAni`: a swing queued in the combo window (`DEF_WINDOW`) of the one before goes on there - the same
  animation with its next part, another one starts at once and its combo counts anew (OpenGothic `Pose::continueCombo`).
- Log: `[Attack] <name> <move>: t_1hAttackL (<MDS>), ...` names the MDS each swing plays from - an overlay's own swing
  (a mod's kick) shows there; `[Combo] <name> <old> -> <new> in its combo window`; `[Attack] <name> answers the hit it
  took: FA_MY_W_STRAFE_<tactic> -> <move>`.

### The Chronicles Of Myrtana's advanced enemy behaviour

The mod's `ONDAMAGE_RANDOMFAI` hook (see below) re-chooses a "strong opponent's" (`AIVAR[49] & 2`) tactic, or every
enemy's with `HARDCORE_RANDOMFAI`: each 10 % hit points lost (`AIVAR[62]` counts the steps), and only once the NPC
plays none of its fight or hit animations (`RANDOMFAI_NOFIGHTANIMATION`, `AniIsActive`) - else a LeGo FrameFunction
(`RANDOMFAI_CHECKFUNC_01..20_APPLY`) waits for that every frame. Humans may get a special combo: tactic
`FAI_SPECIALCOMBO_01..03` (70-72) or the master/strong one with an overlay `Humans_SpecialCombo_01..04.MDS` whose
`T_1HATTACKR`/`T_1HATTACKL` (`T_2H*` for 04) is a kick or special swing. Monsters' `*_NOTHARDCORE` overlays
(applied while `HARDCORE_RANDOMFAI` is off) turn their side attacks back into the normal one.

- Many hits while the NPC keeps fighting stack the waiting FrameFunctions; they all run in the first free frame and
  each takes one 10 % step: the tactic changes twice at once and the first combo's overlay is gone again (log:
  `overlay Humans_SpecialCombo_01.MDS applied` right before `... removed`). The mod's own script, kept.
- Our option `kmAdvancedEnemyBehaviour` (Gothic.ini [GAME], 1 = on, off by default; `KmLibEmulationDomain`) sets
  `HARDCORE_RANDOMFAI` after `STARTUP_GLOBAL` and before `INIT_GLOBAL` (`NpcInitializerDomain` via
  `VmExternalService.ApplyModGameOptions`) - only that part of the mod's Hardcore settings. Saved: the variable with
  the game (the scripts' own), the tactic in the NPC's instance, the overlays in the overlay list. No menu row yet
  (needs its texts in the localization table).

## Feature switches

The AI follows the scripts and the engine; there are no AI rules of our own (the removed ones are in
[#501](https://github.com/Gothic-Unity-Project/Gothic-Unity/issues/501)). These `DeveloperConfig` flags switch whole
features of the port on or off - check them before you assume a behaviour comes from the scripts:

| Flag | Where |
|---|---|
| `EnableCombatSystem` | `FightService.Init` (no hit listeners without it) |

Marvin's freeze (`NpcProperties.IsDevFrozen`, [marvin.md](marvin.md)) is honoured in three places: `AiHandler.Update`
(no perceptions and no states, only the queue plays out), `FightService.OnHit` (takes damage, no stumble) and
`DamagePerceptionDomain.ReactToDamage` (no reaction to hits).

## Where does my change go?

| You want to ... | Go to |
|---|---|
| change which enemy an NPC picks / switches to | `NpcTargetSelectionDomain` |
| change what an NPC perceives (range, sight, hearing) | `NpcHelperService` (senses: sight in front, hearing all around in the full range unless the other one sneaks, smell 3 m; hearing and smell need no line of sight), `AiHandler.ExecuteActivePerceptions` (tick) |
| fix an `AI_*` / `Npc_*` external | the family's `Vm*ExternalDomain` registers it, `NpcAiService` implements it |
| change which fight move an NPC chooses, or the swings of a move | `Attack` (see Fight moves and their swings) |
| change how a swing, combo or hit frame plays | `AttackPlayAni` |
| change what the hero's swing or hit interrupts | `HeroInterruptDomain` (`AttackPlayAni.TryInterrupt*` end the move) |
| change which parade an NPC shows (Gothic 1 and 2 names) | `AnimationService.GetParadeAnimationName` |
| change how an NPC stumbles when hit (front: a step back) | `FightService.OnHitChangeAnimation` |
| change how an NPC runs after its target (stuck, ladders, give up) | `NpcChaseMovement` |
| change where a fleeing NPC runs (walls, cliffs, cornered) | `Flee`, the drop rule in `NpcFallDomain` |
| change melee damage | `MeleeDamageDomain`, G1/G2 formula in the module's `*MeleeDamageRule` |
| change spell effects or an NPC's spell cast | `SpellHitDomain` |
| change arrows and bolts | `ProjectileService` (flight), `RangedHitDomain` + `*RangedCombatService` (damage) |
| change parry/block | `HeroBlockDomain`, the VR side in `VRContextHeroBlockService` (rule) and `VRHeroBlockService` (props, contacts); VR overview in `Docs/vr-melee.md` |
| change who reacts to a hit | `DamagePerceptionDomain` |
| change knockout or death | `NpcKnockoutDomain`, `NpcDeathDomain` |
| change which items an NPC finds and picks up (`Wld_DetectItem`, `AI_TakeItem`) | `NpcHelperService.ExtWldDetectItem`, `TakeItem`; the hero's items in a hand or holster are never world items (`VobContainer.IsOwnedByPlayer`) |
| change falling, climbing, fall damage | `NpcFallDomain`, `LedgeService`; `NpcJumpFall` only moves |
| add a rule the scripts don't have | the owning class above, behind a new `DeveloperConfig` flag (+ `Production.asset`), listed in the ADR |
