# Mobs

How mobs (Gothic's `oCMobInter` family: anvils, forges, grindstones, cauldrons, benches, levers, wheels, beds,
doors, chests, G1's falling pillar) keep their state and play their own animations. Why the animations are built
this way: Docs/adr/2026-11-25-mob-animations.md; how the hero uses mobs that animate themselves:
Docs/adr/2026-11-30-self-animating-mobs.md. The NPC AI in general is mapped in `Docs/npc-ai.md`.

## The mob state

A mob has a current state: 0 at rest, 1 (or higher) while used or switched, -1 while an NPC leaves it. It lives in
`VobContainer.MobState`, not in the VOB's `State` (that is Gothic's `stateNum`, the number of states, which the save
format keeps). Scripts read it with `Wld_GetMobState` (never below 0).

| Who | Writes `MobState` when |
|---|---|
| `UseMob` (`AI_UseMob`) | each finished transition of its user moves the state one step towards the target (`UpdateState`), a linked mover is opened/closed |
| `AiHandler` (`LeaveMobToStartOver`) | an NPC starts over at its routine waypoint (culled out, re-enabled): -1 |
| `MobInteractionService` | the hero uses a lever/wheel with a target: 0 -> 1 triggers, 1 -> 0 untriggers (the trigger branch); the hero uses a self-animating mob (`MobHeroUseDomain`, see below) |
| `VRMobHinge` (VR) | the hand opens (1) or closes (0) a door or chest lid |
| `MobStatesSaveSection` | a loaded game restores the states > 0 (section `core.mobStates`, per world, by type and position) |

Saving: only the state is saved, not a running animation. A mob built in a state > 0 (a loaded game, a revisited
world) shows that state's pose at once, without sound (`MobAnimationService.ShowStatePose`, called by
`VobInitializerDomain`): the last frame of `S_S[n]`, else of the transition that ends in it. A lever saved down stays
down, a pillar pushed over lies as a bridge.

## Who uses a mob

An NPC uses a mob while `NpcPrefabProperties.CurrentInteractable` is the mob and
`NpcProperties.CurrentInteractableStateId` is >= 0 (`NpcContainerExtension.IsUsingMob`). `UseMob` reserves the mob
before walking there, so two NPCs don't pick the same one (`VobService.GetOtherMobUsers`, a mob with several slots
takes several).

The usage ends in one place: `NpcService.ReleaseMob` clears mob, slot, state and body state and stops the mob's
animation. It runs after `AI_UseMob(-1)`'s last back transition, at `AI_StandUp(Quick)` (`StandUp`), at death
(`NpcDeathDomain.Die`: a killed smith frees his anvil) and when the NPC starts over (`AiHandler`).

The hero doesn't set `CurrentInteractable`. He uses a mob through `MobInteractionService` (the VR grab,
`VRMobUseService`): its condition function, then either the item swap of crafting mobs, the mob's dialog
(`[onStateFunc]_S1`), a self-animating mob or the trigger branch.

### Self-animating mobs (the hero's use)

A mob without a trigger target, dialog or item swap whose own model has `T_S0_2_S1` animates itself when the hero
grabs it: G1's pillar in the old monastery ruins (`MOBSISEULE`, focus `PILLAR`, `PILLAR_7M.MDS`) falls over the chasm
(`T_S0_2_S1`, frames 6-174, `Pillar_move` and `Pillar_Crash`) and rests in `S_S1`. Its MeshColliders sit on the
animated nodes (`BIP01 UPPER`), so the collision falls with it and the pillar is a bridge to walk on.

