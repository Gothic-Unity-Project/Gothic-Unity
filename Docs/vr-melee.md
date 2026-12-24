# VR melee

How the hero fights with his real hands in VR: sword swings, fists, parrying and the stab finish. Gothic's rules
(damage, finishing moves, who reacts) stay in Core; VR only turns hand movement into Gothic's events.
Why it's built this way: Docs/adr/2026-11-02-vr-melee.md, Docs/adr/2026-12-04-vr-melee-swings.md,
Docs/adr/2026-12-05-vr-melee-feel.md, Docs/adr/2026-12-22-vr-friendly-fire.md,
Docs/adr/2026-12-22-vr-hero-body-weapons.md. The NPC side of
fights is in `Docs/npc-ai.md`.

## Who owns what

| Class | Owns |
|---|---|
| `VRWeaponService` (VR) | the hero's weapons: two `VrWeaponAttackDomain` (swing, attack, recovery), `VrFistDomain`, `VrStabFinishDomain`; folds them into the hero's weapon state (`UpdateHeroWeaponState`) |
| `VrWeaponAttackDomain` | one held melee weapon: a swing is an attack, the recovery after it, who it hit (once each), the swing sound, the hero's prehit (`HeroMeleeSwing`) |
| `VrWeaponWeightDomain` | owned by `VrWeaponAttackDomain`: how the held weapon feels - mass and damping of its body, its weight by its requirement against the hero's strength or dexterity, the hit-stop |
| `VrSwingSampler` | owned by `VrWeaponAttackDomain`: measures the held weapon in tracking space and decides when a swing counts; blade axis and hand velocity for the stab finish |
| `VrFistDomain` | fists: an empty hand with grip + trigger held is a fist; punch speed, cooldown, the fist hit |
| `VrStabFinishDomain` | a blade thrust into an unconscious NPC and kept there; raises the finish |
| `VRHeroBlockService` (VR, player scope) | owns `VrHeroBlockDomain` and `VrHeroJumpBackDomain` and ticks them (`VRHeroBlock` adapter) |
| `VrHeroBlockDomain` | blocking: both hands on one melee weapon + both triggers; sets the hero's block props (blocking, weapon material, where the head looks) |
| `VrHeroJumpBackDomain` | the jump back: in a fight, jump with the move stick pulled straight back (`IVrJumpBackHandler`, asked by the rig before every jump); slides the rig back |
| `VRContextHeroBlockService` (VR) | the block rule: blocked if the attacker is within `Melee.BlockConeHalfAngle` (60 degrees) of where the head looks; from the sides and behind it hits |
| `FightService` (Core) | decides what a hit does: damage, finishing move, block (`HeroBlockDomain`), the NPCs' reaction to the hero's prehit; owns `HitEffectDomain` |
| `FriendlyFireDomain` (Core) | owned by `FightService`: whether the hero's melee hit on his companion or summon in a fight is spared (a bump); the rules in the static `FriendlyFireRule` - see "Friendly fire" |
| `HitEffectDomain` (Core) | the engine's hit and clash effects: `CS_IAM_<weapon>_<armor>` / `CS_MAM_FI|JA_<armor>` on a landed melee hit, `CS_IAI_*` for a parry, `CS_IHL_<item>_<surface>` for an item hitting the world, with their `CPFX_*` particles. Stateless: `FightService` and `ItemImpactService` each own one |
| `ItemImpactService` (Core) | an item hits the world (`VobItemImpactAdapter` next to its Rigidbody, on the VR item prefab): from which speed it sounds, how loud, and how many at once; the surface comes from `GroundSoundService.GetSurfaceMaterial`, shared with the footsteps |
| `VrHapticsService` (VR, scene scope) | listens to fact events and maps them to haptic presets and hands; the domains never pick a preset |
| `VRHeldItemSyncService` (VR) | keeps the physical items in hands and holsters in step with the hero's inventory when a script takes items |

