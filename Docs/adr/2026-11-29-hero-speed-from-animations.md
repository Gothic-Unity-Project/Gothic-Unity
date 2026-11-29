# ADR: The VR hero moves at the speed of his own steps

- Date: 2026-11-29
- Replaces: decision 7 of [VR movement, trade and theft](2026-11-03-vr-movement-trade-theft.md) (the speed potion as a factor on one base speed)
- Technical details: VrHeroLocomotion, VRHeroMovement, VRPlayerService.HeroSpeeds and HeroSpeedOverride, VrHeroSpeeds, VrHeroSpeedOverride, IVrRig.DefaultMoveSpeed/DefaultRunSpeed, the factors in VRConstants.Movement and VRConstants.Swim (VR)

## Context

The VR hero walked at a fixed 1.5 m/s and sprinted at 3.5 m/s. His VR body plays Gothic's walk and run animations, which cover their own distance per second: in Gothic 1 the walk loop moves 1.37 m/s, the run loop 3.28 m/s and the sneak loop 0.75 m/s for a hero of normal height. The animations were sped up or slowed down to fit, so the steps looked too short or too long, and a sneaking hero moved at walking speed with sliding feet.

The body is scaled to the player's height, so a tall player takes longer steps than a short one.

In Gothic the speed comes from the animation itself: the hero moves as far as the animation's feet carry him. The speed potion swaps in a faster run animation for its time.

## Decisions

1. **The hero moves at the speed of the animation his body plays, times the body's size.** The stick (without sprint) walks with the walk loop's speed, sprint runs with the run loop's speed, crouched he sneaks with the sneak loop's speed. The speeds are read from the hero's animations while the game runs, so Gothic 2, mods and animation overlays bring their own. Not chosen: fixed numbers measured from Gothic 1 (wrong for Gothic 2, mods and the speed potion).
2. **The speed potion runs with its own run animation** (Gothic's sprint animation of the potion). Walking and sneaking stay as they are, like in Gothic, where the potion only has a run animation. A potion whose overlay has no run animation (a mod) keeps the old rule: walking and running half again as fast. Not chosen: half again as fast always (the run animation would not fit its speed).
3. **Running starts halfway between walking and running speed,** the same for the body's run animation and for what the scripts see (running for them). So the stick walks, sprint runs, and NPCs see a walking hero as walking. Running still stays on for a moment after slowing down, and a teleport still counts as running.
4. **Crouched is always sneaking speed,** also without the sneak talent: the body sneaks then, only the scripts see a walking hero, as before. Sprint does nothing while crouched, like in Gothic.
5. **Walking and running are 1.4 times as fast as Gothic's loops, and the loops play 1.4 times as fast.** At 1x the hero felt slow in VR (playtest); the feet still match the ground because the steps speed up by as much. Sneaking keeps the loop's own speed. Not chosen: Gothic's speeds exactly (too slow in VR), faster without faster steps (sliding feet).
6. **Without an animated VR body** (body switched off, an armor that can't be built, a mod without walk or run animations) the hero moves at the VR rig's own speeds (1.5 and 3.5 m/s), with a warning in the log when animations are missing. The rig says what its own speeds are (its configured ones, which setting its speeds never changes). Not chosen: a copy of the numbers in our code, or reading them from the rig once at the start (wrong if water or a transformation changed them first).
7. **One owner of the rig's speeds: VRHeroMovement.** Water and a transformation no longer set the rig's speeds and put back their own copy of the land speeds afterwards. They tell VRHeroMovement which speeds they want instead, and take that back when they end. When both want something, water goes first. The land speeds (the body's or the rig's own, with the speed potion) are worked out in one place. Not chosen: each one setting the rig itself (four copies of the land speeds, the prefab speeds for a moment after leaving the water, and every new speed source would touch all of them).
8. **Wading and swimming move at half the hero's walk speed,** and follow it, so a tall hero wades faster than a short one. Before, it was half the rig's own 1.5 m/s, also when he walked at 1.9 m/s on land. Running is still off in the water.

## Consequences

- At full stick the walk and run animations play 1.4 times as fast as in Gothic, the sneak animation at its normal pace; a half pushed stick still slows them down.
- A hero of normal height is a bit faster than before (about 1.9 instead of 1.5 m/s walking, 4.6 instead of 3.5 m/s running); a tall player is faster than a short one.
- Leaving the water or turning back from a monster, the hero gets his land speeds again at once, without a short moment at the rig's 1.5/3.5 m/s.
- A transformed hero moves at the monster's speeds, the speed potion doesn't speed him up. In knee-deep or deeper water the water's speed counts, also for a transformed hero, and also when he transformed while wading (before, the monster's speeds counted then).
- Moving sideways while sprinting is faster than Gothic's side step animation (the VR rig has one speed for all directions), so the feet can still slide there.
- Nothing is saved: the speeds are read again from the animations.
