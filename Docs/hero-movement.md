# Hero and NPC movement

A map of the code that moves the hero's and the NPCs' bodies beyond walking: speeds, jumps and falls, fall damage, the
lying landing, slides down steep slopes, ledges and ladders. Gothic's values come from the scripts (`GIL_VALUES` of
the guild: `STEP_HEIGHT`, `SLIDE_ANGLE`, `FALLDOWN_HEIGHT`, ...), so mods and monsters bring their own. Core paths are
under `Assets/Gothic-Core/Scripts/`, VR paths under `Assets/Gothic-VR/Scripts/`.

Decisions: `Docs/adr/2026-11-29-hero-speed-from-animations.md`, `Docs/adr/2026-11-29-hero-jump-fall.md`,
`Docs/adr/2026-11-29-slope-slide.md`, for ledges `Docs/adr/2026-10-28-vr-ledge-climbing.md`.

## The hero, each frame

1. `VrHeroJumpFall` (VR adapter, next to VRPlayer) measures the body from the rig port `IVrRig`: feet, grounded,
   jumping, climbing, gravity, ground snap, the ground straight under the feet (`IVrRig.TryGetGround`), the run speed
   (`VrHeroSpeeds.RunThreshold`). That is one `HeroBodySample` (`Models/Movement/`).
2. It calls `Services/Movement/HeroBodyService.Tick` - the only entry point. It decides the order:
   - `HeroFallService` first: the phases from `Domain/Movement/HeroAirborneDomain` (jump, fall, fall flat,
     landing, running jump and its `TakeOffVelocity`), BS_JUMP / BS_FALL, fall damage at the landing
     (`NpcFallDomain.GetFallDamage`, raised as `GlobalEventDispatcher.FallDamage`, applied by `FightService`), the
     lying landing's timeline (`HeroLanding.StandUpStart / StandUpEnd`), `GlobalEventDispatcher.HeroLanded`.
   - `HeroSlideService` second: `Domain/Movement/SlopeSlideDomain` on a `SlopeSlideState` - slide or not, its speed,
     no take-off from steep ground.
3. It applies the returned `HeroBodyResult` to the rig: `IVrRig.SlideVelocity`, `IVrRig.IsTakeOffBlocked`. Its
   `AirEvent` is what the fall handled this frame: on `JumpStarted` a running jump (`HeroFallService.IsRunningJump`)
   becomes `IVrRig.SetLeapVelocity` in the direction of `HeroFallService.TakeOffVelocity` - Core's one measurement.

Teleports go to `HeroBodyService.OnTeleported`. The services' own `Tick` and `OnTeleported` are internal: a platform
never ticks them itself (Flat would feed the same `HeroBodySample`).

## The hero's VR body and rig

| Class | Owns |
|---|---|
| `Adapters/Player/VRHeroMovement` | the only writer of the rig's speeds (land speeds, water's and a transformation's wishes via `VRHeroSpeedService.SetHeroSpeedOverride`), BS_STAND / BS_WALK / BS_RUN / BS_SNEAK - while sliding the one Core decides (`HeroSlideService.TryGetLocomotionBodyState`: BS_STAND) |
| `Services/VRHeroSpeedService` (PlayerScope) | the land speeds (`HeroSpeeds`): the body's animation speeds (`HeroBodySpeeds`), else the rig's own (`IVrRig.DefaultMoveSpeed` / `DefaultRunSpeed`), the speed potion (`IsHeroSpeedBoosted`); the overrides (`HeroSpeedOverride`, water first, `GetOverrideSpeeds`) |
| `Adapters/Player/VrHeroLocomotion` (worker of VRHeroBody) | the body's walk/run/sneak, jump and fall animations, S_SLIDE / S_SLIDEB; measures the loops' speeds |
| `Adapters/Player/VrHeroDownPose` (worker of VRHeroBody) | lying and getting up, following HeroFallService's times (`DownReason`, `VrHeroDownAnimations`); a teleport (`IVrRig.Teleported`) ends the lying |
| `Adapters/Player/VRSwimDive` | BS_SWIM / BS_DIVE, the water's speed wish (half the land walk without the potion, cleared on WorldSceneLoaded) |
| `Interaction/Backends/Xri/XriRig` | `IVrRig` on XRI: grounded grace, ground snap, gravity, leap |
| `Interaction/Backends/Xri/XriSlopeSlide` (worker of XriRig) | the ground ray (Default layer only), the slide as a body transformation, `SlopeSlideDomain.RemoveUphill` on the stick |
| `Interaction/Backends/Xri/GothicJumpProvider` | the jump's rise, refuses the take-off when blocked, ledge jumps |