Adapters are thin: `VRWeaponAttackAdapter` (weapon trigger), `VRFistHitbox` (knuckle trigger), `VRHeroBlock` (tick).
Item hitboxes come from pre-caching: `VobItemFittedColliderCacheCreatorDomain` fits boxes to a melee weapon's parts
(`ItemColliderFittingDomain`), `VobItemColliderBuilder` builds them (bump `Constants.StaticCacheVersion` when the
fitting changes).

## Data flow of one hit

1. The player swings. `VrSwingSampler` sees a swing (see below), `VrWeaponAttackDomain` starts an attack (any
   direction, a thrust too) and plays the swing sound. The attack lasts while the weapon recovers: 1H 0.6 s, 2H
   0.72 s (`VRConstants.Melee`, Gothic's time until its next side attack: DEF_WINDOW of `t_1hAttackL`/`t_2hAttackL`).
   A new swing during it is a weak attack and the recovery starts over - or nothing, with the Immersion option
   `recoverySwing` off.
2. The weapon's trigger touches an NPC (`VRWeaponAttackAdapter`; a fist: `VRFistHitbox` -> `VrFistDomain`) and only
   reports it (`VRWeaponService.OnBladeTouched`). The attack (`VrWeaponAttackDomain.ReportContact`) hits each NPC once:
   the blade entering the hitbox, a blade already in it when the attack starts, or a touch up to
   `Melee.ContactBeforeSwingSeconds` before the swing was recognized (a swing counts near its end; those hit right after
   the prehit). A new swing needs `Melee.SwingReArmSeconds` without one before it, so a flickering swing stays one
   attack. `VRWeaponService` raises `FightHit(attacker, target, position, MeleeStrike)`: the held weapon
   (null for a fist) and whether it is a weak attack. `MeleeHitLanded` passes it on (`MeleeHit`), so haptics and the
   hit-stop find the hand that hit.
3. `FightService` takes the hit. A hero's hit on his companion in a fight is only a bump (`FriendlyFireDomain`, see
   "Friendly fire") and ends there. Then it checks blocks (the NPC's parry/jump back, the hero's block via
   `VRContextHeroBlockService`), then the finishing-move rule, then `MeleeDamageDomain` with the weapon's damage:
   Gothic's roll (weapon skill), Gothic's weak hit for a weak attack (`MeleeStrike.IsForcedWeak`).
   `HeroWeaponAttackStarted` / `HeroWeaponRecovered` carry the weapon: its trail and the swing haptic.
   A landed hit plays the engine's hit sound and particles (`HitEffectDomain`: the weapon's material against the
   target's armor - metal or wood, else flesh), for NPCs' hits too.
