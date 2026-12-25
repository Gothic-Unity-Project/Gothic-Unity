# Mobs

How mobs (Gothic's `oCMobInter` family: anvils, forges, grindstones, cauldrons, benches, levers, wheels, beds,
doors, chests) keep their state and play their own animations. Why the animations are built this way:
Docs/adr/2026-11-25-mob-animations.md. The NPC AI in general is mapped in `Docs/npc-ai.md`.

## The mob state

A mob has a current state: 0 at rest, 1 (or higher) while used or switched, -1 while an NPC leaves it. It lives in
`VobContainer.MobState`, not in the VOB's `State` (that is Gothic's `stateNum`, the number of states, which the save
format keeps). Scripts read it with `Wld_GetMobState` (never below 0).

| Who | Writes `MobState` when |
|---|---|
| `UseMob` (`AI_UseMob`) | each finished transition of its user moves the state one step towards the target (`UpdateState`), a linked mover is opened/closed |
| `NpcService.ReleaseMob` | the last NPC still in one of the mob's states leaves it without `AI_UseMob(-1)` (`AI_StandUp`, death, starting over when culled or re-enabled): -1 |
| `MobInteractionService` | the hero uses a lever/wheel with a target: 0 -> 1 triggers, 1 -> 0 untriggers (the trigger branch) |
| `VRMobHinge` (VR) | the hand opens (1) or closes (0) a door or chest lid |
| `MobStatesSaveSection` | a loaded game restores the states > 0 (section `core.mobStates`, per world, by type and position) |

Saving: only the state is saved. Nothing about a mob's animation is: it starts again with the next use after a load.

## Who uses a mob

An NPC uses a mob while `NpcPrefabProperties.CurrentInteractable` is the mob and
`NpcProperties.CurrentInteractableStateId` is >= 0 (`NpcContainerExtension.IsUsingMob`). `UseMob` reserves the mob
before walking there, so two NPCs don't pick the same one (`VobService.GetOtherMobUsers`, a mob with several slots
takes several).

The usage ends in one place: `NpcService.ReleaseMob` clears mob, slot, state and body state, stops the mob's
animation and, for the last user, sets the mob's state to -1. It runs after `AI_UseMob(-1)`'s last back transition,
at `AI_StandUp(Quick)` (`StandUp`), at death (`NpcDeathDomain.Die`: a killed smith frees his anvil), when knocked out
(`NpcKnockoutDomain.KnockOutNpc`, like the engine's `onNoHealth`) and when the NPC starts over (`AiHandler`). A world
change or load drops NPCs and mobs together - nothing is released there. `UseMob` dropping its walk reservation (no
free slot) isn't a usage yet.

The hero doesn't set `CurrentInteractable`. He uses a mob through `MobInteractionService` (the VR grab,
`VRMobUseService`): its condition function, then either the item swap of crafting mobs, the mob's dialog
(`[onStateFunc]_S1`) or the trigger branch.

The item swap (`MobInteractionService.TryUseMobWithItemEvents`, ADR 2026-12-21-mob-item-swap-and-held-stacks) reads
`Humans.mds` `T_[scheme]_S0_2_S1` and `_S1_2_S0`: the last `ItemExchange` of both is the item in the hand, an
`ItemRemove` in the back transition puts it into the inventory. G1's pan, forge, anvil, cooling barrel and grindstone
and G2's pan swap on the way back (`T_PAN_S1_2_S0`: `ItFoMutton`), G2's forge on the way in. After the put-back the used item
leaves the inventory with `GlobalEventDispatcher.ScriptRemovedInvItems` (not when the mob gives the same item back),
so `VRHeldItemSyncService` removes the copy in a hand or
holster - or shrinks a bigger stack there by the taken amount.

## A mob's own animations