## NPCs

`Adapters/Npc/NpcJumpFall` (added to the NPC on demand, asleep while nothing happens, only within 40 m of the hero)
keeps the state switch, the fall and the landing, and keeps a body without physics (a fight move) on the ground
(`FollowGround`, `Docs/npc-ai.md` > Obstacles on the way). AI code reaches it through `Domain/Npc/INpcJumpFallFactory`:
`NpcChaseMovement` (climb, ladder, safe drop ahead), `AbstractWalkAnimationAction2` (ladders on a route),
`NpcWalkObstacleDomain` (a blocked walk or run: the obstacle probe and its climb, `Docs/npc-ai.md` > Obstacles on the
way), `SpellHitDomain` (Windfist's throw). Its plain workers in `Adapters/Npc/`, internal to Core - nothing else uses them:

| Class | Owns |
|---|---|
| `NpcMoveBody` | what all of them ask of the body: rest height, guild rules, can it move, ground below, the wall ahead of a fall or slide (near-vertical hits only), the obstacle ahead of a blocked walk, physics on/off, tracks |
| `NpcSlopeSlide` | the slide: start (not uphill), wall look-ahead, held on the ground, off an edge into NpcJumpFall's fall; logs `[NpcSlide]` |
| `NpcLedgeClimb` | ledge climbs (`LedgeService.ProbeNpcClimb`; a blocked walk or run, a chase below its target) and ladders (NavMesh links, root lift per animation) |
| `NpcAnimationSequence` | animations one after another for a landing or a climb |

The rules: `Domain/Npc/NpcFallDomain` (can it move, fall damage, safe height, lying depth), `SlopeSlideDomain`
(shared with the hero), `LedgeService` / `LedgeProbeDomain`, `FallPose` (HUMANS.MDS fall sets).

## Ledges and ladders (the hero)

The hero's ledge climbing in VR has its own map: `Docs/ledge-climbing.md`. Its Gothic values (`LedgeRules`, also
`SLIDE_ANGLE` / `SLIDE_ANGLE2` for slides) come from `LedgeService.HeroRules` / `GetRules(guild)`.

## Where does my change go?

| You want to change ... | Put it into |
|---|---|
| when a jump or fall starts, falls flat, lands | `HeroAirborneDomain` (with `HeroAirborneDomainTest`) |
| fall damage | `NpcFallDomain.GetFallDamage` (hero and NPCs) |
| when the hero isn't tracked / doesn't slide | `HeroFallService.GetHold` / `HeroSlideService.GetHold` (`HeroSlideHold`) |
| the body state the scripts see while he slides | `HeroSlideService.TryGetLocomotionBodyState` |
| which ground slides, how fast, debounce, blocks | `SlopeSlideDomain` (with `SlopeSlideDomainTest`) |
| the order of the hero's rules per frame | `HeroBodyService` |
| what the VR rig does with a slide or jump | `XriSlopeSlide`, `GothicJumpProvider`, `XriRig` - executing only |
| the hero's speeds | `VRHeroMovement` / `VRHeroSpeedService` (`VrHeroSpeeds`, `VRConstants.Movement`) |
| an NPC's fall, landing, climb or slide | `NpcJumpFall` and its worker for that move |

## Pitfalls

- Nothing here is saved: a loaded game starts standing on the ground.
- Ground for slides and the jump block is the Default layer only (world and solid VOBs) - an NPC or item under the
  feet is no slope. NPCs' ground rays use the same layer.
- A slide off an edge falls from the edge: the platform counts the sliding hero as grounded, so the fall starts at
  the last grounded frame - a few cm lower by the rig's grounded grace
  (`HeroAirborneDomainTest.SlideOffAnEdgeFallsFromTheEdge`). No slide starts while the fall's phase isn't Grounded
  (`HeroSlideHold.Airborne`).
- `SlopeSlideDomain` is a static class: a stateless rule set shared by a service and an adapter, its state passed in.