4. The hero's weapon stops where it hit for `Melee.HitStopSeconds` (a weak hit `WeakHitStopSeconds`) and blends back
   into the hand (`VRWeaponService` on `MeleeHitLanded` -> `VrWeaponAttackDomain.HoldStillAfterHit` ->
   `VrHeldItemWeight.HoldStill`: XRI doesn't track the hand meanwhile, `VrHeldItemVisual` shows it where it stopped).
5. `VrHapticsService` hears the fact events (`FistSwung`, `MeleeHitLanded` / `MeleeHitSpared` - the weapon's hand, or
   the fist's from `MeleeStrike.FistHand` -, `HeroBlockStarted`, `HeroBlockedHit`, `StabStuck`, `StabHeld`,
   `StabFinished`) and vibrates the hand. A punch vibrates when it lands, like a weapon hit (not when it is parried).

## When a swing counts

A swing is measured in the rig's tracking space (`IVrRig.TrackingSpace`), from the tracked controllers - not from the
physics weapon and not in world space. Walking, sprinting, gravity, ground snapping, turning and teleports move the
tracking space itself, so they never count. (Before, the run speed alone passed the threshold: the character
controller's velocity is only its last `Move()` of a frame.)

`VrSwingSampler` samples every rendered frame (`VRUnityLifecycleEvents.Update` -> `VRWeaponService.Update`) into a
fixed ring buffer; the attack window logic stays on `FixedUpdate` and reads the latest values. A swing needs, all at
once:

- hand (handle) speed and blade tip speed over their thresholds - hand speed from `IVrInput.GetControllerVelocity`
  (the faster holding hand), the tip from the tracked hand pose plus the tip's offset in that hand,
- both held for `MinTimeOver`,
- the tip travelled `MinTipPath` within `PathWindow`.

A thrust counts too: hand speed along the blade over `ThrustSpeed` and nearly all of the hand's speed
(`Melee.StabThrustAlignment`); its path is the hand's. The tip (the far end of the weapon mesh along its longest axis,
away from the hand) is fixed in the hand 0.15 s after the grab - the weapon flies into the hand first - and again when
the first holding hand lets go of a two-handed hold. Until then no swing counts. Samples are dropped on grab, release
and hand change. A swing is one attack, however long it lasts: the next one starts when the sampler sees a new swing.

Defaults (prefab `VR - Player XRI`, `VRPlayerWeaponInteraction`, tunable in Marvin): 1H hand 1.2 / tip 3.0 m/s, 2H hand
1.0 / tip 2.5 m/s, 0.06 s over, 0.35 m tip path in 0.2 s, thrust 2.5 m/s. Marvin changes apply on the next grab. The
`[VrSwing]` editor log shows the values that started each attack. Fists keep their own rule (`VrFistDomain`,
`Melee.FistPunchVelocity`): the hand at that speed when the knuckles touch, or up to
`Melee.FistPunchAfterSwingSeconds` before - the physical hand stops at the body, the knuckles often reach the head
only after the swing slowed down.. A touch slower than that is no punch and logs
`[VRFist] ... too slow` also in builds.

## Stab finish and blocks

A stab finish: the blade enters an unconscious NPC, `VRWeaponService.TryStabFinish` hands it to
`VrStabFinishDomain`. It reads the held weapon's `VrSwingSampler` (`VRWeaponService.TryGetSwing`): a thrust
(`IsThrust(Melee.StabThrustSpeed)`, slower than a thrust attack on purpose) sticks the blade, the sampler's blade axis
tells pulling out from pushing in. Kept in for 2 s it raises `FightFinishingMove`, the same event as an NPC's `AI_FinishingMove`.

A block: `VrHeroBlockDomain` sets the hero's block props every frame (blocking, weapon material, `BlockForward` = the
head's direction); an NPC's hit then asks `VRContextHeroBlockService` whether it is blocked: the attacker within
`Melee.BlockConeHalfAngle` of where the hero looks, seen from above. With the option `directionalBlock` off a block
covers every side.

## Friendly fire

The engine hits only its focus; a VR blade hits whatever it touches. So the hero's melee hits (weapons, fists, the
spell puppet's attacks - all `FightHit` with the hero as attacker and no damage override) spare his party in a fight.
Arrows and spells aren't asked. Always on. Decisions: `Docs/adr/2026-12-22-vr-friendly-fire-companions-only.md`
(replaces decisions 1, 2 and 4 of `2026-12-22-vr-friendly-fire.md`).

- **Spared** (`FriendlyFireDomain.GetSparedKind` gathers the facts, `FriendlyFireRule.GetSparedKind` decides): only
  an NPC on the hero's side (`NpcHelperService.IsOnHeroSide`: his summon by `SummonedBy`, his companion by
  `IsHeroCompanion`: escort state either way - `ZS_GUIDE*` leads him, `ZS_FOLLOW*` follows him -, `AIV_PARTYMEMBER`,
  `AIV_MM_PARTYMEMBER` on monsters only: on a G1 human that aivar is `AIV_MOVINGMOB`), not one hostile to him or
  attacking him (its attack state with the hero as `TargetNpc`), and only while a fight goes on. Friendly NPCs,
  guards, `NPCTYPE_FRIEND` and monsters are never spared: a full hit at once. The fight is only looked for when the
  NPC hit is a companion.