Where one grab moves the mob (`MobHeroUseDomain`, like OpenGothic's `Interactive::attach`/`implTick` for the player):

| Mob state | One grab |
|---|---|
| 0 at rest (or -1, an NPC left it) | one state up, at most `stateNum` (the VOB's `State`, the number of states; below 1 counts as 1) |
| > 0, the hero has no way into the state | nothing - final (`IsFinal`): his model has no `T_[scheme]_Stand_2_S[n]`, so the engine can't start his use there. G1's HUMANS.MDS has `t_Lever_Stand_2_S1` and `t_VWheel_Stand_2_S1`, but no `t_PILLAR_Stand_2_S1`: a fallen pillar is never lifted again |
| > 0, else | one state back (`T_S1_2_S0`) - the engine starts the player's use there in reverse |

Going up, the mob stays there if the hero can leave the mob in that state: his model has `T_[scheme]_S[n]_2_STAND`
(OpenGothic `canQuitAtState`; `T_PILLAR_S1_2_STAND`, `T_LEVER_S1_2_STAND`). Else he'd go back first in the engine, so
the mob works once, there and back, and its state stays. The engine steps a mob with several states through all of
them in one use; one grab takes one step. `[onStateFunc]_S[n]` of the reached state is called if the scripts have it -
`_S2` and up, since a mob whose scripts have `_S1` takes the dialog path first. Levers and wheels with a trigger target
take the same step (trigger going up, untrigger going back) between S0 and S1 only - a chain expects one trigger and one
untrigger - and without the final state: a gate or code may need the way back. They take a use under the same
conditions (not moving, the useWithItem in the inventory, no NPC at the mob), and a lever whose model has no transition
jumps into the new state's pose. The hero's transitions are checked by name only (`AnimationService.HasAnimation`, the
same lookup as `GetTrack`, nothing baked); all mob animation names come from `MobAnimationNames` (`UseMob`,
`MobAnimationService`, `MobInteractionService`).

No use while the mob's own transition plays (engine `waitAnim`: a second grab doesn't lift a falling pillar or swing
a lever back halfway) - this holds for the trigger branch too - and none while an NPC uses the mob. Two hands on one
grab use it once (`VRMobInteraction`). A mob that stayed in its used state is final (`MobHeroUseDomain.IsFinal`):
another grab only logs, so a hand closing on the fallen pillar while crossing it can't reset the bridge.

Collision: the colliders are static (no Rigidbody) and move with their node transforms; physics picks them up at its
next step (`Physics.autoSyncTransforms` is off). A kinematic Rigidbody wasn't added: it would turn the mob's colliders
into one compound body, which changes how XRI, the physics hands and trigger zones see the mob, for one object moving
a few seconds.

## A mob's own animations

Like the engine (OpenGothic `Interactive::setState`), a mob with an `.MDS` visual plays animations of its own model
script while its state changes: `T_S0_2_S1`, then the loop `S_S1`, and `T_S1_2_S0` back. They carry their own
events: G2's smithy has `BSANVIL_OC.MDS` `S_S1` with `FORGE_ANVIL` and `ANVIL_SPARKS`, `BSFIRE_OC.MDS` `T_S0_2_S1`
with `FIRE_HOT`, `BSSHARP_OC.MDS` turning its wheel with `SHARPSTONE_SPARKS`, `BSCOOL_OC.MDS` with `WATERVAPOUR`.
State -1 is called `STAND` in the names (`T_STAND_2_S0` - most mobs don't have it).

| Class | Owns |
|---|---|
| `MobAnimationService` (Services/Vobs) | which mobs animate (`IsAnimated`: an `.MDS` visual, no door, chest, bed or fireplace), the track names, users, the hero's dialog use, the hero's use of a self-animating mob (`PlayHeroUse`), a state's pose after a load (`ShowStatePose`), the safety net rule (`IsStillUsing`), baking the world's mob tracks at load |
| `IMobAnimator` / `IMobAnimatorFactory` (Services/Vobs) | the port; `MobAnimatorFactory` (Adapters/Vob) adds a `MobAnimator` on first use, bound in `ReflexProjectInstaller` |
| `MobAnimator` (Adapters/Vob) | plays: maps the model's nodes once, samples them on the CPU, transition -> loop -> way back, the users, the per-loop safety net |
| `AnimationEffectPlayer` (Adapters/Animations) | the sound and particle events of a track instance - shared with `AnimationSystem` (NPCs) |
| `AnimationSampling` (Models/Animations) | the frame interpolation of a baked track - shared with `AnimationPoseJob` (NPCs, Burst) |

### Data flow

1. World load: `MobAnimationService` bakes `T_S0_2_S1`, `S_S1`, `T_S1_2_S0` of every animated mob model in
   `GameStateService.VobsInteractable` and decodes their sounds (P3). The Editor log lists the tracks found per model.
2. An NPC's `UseMob` plays its own transition and calls `OnStateChanged(mob, npc, from, to)`. The mob's transition
   starts with it, then its loop runs while the NPC stays.
3. A second NPC on the same mob (another slot) joins: the mob doesn't restart; a user leaving while others stay
   doesn't stop it.
4. The last user leaves (`to == -1`, or `ReleaseMob` -> `Stop`): a running transition ends, the transition back plays
   (a lever swings back), the particles fade out, `MobAnimator` turns itself off.
5. Safety net: once per loop round (never per frame) `MobAnimator` asks `IsStillUsing` for each user. A user that is
   gone, culled, dead, knocked out or at another mob is stopped - a path that ends a usage without `ReleaseMob`
   can't leave an anvil sparking forever.

The hero: a lever or wheel plays only its transition into the new state and rests there (no user). A mob with a
dialog (anvil, grindstone, rune table) works like for a smith while its dialog is open: `StartHeroUse` before
`[onStateFunc]_S1`, `StopHeroUse` on `GlobalEventDispatcher.MobDialogEnded` (DialogService raises it where it drops
the mob dialog anchor - also when `_S1` opened no dialog: the mob works once, there and back). The forge's item swap
without a dialog works once too. A self-animating mob plays its transition (and back, see above) with
`PlayHeroUse`.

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

## Where does my change go?

| You want to ... | Go to |
|---|---|
| change which mobs play their own animations | `MobAnimationService.IsAnimated` |
| change which tracks a state change plays, or how users join and leave | `MobAnimationService.OnStateChanged` / `Stop` |
| change playback, node mapping or the safety net round | `MobAnimator` |
| change mob sounds or particles (also for NPCs) | `AnimationEffectPlayer` |
| end an NPC's mob usage on a new path | call `NpcService.ReleaseMob` - never clear `CurrentInteractable` by hand |
| change what the hero's grab of a mob does | `MobInteractionService.HandleMobGrab` |
| save more mob state | `MobStatesSaveSection` (`Docs/save-game.md`) |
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
| `NpcService.ReleaseMob` | the last NPC still in one of the mob's states leaves it without `AI_UseMob(-1)` (`AI_StandUp`, death, starting over when culled or re-enabled): -1. Not doors and chests: their leaf stays where it is |
| `MobInteractionService` | the hero uses a lever/wheel with a target: 0 -> 1 triggers, 1 -> 0 untriggers (the trigger branch) |
| `VRMobHinge` (VR) | the hand opens (1) or closes (0) a door or chest lid - also when an NPC's `UseMob` swings it (`DoorMovedByNpc` -> `IVrHinge.SwingTo`) |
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
- Per frame: `Update` only while a transition or loop plays, nothing allocates. A mob culled with its VOB pauses its
  loop and goes on when visible again. A transition culled halfway isn't resumed: on re-enable it jumps to its end
  pose (and through a way back after it), without sounds - a pillar culled while falling lies as a bridge.
- `ShowPose`: the last frame of a track at once (a state's pose after a load), the sound and particles stopped.

Not done (follow-ups): idle loops of unused mobs (`S_S0`), a light from the forge (the original has none), doors,
chests and beds (the VR hand moves them), `oCMobFire` (FireService), the `rewind` flag (OpenGothic: a mob without
user steps back; ZenKit's docs: the trigger fires every time) - not read yet, child mobs with their own loader
(their state isn't saved).

## Plain mobs with a name (signposts, signs, graves)

A plain mob (`oCMOB`) can't be used, but it can have a focus name: G2's signposts (`MOBNAME_CITY` = "Do Khorinis",
visual `NW_MISC_SIGN_01.3DS`), shop signs (`MOBNAME_BOW_01`) and graves (`MOBNAME_GRAVE_*`), The Chronicles Of
Myrtana's road signs (`MOBNAME_KM_ROAD_02` = "Do miasta") and gate signs near Silbach (`MOBNAME_SIGN_SILBACH_*`).
The world file stores the string constant's symbol; `VmCacheService.GetMobFocusName` resolves it like for the other
mobs (`MovableProperties`), `VmCacheService.IsNamedPlainMob` says whether a plain mob has a non-empty one. Counts
(world files, 2026-12-22): G2 Newworld 112 plain mobs, all named; Addonworld 6 (5 named, all invisible teleport
platforms); Oldworld 6, all named; G1's world 1, unnamed; The Chronicles Of Myrtana's Archolos 220, 194 named. The world load
logs the hoverable ones (`[VobService] N of M plain mobs (oCMOB) show a focus name when hovered`). A focus name
without a string constant is logged once (`[VmCache] Focus name '...' is no string constant`).

Once such a mob is built (lazily, when first seen) `VobInitializerDomain` raises `GlobalEventDispatcher.NamedMobBuilt`
if `VmCacheService.ShowsFocusNameOnHover` (named and `showVisual`: an invisible one can't be pointed at). A child one (G2 has one below a `zCVob`, the
Chronicles ten on movers) gets its own `VobLoader`, so its name is its own. In VR, `VRMobNameService` adds what the
mob prefabs carry, at runtime (there is no `oCMOB` prefab - see the ADR): `VrInteractable.AddHoverOnly` (a hover-only
interactable: no hand selects it, the grip grabs nothing), the `NameCanvas` the other mobs use and
`VRFocus.AddNameOnly` - the same label, the same brightening. A mob without a solid collider of its own (Spacer's
`cdDyn=FALSE`: most of the Chronicles' signs, one G2 signpost) gets a box around its meshes on
`Constants.HoverOnlyLayer` (for now the socketed items' layer), which collides with nothing and which both hand casts
see. `DeveloperConfig.ShowNamesOnHoveredVOBs` off: nothing is added. Nothing is saved: the world builds them again
after a load.

A VR Prefab Variant for `oCMOB` (made in the Editor) would replace the runtime setup. Then these go: the setup in
`VRMobNameService.OnNamedMobBuilt`, `VRFocus.AddNameOnly` with its second init path (`Init` from `AddNameOnly`, the
`_nameCanvas == null` guards in `Awake`/`Start`/`OnDisable`), `VrInteractable.AddHoverOnly`/`TryAddHoverBox` (unless
the variant keeps computing the box) and `XriInteractableBridge.AddHoverOnly` with `_noSelect` (a select filter
component on the prefab). A dedicated physics layer replaces `HoverOnlyLayer`'s value.

Docs/adr/2026-12-22-vr-signpost-names.md

## Where does my change go?

| You want to ... | Go to |
|---|---|
| change which mobs play their own animations | `MobAnimationService.IsAnimated` |
| change which tracks a state change plays, or how users join and leave | `MobAnimationService.OnStateChanged` / `Stop` |
| change playback or node mapping | `MobAnimator` |
| change mob sounds or particles (also for NPCs) | `AnimationEffectPlayer` |
| end an NPC's mob usage on a new path | call `NpcService.ReleaseMob` - never clear `CurrentInteractable` by hand |
| change what the hero's grab of a mob does | `MobInteractionService.HandleMobGrab` |
| change where one grab moves a self-animating mob | `MobHeroUseDomain` (rule, EditMode tests), `MobInteractionService.TryUseSelfAnimatingMob` |
| change the pose a mob shows after a load | `MobAnimationService.ShowStatePose` |
| save more mob state | `MobStatesSaveSection` (`Docs/save-game.md`) |
| change which plain mobs show a name on hover, or how it's looked up | `VmCacheService.IsNamedPlainMob` / `GetMobFocusName` |
| change how a named plain mob is hovered in VR | `VRMobNameService`, `VrInteractable.AddHoverOnly`, `VRFocus.AddNameOnly` |
