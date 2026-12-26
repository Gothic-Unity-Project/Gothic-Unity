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
| `Domain/Npc/MeleeDamageDomain` | the damage of every hit (melee, spell, projectile): roll, damage types, protection, a mod's OnDamage hooks (see below); the melee formula comes from `IMeleeDamageRule` (G1/G2) |
| `Domain/Npc/SpellHitDomain` | an NPC casting its spell (`CastNpcSpell`) and spells reaching NPCs: ASSESSMAGIC, area/spread hits, burning, Windfist throw |
| `Domain/Npc/RangedHitDomain` | arrow/bolt damage via `IContextRangedCombatService` (G1/G2) |
| `Domain/Npc/HeroBlockDomain` | parries, jump backs, the hero's block via `IContextHeroBlockService` (VR/Flat), weapon clash |
| `Domain/Npc/DamagePerceptionDomain` | who reacts to a hit: victim, witnesses, party members |
| `Domain/Npc/NpcKnockoutDomain`, `NpcDeathDomain` | unconscious vs dead (G2 and mods: the scripts' `C_DropUnconscious`, self = victim, other = attacker; G1: our rule), XP, `ZS_Dead` |
| `Services/Npc/ProjectileService` | flying arrows/bolts, line of shot, hit chance |
| `Actions/AnimationActions/Attack` | `AI_Attack`: picks the fight move (`FightAiMove`) and queues `AttackPlayAni` |
| `Actions/AnimationActions/AttackPlayAni` | one fight move: hit frame, engine combo, run attack, strafe, ranged follow-up, swimming |
| `Domain/Npc/NpcChaseMovement` (one per AttackPlayAni) | running after the target: NavMesh steering, climb, ladder, drop, give-up timer |
| `Actions/AnimationActions/AbstractWalkAnimationAction2` | walking to WP/FP/NPC/item/mob, incl. ladders and obstacles on the way |
| `Domain/Npc/NpcWalkObstacleDomain` (static, state in `NpcProperties.WalkBlock`) | a walk or run that is blocked: climb, walk along (bounce), stop - see below |
| `Actions/AnimationActions/Flee` | `AI_Flee`: escape direction free of walls and deadly drops (probes via `NpcFallDomain`), stop and turn at an edge |
| `Adapters/Npc/NpcJumpFall` (via `INpcJumpFallFactory`) | falling, climbing, ladders, throws - only the tick; rules in `Domain/Npc/NpcFallDomain` and `Services/Movement/LedgeService` |
| `Services/Npc/NpcNavMeshService` | NavMesh steer points and ladder links |

Platform and game version ports (in `Services/Context/`, registered in the modules' `*ContextBootstrap`):

- `IContextHeroBlockService`: does the hero block now? `Gothic-VR/.../VRContextHeroBlockService` (player option
  `heroBlock` in Gothic.ini [GOTHIC_VR_IMMERSION]), Flat has its own.
- `IContextRangedCombatService`: ranged damage, hit chance and the bow's reference range (also its weapon range). `Gothic1/.../G1RangedCombatService`, `Gothic2/...`.
- `IMeleeDamageRule`: G1 critical hit vs G2 hit chance. `G1MeleeDamageRule`, `G2MeleeDamageRule`.

## Obstacles on the way

Like the engine (OpenGothic `MoveAlgo::onMoveFailed`, `Npc::tryJump`), always on. Decisions:
`Docs/adr/2026-12-22-npc-walk-obstacles.md`.

1. Every walk tick (`AbstractWalkAnimationAction2.HandleObstacle`, the fight's run in `NpcChaseMovement.Steer`) calls
   `NpcWalkObstacleDomain.Tick` with the NPC's `NpcWalkBlock` (on the NPC, so the fight's 0.5 s run steps share it).
   Every 0.3 s it compares the way made with the walk animation's speed (`AnimationSystem.GetMovementSpeed`, read
   only when a sample is due); a gap between ticks (the NPC stood) starts the sampling over.
2. Less than 30 %: blocked. One probe, `INpcWalkProbe.TryGetObstacleAhead` (`NpcMoveBody`: the root motion's wall
   sphere at hip height, a ray at hip and knee height, Default layer).
3. Nothing found (another NPC, deep water - Default layer only): walk on, logged every 8 s at most. Glancing
   (`|dot(side, normal)| >= 0.4`): turn 5..35 deg to the first free side and hold that heading 1.5 s
   (`NpcWalkBlock.SlideDirection`, no turn to the goal meanwhile, no samples for the first 0.5 s). Head-on: climb (`INpcJumpFall.TryStartClimb`,
   JumpUpLow/Mid) if the goto hint allows it, else the same turns. The hints (`NpcGoToHint`, the engine's):
   `Way` (GoToWp, GoToFp, GoToNpc) and `Enemy` (chase) climb; `Item` (GoToItem) and `Flee` only turn; `NextFp`
   (GoToNextFp) ends its walk head-on. UseMob's walk ignores obstacles (`IsBlockedByObstacles`): it walks into the
   mob.
4. No free side, or the 4th block within 1.5 m and 8 s: stop. The action decides how (`OnBlockedByObstacle`):
   walks stand while `NpcWalkObstacleDomain.IsHeld` (same hint, same spot, goal within 30 deg, at most 10 s);
   GoToNextFp ends;
   Flee waits like cornered; the chase returns `Unreachable`. No teleport.
5. One log line per block: `[NpcWalk] <npc> blocked -> climbs X m / slides +N deg / stops (reason)` (LogCat.Ai).

Lost NPCs: an NPC falling 100 m without ground, or with no ground within the rest of those 100 m below (one ray every
0.25 s of a fall, `NpcJumpFall.IsBelowTheWorld` - it fell from inside a cliff; before, the culling at
`NpcCullingDistance` 50 m deactivated it long before 100 m and it hung below the world), goes back with
`NpcService.ReturnLostNpcToWayPoint` (`NpcRoutineService.GetStartOverPoint` - the one "where does it start over"
rule `AiHandler.ReEnableNpc` uses too: the routine's waypoint, lost also `self.wp`, `CurrentWayPoint`,
`CurrentFreePoint`, nearest) and starts over (`ReEnableNpc`); a knocked-out one is only moved and stays down, hero
companions go next to the hero. Logged `[NpcLost]`. Culled NPCs with a routine come back at its
waypoint anyway (`NpcMeshCullingDomain`, `AiHandler.ReEnableNpc`). The root motion's wall slide and the probe share
one wall (`Constants.NpcWallProbeRadius` / `NpcWallMaxNormalY`).

Culled while falling, sliding or climbing, the move ends (`NpcJumpFall.OnDisable`).

Fight moves (strafe, jump back, attacks, the fight's run) have no physics: `AbstractAnimationAction.Start` makes the
body kinematic, only walks turn physics on - no capsule steps the NPC up or keeps it off walls. Like the engine
(OpenGothic `MoveAlgo::tick`: `Npc::tryMove`, then the ground under the new position):
- the root motion's wall slide (`AnimationSystem.SlideAlongWalls`) casts its hip sphere from a radius behind the root (a
  sphere that already touches the wall doesn't see it) and stops a slide that runs into a second wall (a corner, a
  rocky cliff's next face);
- `NpcJumpFall.FollowGround` (in `CheckFall`, the ground ray it casts anyway) keeps a kinematic body on the ground
  within STEP_HEIGHT, up or down; ground higher than a step under the new position stops the move where it was
  (`[NpcJumpFall] <npc> stops at higher ground`, every 8 s at most). Before, a bandit's strafe went into a rising cliff
  until his hips were below it, the ground ray found nothing and he fell through the world.

Per-frame cost per walking NPC: a few vector operations; probes (up to ~45 rays/sphere casts) only once per block.
Per moving fight NPC: up to two sphere casts (the second only at a wall). Nothing is saved.

### Doors on the way

Like the engine (OpenGothic `MoveAlgo::onMoveFailed`: `setDetectedMob` + `PERC_MOVEMOB`), always on. Decisions:
`Docs/adr/2026-12-22-npc-open-doors.md`.

1. A door leaf (VobItem layer) doesn't stop the walk's root motion, so `NpcWalkObstacleDomain.Tick` looks for it: every
   0.25 s one ray (`INpcWalkProbe.TryGetDoorAhead`, `NpcMoveBody`: hip height, `Constants.MobLockableMask`, the first
   hit a door's `VobLoader`) up to 1.6 m ahead. A closed door (`VobContainer.IsClosedDoor`: not a bed, `MobState`
   <= 0) within 0.7 m, still in front (45 deg) and closer than the goal: the NPC stops like at a wall (`NpcWalkBlock.StopDoor`, held 10 s,
   released at once when the door opens) - `Step.Door` the first time per door in 10 s, else `Stopped`.
2. `Step.Door`: the walk (`AbstractWalkAnimationAction2`) and the fight's run (`NpcChaseMovement`) call
   `NpcAiService.PerceiveDoorInTheWay`: `NpcProperties.DetectedMob` = the door, then `PERC_MOVEMOB` to itself
   (other = self). Logged `[NpcDoor] <npc>: closed door '<name>' (<visual>) in the way -> PERC_MOVEMOB` or
   `-> stands, no PERC_MOVEMOB`. It returns whether the scripts replaced the NPC's current action: that walk or
   run returns at once (the chase's `Step.Replaced`) and touches nothing; otherwise it stands (`OnBlockedByObstacle`,
   the chase's `Unreachable`).
3. The scripts' `B_MoveMob`: `Npc_GetDetectedMob(self)` (`NpcHelperService.GetDetectedMob`, the one reader for hero and
   NPCs: the mob in use, else the detected one within 0.5 m of where it was met; the hero's is the mob he used last)
   gives `DOOR`; G2/mods check `Wld_GetMobState(self, "DOOR") == 0`
   (the detected mob first), `Npc_ClearAIQueue`, `AI_UseMob(DOOR, 1)`, `AI_UseMob(DOOR, -1)`, `AI_ContinueRoutine`.
   G1: `AIV_MOVINGMOB` 0 -> `AI_UseMob(DOOR, 1)`, else `ZS_WaitForPassage` (`Npc_IsWayBlocked` answers 0, so it ends
   at once).
4. `UseMob` takes the detected door, `MobLockService.CanNpcOpen` (OpenGothic: a pick lock only with its key; the
   lock stays, `VrHinge` holds the leaf again once shut), the
   nearest slot (`ZS_POS0_FRONT`/`_BACK`, `VobService.GetSlots` finds them below the leaf too), then
   `T_DOOR_FRONT_STAND_2_S0`, `T_DOOR_FRONT_S0_2_S1`; `MobAnimationService.OnStateChanged` raises
   `GlobalEventDispatcher.DoorMovedByNpc` and the VR hinge swings (`VRVobDoor` -> `IVrHinge.SwingTo`). Leaving
   (-1) from S1 uses `T_DOOR_FRONT_S1_2_STAND` directly (OpenGothic `canQuitAtState`), so the door stays open;
   `ReleaseMob` keeps a hinge mob's state. G1 never sends -1: the next walk leaves the door first
   (`AbstractWalkAnimationAction2.Start`).

Doors are usable mobs now (`VobService.RegisterUsableMob`, `VobsInteractable["DOOR"]`), like the engine's
`availableMob`. Per walking NPC: one ray every 0.25 s plus a few vector operations per frame. Saved: the door's state
(`MobStatesSaveSection`; a locked door saved open stays open, `VrHinge.Lock`). Not saved: the detected mob and the
stop. Not tested in EditMode: the door rules need a `VobContainer` (a native ZenKit VOB).

## Overlays: which MDS plays an animation

Like the engine, an NPC has a list of overlay model scripts on top of its base MDS (`NpcProperties.MdsOverlays`,
`MdsOverlayStack`, oldest first). Decision: [Overlay stack](adr/2026-12-22-overlay-stack.md).

- `Mdl_ApplyOverlayMds` puts an overlay on top (applied again: moved to the top, never twice), `Mdl_RemoveOverlayMds`
  takes it out, the ones below are used again (`NpcService`).
- The fight talents' overlays (`HUMANS_1HST1.MDS`, `_1HST2`, `_2HST1/2`, `_BOWT1/2`, `_CBOWT1/2`; the model's name
  instead of `HUMANS`) are entries of the same list. `Npc_SetTalentSkill` sets them (`AnimationService.UpdateTalentOverlay`,
  OpenGothic `Npc::invalidateTalentOverlays`): the old level's goes, a new one goes on top, the same level keeps its
  place. Drawing a weapon changes nothing - an overlay applied after the talents (a fighting style like The Chronicles
  of Myrtana's `HUMANS_BAU_FIGHT`) wins over them. Models without the file (monsters) get none. Not done:
  `HUMANS_ACROBATIC.MDS` of the acrobatics talent.
- An animation comes from the newest overlay that has it, else from the base (`AnimationService.ResolveMds`, the one
  lookup behind `GetTrack(name, base, overlays)`, `GetReversedAnimationName`, `TryGetRootHeightOffsets`, ...). An
  overlay's `aniDisable ("T_X")` hides `T_X` from the overlays below it and from the base: the model doesn't have it.
- Per frame: the answer (animation -> MDS) is remembered per NPC until its overlays or its base MDS change - one
  dictionary lookup, no list walk. NPCs without overlays skip it.
- The body (mesh, root collider) is built from the newest overlay of the scripts, not a talent's (`MdhNameOverlay`).
- The VR hero body uses the hero's list too (`VRHeroBodyAnimator.Overlays`), its timed overlay (`OverlayOverride`,
  speed potion, scene pose) before it.
- Saved: the whole list, oldest first, in the oCNpc overlay list (Docs/save-game.md).
- Not done: `Mdl_ApplyOverlayMdsTimed` on NPCs never ends (the hero's speed potion is timed in VR).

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
- Our option `kmAdvancedEnemyBehaviour` (Gothic.ini [GAME], 1 = on, default 0 = off; `KmLibEmulationDomain`) sets
  `HARDCORE_RANDOMFAI` to 1 after `STARTUP_GLOBAL` and before `INIT_GLOBAL` (`NpcInitializerDomain` raises
  `GlobalEventDispatcher.StartupGlobalCalled` / `InitGlobalCalling`) - only that part of the mod's Hardcore settings.
  Never back to 0 (the Hardcore difficulty sets it itself; `Docs/adr/2026-12-22-km-engine-calls.md`, decision 7).
  Saved: the variable with the game (the scripts' own) - a save made with the option on keeps it after the option is
  turned off (known gap); the tactic in the NPC's instance, the overlays in the overlay list. No menu row yet (needs
  its texts in the localization table).

## A mod's OnDamage hooks

Ikarus/LeGo mods hook the engine's `oCNpc::OnDamage` (`HookEngineF`) to change hits: The Chronicles Of Myrtana 2.0
(Gothic 2 mod) has about 150 features there (boss tactics, weapon and spell buffs, life steal, quest bosses). Every hit
goes through `MeleeDamageDomain.ApplyHit`, which builds a `DamageDescriptor` (Gothic's `oSDamageDescriptor`: attacker,
victim, weapon mode, each damage type's damage before protection, spell) and asks `VmExternalService` twice:

1. `RunDamageHooks` before the damage is taken - the hooks at Gothic 2's `0x6660E0` (`oCNpc::OnDamage`) run. What they
   write into the descriptor's damage types goes into the hit; `bDamageDontKill` makes `FightService.GoDown` knock a
   human or the hero out instead of killing.
2. `RunDamageAppliedHooks` after the hit points are taken - the hooks at `0x66E220` run (life steal compares the hit
   points before and after). `IsDown` is what they leave.

`VmLeGoHookEngineDomain` (owned by `VmIkarusLeGoDomain`) emulates what a hook reads: LeGo's `ECX` is the victim, `ESP+4`
the pointer to the descriptor, written into Ikarus' virtual memory with the engine's offsets. The NPCs' addresses are
`VmVirtualMemory.AddressOfGameObject`: `MEM_PtrToInst` gives the game's NPC back, so `C_NPC` fields and externals work.
Ikarus' `oCNpc` fields that are `C_NPC` fields (`attribute`, `protection`, ...) read the `C_NPC` field
(`IkarusLoopCompiler.RedirectNpcScriptFields`); the other `oCNpc` fields (`bitfield`, `focus_vob`, ...) still fail on a
game NPC. What a hook writes into an NPC's instance (hit points, protection) the hook domain only reports (the stats it
took before, `NpcStatsSnapshot`): `MeleeDamageDomain` hands them to `NpcService.TakeOverScriptWrites`, which copies the
changes to the VOB and lets an NPC other than the victim go down - the victim's hit points are read after the hooks. A
hit between NPCs of which one is culled runs no hooks. The hook's self/other/victim are victim/attacker/victim.
`AniIsActive` (`VmEngineCallDomain`) asks our animation system; the VR hero has no body - only his attack animation
plays, during his melee hit and while his swing lasts (`NpcProperties.HeroAttackAnimation`, set by `FightService` on
each swing and hit). Fall damage and finishing moves don't run the hooks. Logs: `[LeGo] Engine hook ... runs` once per address, failures once per hook.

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
| change which overlay plays an animation (overlay order, `aniDisable`, fight talents) | `AnimationService.ResolveMds`, `UpdateTalentOverlay`, `MdsOverlayStack` |
| change how an NPC stumbles when hit (front: a step back) | `FightService.OnHitChangeAnimation` |
| change how an NPC runs after its target (stuck, ladders, give up) | `NpcChaseMovement` |
| change where a fleeing NPC runs (walls, cliffs, cornered) | `Flee`, the drop rule in `NpcFallDomain` |
| change what a blocked walk does (climb, walk along, stop) | `NpcWalkObstacleDomain` (with `NpcWalkObstacleDomainTest`), the walk's goto hint in its action |
| change how NPCs find, stop at and open doors | `NpcWalkObstacleDomain` (door probe, stop), `NpcAiService.PerceiveDoorInTheWay` (`PERC_MOVEMOB`), `UseMob` + `MobLockService.CanNpcOpen` (open, locks) |
| change melee damage | `MeleeDamageDomain`, G1/G2 formula in the module's `*MeleeDamageRule` |
| change what a mod's OnDamage hook sees or changes | `VmLeGoHookEngineDomain` (descriptor, registers), `MeleeDamageDomain` (where the hooks run) |
| change spell effects or an NPC's spell cast | `SpellHitDomain` |
| change arrows and bolts | `ProjectileService` (flight), `RangedHitDomain` + `*RangedCombatService` (damage) |
| change parry/block | `HeroBlockDomain`, the VR side in `VRContextHeroBlockService` (rule) and `VRHeroBlockService` (props, contacts); VR overview in `Docs/vr-melee.md` |
| change who reacts to a hit | `DamagePerceptionDomain` |
| change knockout or death | `NpcKnockoutDomain`, `NpcDeathDomain` |
| change which items an NPC finds and picks up (`Wld_DetectItem`, `AI_TakeItem`) | `NpcHelperService.ExtWldDetectItem`, `TakeItem`; one rule for both, `VobService.IsItemLyingInWorld`: never the hero's (hand, holster: `VobContainer.IsOwnedByPlayer`) or an item made from an inventory page (VR backpack, favorites ring, chest, corpse, trade: `IsMadeFromInventory`) that wasn't dropped into the world's VOB list |
| change falling, climbing, fall damage | `NpcFallDomain`, `LedgeService`; `NpcJumpFall` only moves |
| add a rule the scripts don't have | the owning class above, behind a new `DeveloperConfig` flag (+ `Production.asset`), listed in the ADR |
