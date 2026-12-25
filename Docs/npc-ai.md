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
| change how an NPC stumbles when hit (front: a step back) | `FightService.OnHitChangeAnimation` |
| change how an NPC runs after its target (stuck, ladders, give up) | `NpcChaseMovement` |
| change melee damage | `MeleeDamageDomain`, G1/G2 formula in the module's `*MeleeDamageRule` |
| change what a mod's OnDamage hook sees or changes | `VmLeGoHookEngineDomain` (descriptor, registers), `MeleeDamageDomain` (where the hooks run) |
| change spell effects or an NPC's spell cast | `SpellHitDomain` |
| change arrows and bolts | `ProjectileService` (flight), `RangedHitDomain` + `*RangedCombatService` (damage) |
| change parry/block | `HeroBlockDomain`, the VR side in `VRContextHeroBlockService` (rule) and `VRHeroBlockService` (props, contacts); VR overview in `Docs/vr-melee.md` |
| change who reacts to a hit | `DamagePerceptionDomain` |
| change knockout or death | `NpcKnockoutDomain`, `NpcDeathDomain` |
| change which items an NPC finds and picks up (`Wld_DetectItem`, `AI_TakeItem`) | `NpcHelperService.ExtWldDetectItem`, `TakeItem`; the hero's items in a hand or holster are never world items (`VobContainer.IsOwnedByPlayer`) |
| change falling, climbing, fall damage | `NpcFallDomain`, `LedgeService`; `NpcJumpFall` only moves |
| add a rule the scripts don't have | the owning class above, behind a new `DeveloperConfig` flag (+ `Production.asset`), listed in the ADR |
