# VR magic

How the hero casts runes and scrolls with his real hands in VR: aimed spells, charged spells, thrown spells,
transformations and telekinesis. Gothic's rules (the Daedalus spell protocol, damage per level, who reacts) stay in
the scripts and Core and are the same for NPC casters; VR turns triggers and hand movement into the engine's calls.
Why it's built this way: Docs/adr/2026-11-03-vr-magic.md. Melee and ranged are in `Docs/vr-melee.md` and
`Docs/vr-ranged.md`.

## Who owns what

| Class | Owns |
|---|---|
| `VRVobItem` (VR adapter) | adds `VRRuneCaster` to a grabbed rune/scroll (and to the favorites ring's invisible rune, `RingHand`) |
| `VRRuneCaster` (VR adapter) | one readied rune/scroll: the trigger as cast key, the Daedalus protocol (`Spell_ProcessMana`, `Spell_ProcessMana_Release`, `Spell_Cast_<name>`), mana ticks, the cast's effect (`SpellHit`), scroll use-up, the charge state machine of throwable spells |
| `VRSpellFx` (worker of the caster) | what a spell looks and sounds like: the effect in the hand, charging effects and light at the body, cast effects and light, collision effects, invest/cast sounds, the Light spell |
| `VRSpellThrow` (worker of the caster) | throwable spells: the swing's direction/speed/gravity/homing, the flying `Projectile` and its hits |
| `VrThrowSwingDomain` (VR domain, worker of `VRSpellThrow`) | the throwing controller's velocity over the last 0.1 s, and whether it was lost meanwhile |
| `VrSpellLockDomain` (VR domain, worker of `VRPlayerService`) | lock-on for throwable spells held in a hand: the rune hand's trigger locks the NPC it points at, keeps it while held, breaks it (down, out of `VRSpellThrow.Range`, out of sight); ticked by the caster via `VRPlayerService.TickSpellLock` |
| `VRTelekinesisSpell` (worker of the caster) | Telekinesis: trigger 1 extends the distance grab, trigger 2 pulls the hovered item (no Daedalus, no mana; a mod's puzzle item - The Chronicles Of Myrtana's `TELEKINESIS_ISTRIGGERITEM` says yes, asked by `KmLibEmulationDomain` through `VmExternalService.TryTelekinesisScriptTrigger` - fires its script instead of flying). Only a pull that starts uses the cast up; trigger 2 with nothing hovered is a miss (logged), the spell stays prepared (`Docs/adr/2026-12-22-telekinesis-missed-pull.md`) |
| `VRTelekinesisPreview` (worker of `VRTelekinesisSpell`) | while telekinesis is drawn: the faint names of the nearest items in view within `TelekinesisPreviewRadius` (one `OverlapSphereNonAlloc` at 4 Hz, at most `TelekinesisPreviewMaxNames`, sight rays to the world); ticked by the caster while the spell can be cast, off once a pull starts, knocked out or the rune is gone (a missed pull keeps it). Pulling still needs the hand's hover |
| `VRChainLightning` (VR adapter) | G1's chain lightning while invested |
| `VRSpellTransformService` (VR) / `VRSpellTransformPuppet` (VR adapter) | transformation scrolls: the monster puppet, camera and guild swap, transforming back |
| `VRPlayerService` (VR) | spell targeting with the rune hand's aim ray (`GetSpellTarget`: an own sphere cast on `IVrRig.TryGetAimRay` - XRI hovers no far targets with a hand that holds something), the lock-on's state (`SpellLockTarget`, the only owner of the throw's target; `IsSpellLockActive` blocks dialogs like targeting), telekinesis range |
| `VRFocus` (VR adapter) | an NPC's highlight and name while hovered or locked (on `HeroSpellTargetLocked` if it is `SpellLockTarget`, until that changes: brighter, name readable at range); an item's faint name while previewed by telekinesis (`SetPreviewed`: name only, `TelekinesisPreviewNameAlpha`/`Scale`, no brightness - a hover wins) |
| `VRWeaponService` (VR) | a readied rune is `WeaponState.Mage` for the NPCs (`SetRuneReadied`) |
| `VmCacheService` (Core) | spell data, `spellFXInstanceNames` (`TryGetSpellMfxName`), VISUALFX keys, damage per level |
| `HeroSpellStateDomain` (Core) | sleep/freeze on the hero; `IsCastBlocked` (knocked out, asleep, frozen) |
| `FightService` (Core) | what a spell hit does: damage, AOE fan-out, `PERC_ASSESSMAGIC` on the target |
| `StatusBarAdapter` (Core adapter) | the hero's mana bar: shows on `HeroManaBarRequested`, follows `NpcAttributeChanged` |

Constants: `DaedalusConst` (`SplSendCast`/`SplSendStop`/`SplNextLevel`, `ZsMagicFreeze`, `SpellFxInstanceNames`),
`SpellConst` (AOE, summon, throw and spread spell names). Tunables: `VRConstants.Magic` (`MinSpellCastSeconds`,
`SpellThrowSpeedMultiplier`, `SpellThrowFullSwingSpeed`, plus the throw and
homing values `MaxSwingFactor`, `HandVelocityWindow`, `MinHomingSwingFactor`, `MinThrowDirectionSpeed`,
`DroppedSpellSpeed`, `HomingConeDegrees`, `HomingDegreesPerSecond`, `DefaultThrowRange`, and the lock-on values
`MinLockedSwingFactor`, `LockSightCheckSeconds`, `LockLostSightSeconds`, `LockRangeHysteresis`,
`LockFocusBrightness`, `LockNameFullSizeDistance`), the Immersion options "Single-use scrolls" (Gothic.ini
`scrollsSingleUse`) and "Thrown spells" (`throwableSpells`), names in `VRConstants.IniNames`.

## Data flow of one cast

1. A rune is grabbed: `VRVobItem` adds `VRRuneCaster`. `Start` sets the hero's active spell, readies the rune
   (`SetRuneReadied`), creates its workers and raises `HeroManaBarRequested(true)`.
2. The trigger is pressed: aiming starts (`ActivateSpellTargeting`), `VRSpellFx` puts the effect in the hand and the
   charging effects at the body, NPCs notice the caster (`SendHeroCasterPerception`).
3. Every `time_per_mana`: one mana (G1; G2 scripts pay on the cast) and `Spell_ProcessMana(level)` with self = hero,
   other = target (`VmGlobalsScope`). `SPL_NEXTLEVEL` grows the charge, `SPL_SENDCAST` casts, `SPL_SENDSTOP` stops.
4. Let go early: `Spell_ProcessMana_Release` decides whether it casts at the level reached.
5. The cast: `Spell_Cast_<name>`, the cast effects, then `SpellHit` (target, AOE or none) -> `FightService`. A
   scroll is used up (`InventoryTransferService` hero owner or the held stack).
6. The rune is let go: the caster is destroyed, effects end, `HeroManaBarRequested(false)`.

A thrown spell (Gothic.ini `throwableSpells`, VISUALFX CAST key with `TARGET` trajectory): the other hand charges with its
trigger; let go, `VRSpellThrow.Aim` reads the swing and `Throw` sends the hand's effect as a `Projectile`. Its hit
raises `SpellHit`/`SpellSpreadHit` like a cast. The swing is the tracked controller's (`VrThrowSwingDomain`), not the
shown hand's, which can be held back. If the headset lost the controller in the last moment
(`IVrInput.IsControllerTracked`), there is no swing to read: the spell flies where the hero looks, at full speed.

Lock-on (rune or scroll in a hand, not ring spells, not the simulator; decision record
`Docs/adr/2026-11-13-vr-magic-lock-on.md`):

1. The rune hand holds its trigger: `VrSpellLockDomain` aims that hand's ray up to `VRSpellThrow.Range`
   (`GetSpellTarget`, not the distance grab's hover) and locks the first standing NPC it points at (`IsDown()` = dead or knocked out, a frozen NPC stays a target). The far
   reach is dropped again; `VRFocus` keeps the highlight and name until the lock ends, wherever the hands point:
   brighter than a hover (`LockFocusBrightness`), the name growing beyond `LockNameFullSizeDistance` so it reads at
   the spell's range. `PlayerService.FocusNpc` is the target (hovering other NPCs doesn't take it meanwhile),
   `TMAG_INIT` plays (the caster, when `TickSpellLock` returns true), `HeroSpellTargetLocked` makes `VrHapticsService`
   tick the rune hand.
2. While locked the caster copies `VRPlayerService.SpellLockTarget` into its spell target every frame, so `Spell_ProcessMana`
   gets it as `other`. Pointing elsewhere keeps the lock.
3. It breaks by itself when the target is down or gone, farther than `Range * LockRangeHysteresis`, or out of sight
   for `LockLostSightSeconds` (`NpcHelperService.HasFreeSight`, Gothic's sight rule: leaves and bushes don't block;
   checked every `LockSightCheckSeconds`). Then `HeroSpellTargetLockLost` vibrates, and the trigger must be let go
   before it locks again. Letting go of the trigger or the rune unlocks quietly.
4. A release while locked: `Aim` points at the target's `GetAimPoint()`, no gravity, the swing sets the speed (at
   least `MinLockedSwingFactor`), and `Throw` homes on the target at `HomingDegreesPerSecond` instead of searching
   the homing cone.

The search shows nothing, only the lock does (highlight, vibration) - a quiet feature. The help panel's Magic tab
mentions it in one sentence (`vr.help.magic.text`).

Spells aimed at doors and chests (C_Spell.targetCollectType has the scripts' `TARGET_TYPE_MOB`: The Chronicles Of
Myrtana's pick-lock, a Gothic 2 mod): VR has no Gothic focus, so on the trigger press `VRRuneCaster.FocusLockedMob`
takes the locked door/chest the head looks at or the rune hand points at (`VrLockTouchService.FindAimedLock`, within
the spell's `targetCollectRange`, `SpellMobFocusMinAngle` or the wider `targetCollectAzi`, in sight) as
`PlayerService.SpellFocusMob` for the cast, and no NPC. The scripts read it as the hero's `focus_vob`
(`VmIkarusLeGoDomain`: `Hlp_GetNpc(self)` with `focus_vob` is the player's oCNpc in the Ikarus memory,
`IkarusLoopCompiler.NpcSymbolAddress`; the focus mob is an oCMobLockable whose bitfield is the vob's lock). The
script picks character by character (`SPL_NEXTLEVEL` raises the hero's `Npc_GetActiveSpellLevel`) and clears the
lock bit; the caster then opens the lid/door like a key (`VRContainerDoorPickingInteraction.OnOpenedBySpell`).

## Where does my change go?

| You want to ... | Go to |
|---|---|
| change when a spell charges, casts or stops | `VRRuneCaster` (`Update`, `UpdateHoldToCast`, `TryInvestMana`, `FinalizeCast`) |
| change how a spell looks or sounds | `VRSpellFx` (VISUALFX keys, lights, sounds) |
| change throwing (swing, homing, flight) | `VRSpellThrow` |
| change the lock-on (acquire, break, feedback) | `VrSpellLockDomain`, its highlight in `VRFocus`, its vibrations in `VrHapticsService` |
| change telekinesis | `VRTelekinesisSpell`, its grab in `VRPlayerService`, its item preview in `VRTelekinesisPreview` (values in `VRConstants.Magic.TelekinesisPreview*`) |
| change which door/chest a spell aims at | `VRRuneCaster.FocusLockedMob`, `VrLockTouchService.FindAimedLock` |
| change what a hit does (damage, AOE, reactions) | `FightService`, `VmCacheService.GetSpellDamagePerLevel` (Core, not VR) |
| change when the hero can't cast | `HeroSpellStateDomain.IsCastBlocked` (Core) |
| change the mana bar | `StatusBarAdapter` (Core) |
| change transformations | `VRSpellTransformService`, `VRSpellTransformPuppet` |