- **A fight goes on** (`IsFightGoingOn`): the hero's side (hero, companions, summons) traded a non-spared hit of any
  kind with an NPC not on it within `FightConst.FriendlyFireFightMemorySeconds` (10 s, `RememberFight` on every hit),
  or the hit NPC is in its attack state itself, or an awake NPC within
  `FriendlyFireFightRadiusMeters` (15 m) of the hero is in its attack state (`NpcContainerExtension.IsInAttackState`:
  weapon drawn, `ZS_ATTACK`/`ZS_MM_ATTACK` - the engine's isTargetedBy, also the fight music's rule) with exactly
  one of it and its target on the hero's side. Only computed for a hit: a loop over the awake NPCs, no per-frame work.
- **A bump** (`TryBump`, before the knocked out and block checks): 1 damage (`FriendlyFireBumpDamage`; never the last
  hit point, none on a knocked out or immortal NPC - so no finishing move either), the weapon's hit sound at
  `FriendlyFireBumpVolume`, `MeleeHitSpared` (VR: `Contact` at `Melee.SparedHitAmplitude` in the weapon's hand) - no
  stumble, no interrupt, no perceptions, no `MeleeHitLanded` (no blood, no hit-stop).
- **Deliberate**: the third hit on the same companion within `FriendlyFireDeliberateSeconds` (5 s,
  `FriendlyFireRule.IsDeliberate`) is a full hit, and so is every hit outside a fight; the scripts react as to any hit
  (`[FriendlyFire]` log on each bump and escalation).
- **Enemies first** (VR, `VrSparedContactHold`): `VrWeaponAttackDomain.QueueHit` asks
  `FightService.IsFriendInHeroFight` (a companion or summon in a fight, a bump or a deliberate hit alike - nobody
  else, never outside a fight). The companion's contact waits `Melee.SparedContactHoldSeconds` (0.15 s) or until the
  attack ends; an enemy hit by the same attack drops it, and companions touched after an enemy hit are dropped at
  once. A dropped contact is no hit: it doesn't count for the
  deliberate three. `VrFistDomain` holds one punch per hand the same way without starting the cooldown, so the same
  punch can still reach the enemy. The transformed hero's attack (`VRSpellTransformPuppet`) picks its target with
  `FightService.GetHeroMeleeTarget`: the closest in front, an enemy before a companion.
- Save/load: nothing is saved. The fight memory and hit counts live seconds and are reset on `LoadGameStart` and
  `WorldSceneLoaded`.

`DamagePerceptionDomain` takes the hero's side from the same rule for a bystander who lost sight of the hero, but sends
only monster party members (`AIV_MM_PARTYMEMBER`, the summons) into `ZS_MM_Attack`: human companions react through
their own perceptions (it would end their escort routine).

## Weapons on the hero body

The equipped melee weapon and bow/crossbow hang on the VR hero body where NPCs carry them, while they aren't in a hand:
`VrHeroBodyWeapons` (worker of `VRHeroBody`, one `VrHeroBodyWeaponSlot` each for melee and ranged) builds them with the
NPCs' `MeshService.CreateNpcWeapon` on the body's own slot bones. The slot is `ItemInstanceExtension.GetHolsterSlotName`,
the one rule for NPCs too: 1H at the belt (`ZS_SWORD`), 2H on the back (`ZS_LONGSWORD`, any 2H flag), bow (`ZS_BOW`)
and crossbow (`ZS_CROSSBOW`) on the back; runes and scrolls have none.

- Shown: equipped and its real item in no hand (`VRPlayerService.HeldItems`) and no hip/shoulder holster
  (`VRCarriedItemsSaveService.Holsters`). In the backpack (its slots too) it's on the body. Drawn from the favorites
  ring or grabbed, the copy goes; put back into the backpack or the ring, it comes back.
- Updated on events only: `NpcEquipmentChanged` (raised by every change of the equipped list, which only the
  `NpcContainerExtension` equip methods write: EquipDomain, the AI's equip/unequip, a dropped weapon, a loaded save),
  `HeroItemsChanged` (every grab, release and holster change moves the item in or out of the inventory) and
  `WorldSceneLoaded` (holsters restored from a save place their items without an inventory change). A new body (armor
  change) builds them again.
- Per frame only the eyes' distance to the shown meshes (their mesh box, no allocations): within 0.2 m (a 2H hilt or
  a bow end over the shoulder) a weapon only casts its shadow, like the hero's head. Hidden with the body during a
  transformation.
- Visual only: their colliders are removed, nothing to grab there (the hip and shoulder holsters are for that).
  Nothing saved.

## Weapons drawn by scripts

Dialogs and cutscenes draw the hero's weapon (`AI_DrawWeapon`, `AI_ReadyMeleeWeapon`, `AI_ReadyRangedWeapon`,
`AI_ReadySpell`) and put it away (`AI_RemoveWeapon`, `AI_UnreadySpell`) - G2's Rod bet, intimidation in The Chronicles
Of Myrtana. Nobody runs the VR hero's own AI queue, so:

- `HeroScriptActionDomain` (owned by `NpcAiService`) picks the weapon when the script says it (the equipped one, after
  an `AI_EquipBestMeleeWeapon` that equips right away; `WeaponDrawRules.ChooseDrawnState`) and runs the step at its
  turn: in a dialog as a `RunCallback` in the queue that carries the hero's lines (`DialogModel.HeroLineQueueNpc`, set
  by `DialogService` on each hero line, else the dialog NPC's), outside one and in mob dialogs right away. The hero's
  `AI_PlayAni`, `AI_PlayAniBS`, `AI_Wait` and `AI_UseItemToState` transitions go the same way, so they keep the
  script's order with the draws. Then `HeroWeaponDrawRequested` / `HeroWeaponRemoveRequested` (or
  `HeroAnimationRequested` / `HeroWaitRequested`). `HeroScriptActionDomain.IsHandled` is the one gate of these
  externals: the animations and waits only with `EnableCutsceneCameras`, the draws always (also in plain dialogs).
- `VrHeroScriptWeaponService` is the one listener of the draw/remove requests and decides hand or body once.
- First person (`VrHeroScriptWeaponService`): the weapon into the VR hand like the favorites ring's - out of a holster,
  else a new item from the backpack the hand grabs (`IVrRig.TryGrabIntoHand` a frame later, then one less in the
  backpack; it stays equipped). Melee and crossbow right, bow left, the other hand if busy, nothing if both are. The
  hand's grab sets the fight mode (`VRWeaponService.UpdateHeroWeaponState`). Removal: an equipped weapon in a hand into
  the backpack with the sheathe sound, equipped again (`VrFavoritesService.KeepTakenWeaponEquipped`). A removal before
  the frame-later grab cancels it (G1's Milten ore scene: draw, animation, remove). XRI keeps a selected item without
  the grip pressed until the grip is released once.
- Seen from a cutscene camera: the service keeps the draw in `VRWeaponService.SetScriptDrawnWeapon` (it wins over the
  hands in `UpdateHeroWeaponState`, the one writer of the hero's fight mode and readied melee weapon) and raises
  `HeroSceneWeaponChanged` (before -> now). `VrHeroScenePose` plays the standing draw of `WeaponDrawRules`
  (`t_Run_2_1H`, `t_1H_2_1HRun`, then `s_1HRun`; sheathing `t_1HRun_2_1H`, `t_1H_2_Run`), the body's weapon copy
  moves to the hand bone (`ZS_RIGHTHAND`, bows and crossbows `ZS_LEFTHAND`) at the track's `DEF_FIGHTMODE` frame
  (`AnimationTrack.GetEventTime`), with the metal/wood draw sound. When the camera ends the service puts the real
  weapon into the VR hand.
- Which item is the equipped melee or ranged weapon: `ItemInstanceExtension.GetEquippedMeleeWeapon` /
  `GetEquippedRangedWeapon` for NPCs, scripts and the VR body alike. Scripts (`NpcHelperService.GetScriptEquipped*`)
  see the VR hero's held, else equipped weapon; fight code (`GetFightEquipped*`) gets null for him - his hits carry
  the held weapon.
- Fists and magic only have the body's animations; the VR hands are the player's own.
- Save/load: nothing saved. A weapon in a hand is in the backpack after loading, still equipped.

## Weapon weight

The grip always stays in the hand - only where the blade or head points follows its weight. Three parts:

- **The weapon's shape** (`VrWeaponShape`): only where the weight sits - center of mass and spread from its colliders' volume (the pre-cached fitted boxes, read on grab - no mesh is read). An axe's volume is in its head, a sword's near the hilt. No mass: C_ITEM.weight is 0 for all weapons, and the simulation only needs ratios (the hand's strength is a multiple of the weapon's pull, so the mass cancels out).
- **The weapon's requirement** (`VrWeaponWeightDomain`): how strong the hand is (`VrItemWeight`): `HoldTorque` against gravity in multiples of the weapon's pull, plus `SwingAcceleration`, how fast it can still turn it. `GetRequirementShare` is the hero's share of the requirement - the lowest attribute / value over its strength and dexterity requirements (the same `GetRequirements` as Core's `MeleeDamageDomain.IsWeaponRequirementMet`), capped to 1, at least `Melee.MinStrengthShare` (35 %); a weapon without a strength or dexterity requirement (orc staffs, G2's mage staff with max mana, mods) counts as met. `GetHandStrength`: the hold is that share (met: 1, holds it level; below 1 it sinks), the swing `Melee.RefSwingAcceleration` (a 120 degree swing in 0.25 s) x `SwingMargin` when met, faded out down to `SwingBlendStartShare` (80 %). So every met weapon follows that swing alike, sword or axe, only a faster one lags; just below the requirement the weapon is held level but slow, at 80 % and less it sinks. Five times that with both hands (`TwoHandsHoldFactor`), only `TwoHandedInOneHandShare` (40 %) for a two-handed weapon in one hand. Set on every grab and hand change, when his strength or dexterity or the option changes (`NpcAttributeChanged`).
- **The swing** (`VrItemWeightSimulation`, one step per rendered frame like the hand is tracked, not per physics step): the direction grip -> center of mass is turned towards the hand with at most that torque, against gravity and momentum. Enough strength for a movement: the weapon is exactly in the hand. Too little: the head is lifted slowly, stays behind a fast swing and goes on when the hand stops, at most 35 degrees. Hand torque = hold x g x lever + inertia x swing acceleration (unit mass: the weapon's mass cancels out). A hand weaker than the pull lets it sink; then its swing is damped (`Weight.WeakHandDamping`, faded in by how much weaker), so it sags to where the hand holds it instead of bobbing. It runs in the rig's tracking space, so walking and turning don't swing it. A blocked weapon loses its momentum and presses on towards the hand by at most 10 degrees.

`VrHeldItemWeight` (`VrInteractable.Weight`) owns all of it in the hand: `GothicGrabInteractable` (its `XriHeldWeightDriver`, per XRI update phase) gives it the grip and moves the body to `Turn`, `VrPhysicsHand` shows the item at the same `Turn`. The hand itself follows only a little: at most 3 cm and 10 degrees. When the second hand takes the weapon or lets go, it hangs on as it is; a hit-stop takes its momentum. Swings are measured from the controllers (`VrSwingSampler`), so the weight never takes a swing away.

## Options

Immersion menu, Gothic.ini `[GOTHIC_VR_IMMERSION]`, all 1 (on) by default. Changes count at once, no restart.

| Option | Off (0) |
|---|---|
| `heroBlock` | no blocking |
| `directionalBlock` | a block covers every side, not only where the hero looks |
| `recoverySwing` | a swing while the weapon recovers does nothing instead of a weak hit |
| `hitStop` | the blade doesn't stop where it hit |
| `weaponWeight` | weapons are weightless in the hand |
| `stabFinish` | any hit finishes an unconscious NPC |

A jump back: the rig asks `VrHeroJumpBackDomain` first on every jump press. In a fight (the hero's fight mode not
`NoWeapon`) with the move stick within 30 degrees of straight back it calls `FightService.TryStartHeroJumpBack`:
`HeroBlockDomain` takes the jump back animation of the fight mode (`AnimationService.GetJumpBackAnimationName`, the
same rule as `AI_Dodge` and the NPCs' jump back), sets the hero's `JumpBackUntil`/`JumpBackForward` and returns the
animation's root motion distance and length. The domain slides the rig that far, fast at first, along the ground (no
lift). Until then `HeroBlockDomain.TryBlockHeroHit` lets melee hits from within 90 degrees of the jump's forward
miss (OpenGothic `isJumpBack` + `isInJumpBackAngle`); arrows and spells aren't asked. For
`FightConst.HeroJumpBackCooldownSeconds` (0.5 s) after it ends no new one starts (the press is used up, no jump).
The domain stops the slide early - and calls `FightService.EndHeroJumpBack` - when movement is locked, the rig
climbs, is teleported or leaves the ground (within the rig's grounded grace time of about 0.12 s). The animation rule
gives the plain `T_JUMPB` without a weapon (`AI_Dodge`); the NPCs' fight jump back maps that to the fists first.

## Where does my change go?

| You want to ... | Go to |
|---|---|
| change when a swing counts | `VrSwingSampler` (thresholds: `VRPlayerWeaponInteraction` prefab fields -> `WeaponPhysicsConfig` -> `VrSwingThresholds`) |
| change the attack or the recovery | `VrWeaponAttackDomain`, recovery times in `VRConstants.Melee`; Gothic.ini `recoverySwing` |
| change the fist rules | `VrFistDomain`, tunables in `VRConstants.Melee` |
| change the stab finish | `VrStabFinishDomain`, `VRConstants.Melee`; Gothic.ini `stabFinish` switches it |
| change what a block is | `VrHeroBlockDomain` (props), `VRContextHeroBlockService` (the rule), `Melee.BlockConeHalfAngle`; Gothic.ini `heroBlock`, `directionalBlock` |
| change the jump back | `VrHeroJumpBackDomain` (input, slide), `HeroBlockDomain` (distance, which hits miss) |
| change the hit sound or particles | `HitEffectDomain` (Core) |
| change the sound of items hitting the world (a blade on a wall, a dropped item) | `ItemImpactService` (Core: speed, volume), `GroundSoundService.GetSurfaceMaterial` (surface) |
| change the hit-stop | `VRConstants.Melee` (`HitStop*`), `VrWeaponWeightDomain`; Gothic.ini `hitStop` |
| change how heavy weapons feel | how strong the hand is: `VRConstants.Melee` (`RefSwingAcceleration`, `SwingMargin`, `SwingBlendStartShare`, `TwoHandsHoldFactor`, `TwoHandedInOneHandShare`, `MinStrengthShare`); how far it hangs and the hand follows: `VrHeldItemWeight`; how it swings: `VrItemWeightSimulation`, `Melee.Weight.WeakHandDamping`; Gothic.ini `weaponWeight` |
| change damage or finish decisions | `FightService`, `MeleeDamageDomain` (Core, not VR) |
| change who is spared from the hero's hits, what a fight is, the bump | `FriendlyFireDomain`, `FightConst.FriendlyFire*` (Core); the hold before an enemy: `VrWeaponAttackDomain`, `VrFistDomain`, `Melee.SparedContactHoldSeconds` |
| change which hit vibrates how | `VrHapticsService` |
| change which weapon shows where on the hero body, or when | `ItemInstanceExtension.GetHolsterSlotName` (slot, NPCs too), `VrHeroBodyWeapons` (when), `VrHeroBodyWeaponSlot` (eye clearance) |
| change a weapon's hitboxes | `VobItemFittedColliderCacheCreatorDomain` (then bump the cache version) |
