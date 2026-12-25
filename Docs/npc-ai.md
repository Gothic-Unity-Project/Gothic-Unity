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
| `Domain/Npc/NpcKnockoutDomain`, `NpcDeathDomain` | unconscious vs dead, XP, `ZS_Dead` |
| `Services/Npc/ProjectileService` | flying arrows/bolts, line of shot, hit chance |
| `Actions/AnimationActions/Attack` | `AI_Attack`: picks the fight move (`FightAiMove`) and queues `AttackPlayAni` |
| `Actions/AnimationActions/AttackPlayAni` | one fight move: hit frame, engine combo, run attack, strafe, ranged follow-up, swimming |
| `Domain/Npc/NpcChaseMovement` (one per AttackPlayAni) | running after the target: NavMesh steering, climb, ladder, drop, give-up timer |
| `Actions/AnimationActions/AbstractWalkAnimationAction2` | walking to WP/FP/NPC/item/mob, incl. ladders on the way |
| `Adapters/Npc/NpcJumpFall` (via `INpcJumpFallFactory`) | falling, climbing, ladders, throws - only the tick; rules in `Domain/Npc/NpcFallDomain` and `Services/Movement/LedgeService` |
| `Services/Npc/NpcNavMeshService` | NavMesh steer points and ladder links |

Platform and game version ports (in `Services/Context/`, registered in the modules' `*ContextBootstrap`):

- `IContextHeroBlockService`: does the hero block now? `Gothic-VR/.../VRContextHeroBlockService` (player option
  `heroBlock` in Gothic.ini [GOTHIC_VR_IMMERSION]), Flat has its own.
- `IContextRangedCombatService`: ranged damage, hit chance and the bow's reference range (also its weapon range). `Gothic1/.../G1RangedCombatService`, `Gothic2/...`.
- `IMeleeDamageRule`: G1 critical hit vs G2 hit chance. `G1MeleeDamageRule`, `G2MeleeDamageRule`.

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

## Feature switches

The AI follows the scripts and the engine; there are no AI rules of our own (the removed ones are in
[#501](https://github.com/Gothic-Unity-Project/Gothic-Unity/issues/501)). These `DeveloperConfig` flags switch whole
features of the port on or off - check them before you assume a behaviour comes from the scripts:

| Flag | Where |
|---|---|
| `EnableCombatSystem` | `FightService.Init` (no hit listeners without it) |

## Where does my change go?

| You want to ... | Go to |
|---|---|
| change which enemy an NPC picks / switches to | `NpcTargetSelectionDomain` |
| change what an NPC perceives (range, sight, hearing) | `NpcHelperService` (senses), `AiHandler.ExecuteActivePerceptions` (tick) |
| fix an `AI_*` / `Npc_*` external | the family's `Vm*ExternalDomain` registers it, `NpcAiService` implements it |
| change which fight move an NPC chooses | `Attack` |
| change how a swing, combo or hit frame plays | `AttackPlayAni` |
| change what the hero's swing or hit interrupts | `HeroInterruptDomain` (`AttackPlayAni.TryInterrupt*` end the move) |
| change which parade an NPC shows (Gothic 1 and 2 names) | `AnimationService.GetParadeAnimationName` |
| change which overlay plays an animation (overlay order, `aniDisable`, fight talents) | `AnimationService.ResolveMds`, `UpdateTalentOverlay`, `MdsOverlayStack` |
| change how an NPC stumbles when hit (front: a step back) | `FightService.OnHitChangeAnimation` |
| change how an NPC runs after its target (stuck, ladders, give up) | `NpcChaseMovement` |
| change melee damage | `MeleeDamageDomain`, G1/G2 formula in the module's `*MeleeDamageRule` |
| change spell effects or an NPC's spell cast | `SpellHitDomain` |
| change arrows and bolts | `ProjectileService` (flight), `RangedHitDomain` + `*RangedCombatService` (damage) |
| change parry/block | `HeroBlockDomain`, the VR side in `VRContextHeroBlockService` (rule) and `VRHeroBlockService` (props, contacts); VR overview in `Docs/vr-melee.md` |
| change who reacts to a hit | `DamagePerceptionDomain` |
| change knockout or death | `NpcKnockoutDomain`, `NpcDeathDomain` |
| change which items an NPC finds and picks up (`Wld_DetectItem`, `AI_TakeItem`) | `NpcHelperService.ExtWldDetectItem`, `TakeItem`; the hero's items in a hand or holster are never world items (`VobContainer.IsOwnedByPlayer`) |
| change falling, climbing, fall damage | `NpcFallDomain`, `LedgeService`; `NpcJumpFall` only moves |
| add a rule the scripts don't have | the owning class above, behind a new `DeveloperConfig` flag (+ `Production.asset`), listed in the ADR |
