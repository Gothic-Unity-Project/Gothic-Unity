# Ledge climbing

The VR player climbs exactly the ledges Gothic's hero can climb: by gripping the lip and pulling up, by a comfort
fade, or by teleporting onto the top. XRI backend only.
Why it's built this way: Docs/adr/2026-10-28-vr-ledge-climbing.md.
Jumps, falls, slides down slopes, NPC climbs and the hero's speeds around it: Docs/hero-movement.md.

## Gothic's rules (Core)

No world data marks a ledge. ZenGin decides from the geometry and the hero's guild values (OpenGothic
`Npc::tryJump`, `MoveAlgo::climbMove`). The values are in the `GIL_HUMAN` slot of `GIL_VALUES` (cm, degrees):

| Value | G1 / G2 | Use |
|---|---|---|
| `STEP_HEIGHT` | 60 | below it: no ledge, a step |
| `JUMPLOW_HEIGHT` | 105 | below it: band Low (a big step) |
| `JUMPUP_HEIGHT` | 200 | below it: band Mid (pull up); up to `JUMPUP + JUMPLOW` (305): band High (jump up, hang) |
| `JUMPMID_HEIGHT` | 205 | never decides for humans, `JUMPUP_HEIGHT` is checked first |
| `SLIDE_ANGLE` | 45 / 50 | a steeper top isn't a ledge |
| `CLIMB_HEADING_ANGLE` | 45 / 50 | the player must look at the wall (jump) |

A ledge is climbable if the top is walkable, the body fits on top (capsule check) and has headroom on the way up.
Gothic probes 55 cm in front of the body and stands there after the climb. NPCs and loose items are never ledges, but
they block room and headroom.

- `Models/Movement/*`: `LedgeRules` (values in m), `LedgeBody` (capsule + layers), `LedgeInfo` (result), `LedgeBand`.
- `Domain/Movement/LedgeProbeDomain`: the probes - `ProbeAhead` (jump), `ProbeEdge` (a point near a lip, a hand),
  `ProbeTop` (a teleport target, walks back to the lip). `ProbeEdge` takes a `reach` (the jump reach): the top is
  then also searched that much higher, lower and further along the approach, one ray down per 15 cm, the walkable hit
  nearest to the hand wins. The other checks (wall, height band, room on top) are the same; reach 0 is the old probe.
- `Services/Movement/LedgeService`: reads the hero's values (Gothic's values if the scripts have none) and runs the
  probes. Not VR-specific: Flat jumps and NPCs can use it later.

## VR

All on the XR Origin of `VR - Player XRI.prefab`:

- `VrLedgeReach`: owns whether climbing is on (`Climber`: null if there is no rig or no anchor prefab - then
  the other two stay off as well). Moves one `VrLedgeAnchor` per empty hand along the climbable lip it reaches, plus
  the hints (hand half closes, haptic tick, glow strip). Lips count from the floor the player last stood on, so a jump
  doesn't lower them. The ranges are `VrLedgeReachMode`'s (plain C#, `Domain/Player/`: Normal / Jump / Blocked from
  `HeroFallService.Phase`, Core's hero jump/fall, updated first thing each frame; logged `[Ledge] ...`, LogCat VR, on
  every change):
  - On the ground (also `Airborne`, a step down): `_touchRange` 0.2 m, with glow the anchor shows from `_glowRange`
    0.45 m; the hand grips the anchor's 0.4 x 0.12 x 0.12 m box on the lip.
  - Jump reach (`Jumping`, and `_jumpReachGrace` 0.2 s after its landing so a grip at the top of a jump that landed a
    frame early still works; not while climbing): `_jumpReach` 0.6 m. `ProbeAtHand` probes with that reach (not again
    while the hand stays within 5 cm of where it last found nothing), the anchor stays on the lip (its glow strip
    too) but its box stretches to the hand (`VrLedgeAnchor.ReachTo`, resized only when the hand moved 1 cm), the hand
    half closes, ticks and the strip glows in full. A placed anchor is kept while the hand is within the reach of its
    lip, beside its box (`_anchorKeepMargin`) and not inside the wall. While the hand's direct grab range touches
    another interactable (`IVrGrabber.GetTouched`: a ladder, an item) the hand's anchor hides: XRI ranks near
    targets by their attach point, so the stretched box (ranked by its lip) could win over a ladder whose transform is
    further away. The grip pulls the body onto the lip: `VrLedgeAnchor` answers `IVrGripOffset.GetGripOffset` (to its
    box on the lip, zero unless stretched) and `XriInteractableBridge` moves the rig by it (`XriRig.PullBody`,
    `CharacterController.Move`) before XRI's climb holds the hand - from there it's a normal grab (`VrLedgeClimb`).
    Not when another hand already climbs (it would be torn off its lip): that grip holds where it is. Logged
    `[XRI] Grip pull ...` per pulled grip. The anchor shrinks its box by itself when placed, hidden, gripped or let
    go; the anchors hide when the jump reach ends and are placed again with the ground ranges.
  - Falling (`Falling`, Blocked): no anchor, no hints - like Gothic, a falling hero catches no ledge
    (`LedgeService.CanCatchLedge`). The Immersion option `ledgeGrabFalling` allows it, with the ground ranges (not
    the jump reach).
  Holding an item, swimming (grabbing off) and the comfort climb's blink (`IsSuspended`) show nothing, as before.
  Ladders are separate `ClimbInteractable`s, untouched by the reach.