Like the engine (OpenGothic `Interactive::setState`), a mob with an `.MDS` visual plays animations of its own model
script while its state changes: `T_S0_2_S1`, then the loop `S_S1`, and `T_S1_2_S0` back. They carry their own
events: G2's smithy has `BSANVIL_OC.MDS` `S_S1` with `FORGE_ANVIL` and `ANVIL_SPARKS`, `BSFIRE_OC.MDS` `T_S0_2_S1`
with `FIRE_HOT`, `BSSHARP_OC.MDS` turning its wheel with `SHARPSTONE_SPARKS`, `BSCOOL_OC.MDS` with `WATERVAPOUR`.
State -1 is called `STAND` in the names (`T_STAND_2_S0` - most mobs don't have it).

| Class | Owns |
|---|---|
| `MobAnimationService` (Services/Vobs) | which mobs animate (`IsAnimated`: an `.MDS` visual, no door, chest, bed or fireplace), the track names, whether someone else still uses the mob (`HasOtherUser`: the NPCs' `IsUsingMob`, the hero's dialog use), baking the world's mob tracks at load |
| `IMobAnimator` / `IMobAnimatorFactory` (Services/Vobs) | the port; `MobAnimatorFactory` (Adapters/Vob) adds a `MobAnimator` on first use, bound in `ReflexProjectInstaller` |
| `MobAnimator` (Adapters/Vob) | plays: maps the model's nodes once, samples them on the CPU, transition -> loop -> way back. It doesn't know who uses the mob |
| `AnimationEffectPlayer` (Adapters/Animations) | the sound and particle events of a track instance - shared with `AnimationSystem` (NPCs) |
| `AnimationSampling` (Models/Animations) | the frame interpolation of a baked track - shared with `AnimationPoseJob` (NPCs, Burst) |

### Data flow

1. World load: right after the VOBs, while the loading screen is still shown, `WorldScene` awaits
   `MobAnimationService.WarmWorldMobsAsync`. It bakes every state animation each animated mob model in
   `GameStateService.VobsInteractable` has (`MobStateNames.IsOwnStateAnimation`: `T_S0_2_S1`, `S_S2`,
   `T_STAND_2_S0`, ...) and decodes their sounds (P3), one track per step with `FrameSkipperService` yielding in
   between. The log gives the time and model count, the Editor log the tracks found per model.
2. An NPC's `UseMob` plays its own transition and calls `OnStateChanged(mob, npc, from, to)`. The mob's transition
   starts with it, then its loop runs while the NPC stays.
3. A second NPC on the same mob (another slot) joins: the mob doesn't restart; a user leaving while others stay
   doesn't stop it. "Others" are read from the existing state, not kept in a list of their own: other NPCs with the
   mob as `CurrentInteractable` in one of its states (`VobService.GetOtherMobUsers` + `IsUsingMob`), and the hero
   while his mob dialog is open. An NPC still walking there doesn't count.
4. The last user leaves (`to == -1`, or `ReleaseMob` -> `Stop` while the NPC is still in a state): a running
   transition ends, the transition back plays (a lever swings back), the particles fade out, `MobAnimator` turns
   itself off. `Stop` runs before `ReleaseMob` clears the NPC's mob, so the leaving NPC is excluded by name, not by
   its cleared state. A loop runs until then - there is no polling: every path that ends a usage goes through
   `ReleaseMob`.

The hero: a lever or wheel plays only its transition into the new state and rests there (no user). A mob with a
dialog (anvil, grindstone, rune table) works like for a smith while its dialog is open: `StartHeroUse` before
`[onStateFunc]_S1`, `StopHeroUse` on `GlobalEventDispatcher.MobDialogEnded` (DialogService raises it where it drops
the mob dialog anchor - also when `_S1` opened no dialog: the mob works once, there and back). The forge's item swap
without a dialog works once too.

VR water pipe (`VRWaterPipe`, ADR 2026-11-26-vr-water-pipe): the hose `BIP01 FLEX0..4` bends towards the hand holding
the mouthpiece `BIP01 FLEXEND` (its own handle); at the mouth (`VRMouth`) `StartHeroUse`, away from it or let go
`StopHeroUse(mob)` - it bubbles and smokes, the hero blows out `LIGHTSMOKE`, nothing else; busy (not grabbable) while an
NPC smokes it.

### The light player (MobAnimator)

`AnimationSystem` is built for skinned NPCs: a PlayableGraph, an Animator and a Burst job per NPC, layers, blending,
root motion. A mob moves a few rigid nodes (a grindstone's wheel, a lever's arm), so `MobAnimator` samples them on
the main thread with `AnimationSampling` and writes the node transforms, no blending. It reuses Gothic's clock and
event timeline (`AnimationTrackInstance`) and the baked tracks of `AnimationService` (`GetTrack(name, mds, null)`,
`GetSkeleton(mds)`, which also reads a hierarchy from an `.MDL`).

- Node mapping: the skeleton's paths (MDH order, `AnimationTrack.BoneToNode`) below the root node's parent; the root
  node is found once by its Gothic name (architecture.md rule C exception).
- Root node: tracks pin the root's X/Z to zero and store Y relative to the rest height. That matches mobs: the mesh
  builder rests their root node at zero.
- Sounds: one 3D `AudioSource` on the mob, linear fall-off to the event's range (`FORGE_ANVIL` R:2500 = 25 m), like an
  NPC's sound.
- Particles: built once per effect on its first event and replayed (an anvil hit twice per loop doesn't rebuild its
  sparks), destroyed after fading when the mob rests. Effects not attached to a node are parented to the mob, so they
  are culled with it.
- Per frame: `Update` only while a transition or loop plays, nothing allocates. A mob culled with its VOB pauses and
  goes on when visible again.

Not done (follow-ups): a lever's or wheel's pose after a load or a stop in the middle of a transition (it shows its
rest pose until used again), idle loops of unused mobs (`S_S0`), a light from the forge (the original has none),
doors, chests and beds (the VR hand moves them), `oCMobFire` (FireService).

## Movers the scripts look at (Ikarus)

Ikarus' `MEM_SearchVobByName(name)` gives scripts a pointer to an engine VOB. `VmIkarusMoverDomain` answers it for
movers only: a block of the Ikarus memory (`VmVirtualMemory.AllocMapped`) shaped like the scripts' `zCMover` class
(size and offsets from their symbols), with `objectName` and the vtable filled in. `VmMoverMemoryBlock` maps three
of its fields to the mover's VOB on every access: `moverState` (read), `moveSpeed` and `stayOpenTimeSec`
(read/write, float bits). The other fields are plain bytes (0). One block per name for the game; it looks the mover
up again once the VOB's GO is gone (another world). Other names give 0 as before, logged once per name
(`[Ikarus] MEM_SearchVobByName(..): no mover of that name`).

`MoverAdapter` keeps the VOB's `MoverState` true: Opening/Closing while it moves (by destination key), Open/Closed
when it stands; loop movers keep theirs (Opening = the loop runs). It reads `Speed` every frame of a move and
recomputes its segment times when it changed (progress kept). OpenTime movers close after `StayOpenTime`
(OpenGothic `OpenTimed`); triggered while open the wait starts over. A move stopped by culling is stored in the VOB
and continued when the GO is active again (it stood still forever before, and the scripts would see it moving).

Use in The Chronicles Of Myrtana (a Gothic 2 mod), 437 functions: 421 trigger a mover in a frame function and wait
until `moverState` is neither Opening nor Closing, then give the VOB its collision back; 9 change `moveSpeed`
(MG102 shrines, MG104 gate and pipe, Part 8, Q514 chess buttons). Not emulated (still null): music zones
(`EnableMusicZone`, 5 callers), the dice master's mobs (`Npc_GetMobByVobName`, 51), `TeleportHeroToVob` (1),
the snow particle VOB (`SNOW_*`), morph mesh animations (engine calls).

Saved: `Speed` (a regular zCMover field, in the world's VOB tree) and `MoverState` (`StoreMoveState`). Not saved:
how long an OpenTime mover has stayed open - after a load it waits its whole time again. The Ikarus memory isn't
saved: a pointer a script kept from before the save has to be searched again.

Docs/adr/2026-12-22-ikarus-search-vob-movers.md

## Where does my change go?

| You want to ... | Go to |
|---|---|
| change which mobs play their own animations | `MobAnimationService.IsAnimated` |
| change which tracks a state change plays, or how users join and leave | `MobAnimationService.OnStateChanged` / `Stop` |
| change playback or node mapping | `MobAnimator` |
| change mob sounds or particles (also for NPCs) | `AnimationEffectPlayer` |
| end an NPC's mob usage on a new path | call `NpcService.ReleaseMob` - never clear `CurrentInteractable` by hand |
| change what the hero's grab of a mob does | `MobInteractionService.HandleMobGrab` |
| save more mob state | `MobStatesSaveSection` (`Docs/save-game.md`) |
| let scripts read or write more mover fields, or find other VOB types by name | `VmMoverMemoryBlock` / `VmIkarusMoverDomain` |
