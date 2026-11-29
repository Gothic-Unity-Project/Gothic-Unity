# ADR: The VR hero moves at the speed of his own steps

- Date: 2026-11-29
- Replaces: decision 7 of [VR movement, trade and theft](2026-11-03-vr-movement-trade-theft.md) (the speed potion as a factor on one base speed)
- Technical details: VrHeroLocomotion, VRHeroMovement, VrHeroSpeeds, the factors in VRConstants.Movement (VR)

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
6. **Without an animated VR body** (body switched off, an armor that can't be built, a mod without walk or run animations) the hero moves at the VR rig's own speeds (1.5 and 3.5 m/s), with a warning in the log when animations are missing.

## Consequences

- At full stick the walk and run animations play 1.4 times as fast as in Gothic, the sneak animation at its normal pace; a half pushed stick still slows them down.
- A hero of normal height is a bit faster than before (about 1.9 instead of 1.5 m/s walking, 4.6 instead of 3.5 m/s running); a tall player is faster than a short one.
- Water and a transformation into a monster keep setting their own speeds, the land speeds come back afterwards. The speed potion no longer speeds up a transformed hero.
- Moving sideways while sprinting is faster than Gothic's side step animation (the VR rig has one speed for all directions), so the feet can still slide there.
- Nothing is saved: the speeds are read again from the animations.