- `VrLedgeClimber` (plain C#, `Domain/Player/`): the player's feet and body (standing height, a crouch doesn't count)
  and the probes from the player's view. The one place the VR side builds a `LedgeBody`.
- `VrLedgeClimb`: what a grip does. Physical: XRI's `ClimbProvider` moves the rig, once pulled up 25 cm and the head
  15 cm above the top the player is put on top (a table's edge alone does nothing). Comfort: fade out, teleport onto
  the top, fade in.
- `VrLedgeLocomotion` (`IVrLedgeHandler`, set with `IVrRig.SetLedgeHandler`): answers the backend's jump
  (`GothicJumpProvider`: comfort climb, or a rise that lifts the hands 15 cm above a High lip) and teleport
  (`XriTeleportAimer`: a target on top of a climbable ledge is valid above the 1.5 m jump limit). The aimer's slope
  limit is `LedgeService.HeroRules.SlideAngle` too, so a teleport onto a ledge checks one Gothic value.

`VR Ledge Anchor XRI.prefab`: `ClimbInteractable` + `XriInteractableBridge` + `VrLedgeAnchor`, on layer 13
`ClimbAnchor` (`Constants.ClimbAnchorLayer`). That layer collides with nothing (collision matrix), only the hands'
near-grab `SphereInteractionCaster` mask sees it: the player's own ground, teleport and room checks never hit an
anchor. Queries without a mask do see its box: leave the layer out (`NpcInitializerDomain`'s spawn check does).

## Settings

Gothic.ini, in the VR menus: `ledgeClimbMode` (Accessibility: pull up / fade), `ledgeHints` (Immersion: off /
glow) and `ledgeGrabFalling` (Immersion, `[GOTHIC_VR_IMMERSION]`: off / on, default off = no ledge grab while falling).
The hand always half closes and ticks near a lip; glow adds the strip on the lip. Menu texts:
`menuitem.ledgeGrabFalling.label` / `.value` / `.description` in the Gothic-UI string table.

## Pitfalls

- XRI reads `JumpProvider.jumpHeight` on every frame of a jump and it isn't metres: `GothicJumpProvider` sets it once
  at take-off from the wanted rise (`GetJumpHeightForRise`, inverse of XRI's force curve, ~5% frame loss covered by
  the 15 cm margin).
- `GothicJumpProvider` copies the local constants of XRI's `JumpProvider.CalculateJumpForceForFrame()` (start
  force 7, end force 5, height clamp 4, divided by 1.5 without gravity) because XRI doesn't expose them. They are
  taken from XRI 3.6.1, which `Packages/manifest.json` pins. On an XRI upgrade, compare them with the new
  `JumpProvider` source and run `GothicJumpProviderTest`. `_maxJumpHeight` (8) is ours: the search's upper bound.
- A climb grab mid-air must end the jump (`GothicJumpProvider.CancelJump`), otherwise XRI replays its rest after the
  climb. Also fixes the same pop on ladders.
- `Physics.autoSyncTransforms` is off: the anchor's Rigidbody is kinematic, and `VrLedgeAnchor.Place` sets its pose,
  which the physics scene sees at once. No global `Physics.SyncTransforms()` (its cost grows with every moved collider
  in the world, e.g. NPCs). A non-kinematic anchor would also fall once placed: `VrLedgeAnchor` warns.
- The jump reach's pull relies on XRI 3.6.1's order: `ClimbInteractable.OnSelectEntered` raises `selectEntered`
  before `ClimbProvider.StartClimbGrab`, which anchors the hand at its world position then. With all
  `allowFree*Movement` on (our settings) the provider keeps that world position, moving the anchor afterwards does
  nothing - so the backend moves the body inside the event: `XriInteractableBridge.PullToGrip`, the only place that
  knows the order (components only answer `IVrGripOffset`). Deferring the move by a frame breaks the pull. If the
  order changes on an XRI upgrade, the hand hangs where it gripped: a frame after a pull of more than 5 cm the bridge
  checks the hand is at its grip and warns once if not (`[XRI] Grip pull: ... off its grip`; a wall that stopped
  the body warns the same way). Without an enabled CharacterController the body doesn't move (warned once).
- Saving while hanging stores a mid-air position.

## Tests

PlayMode `LedgeProbeTest` (bands, room, headroom, slope, hand probes with and without the jump reach, top probes on
primitives) and
`GothicJumpProviderTest` (jump height for a rise).
