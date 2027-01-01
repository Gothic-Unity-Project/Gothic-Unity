# ADR: The VR hero moves as fast as Gothic's hero

- Date: 2026-11-29
- Replaces: decision 7 of [VR movement, trade and theft](2026-11-03-vr-movement-trade-theft.md) (the speed potion as a factor on one base speed)
- Technical details: VrHeroLocomotion, VRHeroMovement, VRHeroSpeedService (HeroSpeeds, HeroSpeedOverride, its priority list), VrHeroSpeeds, VrHeroSpeedOverride, IVrRig.DefaultMoveSpeed/DefaultRunSpeed, the factors in VRConstants.Movement and VRConstants.Swim (VR)

## Context

The VR hero walked at a fixed 1.5 m/s and sprinted at 3.5 m/s. His VR body plays Gothic's walk and run animations, which cover their own distance per second: in Gothic 1 the walk loop moves 1.37 m/s, the run loop 3.28 m/s and the sneak loop 0.75 m/s for a hero of normal height. The animations were sped up or slowed down to fit, so the steps looked too short or too long, and a sneaking hero moved at walking speed with sliding feet.

The body is scaled to the player's height, so a tall player takes longer steps than a short one.

NPCs and monsters move at their animations' own speed. Who escapes whom depends on the hero's speed next to theirs: in Gothic he runs exactly as fast as other humans, and wolves, orcs and goblins catch him.

In Gothic the speed comes from the animation itself: the hero moves as far as the animation's feet carry him. The speed potion swaps in a faster run animation for its time.

## Decisions

1. **The hero moves at the speed of the animation his body plays, the same for every player height.** The stick (without sprint) walks with the walk loop's speed, sprint runs with the run loop's speed, crouched he sneaks with the sneak loop's speed. The speeds are read from the hero's animations while the game runs, so Gothic 2, mods and animation overlays bring their own. Not chosen: fixed numbers measured from Gothic 1 (wrong for Gothic 2, mods and the speed potion), and times the body's size (a tall player would outrun monsters, a short one couldn't flee). The body's size only changes how fast the animation plays, so the feet still match the ground.
2. **The speed potion runs with its own run animation** (Gothic's sprint animation of the potion). Walking and sneaking stay as they are, like in Gothic, where the potion only has a run animation. A potion whose overlay has no run animation (a mod) keeps the old rule: walking and running half again as fast. Not chosen: half again as fast always (the run animation would not fit its speed).
3. **Running starts halfway between walking and running speed,** the same for the body's run animation and for what the scripts see (running for them). So the stick walks, sprint runs, and NPCs see a walking hero as walking. Running still stays on for a moment after slowing down, and a teleport still counts as running.
4. **Crouched is always sneaking speed,** also without the sneak talent: the body sneaks then, only the scripts see a walking hero, as before. Sprint does nothing while crouched, like in Gothic.
5. **Walking and running are exactly as fast as Gothic's loops,** also with the speed potion. Not chosen: 1.4 times as fast, tried first because 1x felt slow in VR (playtest). NPCs and monsters stay at 1x, so the hero outran humans, goblins and golems, kept up with orcs and nearly with wolves, and with the potion outran snappers - fleeing and chases were no longer Gothic's.
6. **Without an animated VR body** (body switched off, an armor that can't be built, a mod without walk or run animations) the hero moves at the VR rig's own speeds (1.5 and 3.5 m/s), with a warning in the log when animations are missing. The rig says what its own speeds are (its configured ones, which setting its speeds never changes). Not chosen: a copy of the numbers in our code, or reading them from the rig once at the start (wrong if water or a transformation changed them first).
7. **One owner of the rig's speeds: VRHeroMovement.** Water and a transformation no longer set the rig's speeds and put back their own copy of the land speeds afterwards. They tell VRHeroMovement which speeds they want instead, and take that back when they end. When both want something, water goes first; that order is written down as a list in one place, so adding a third source (a mount, a slowing spell) can't swap it by accident. The land speeds (the body's or the rig's own, with the speed potion) and these wishes are kept in one place of their own, not in the big player service. Not chosen: each one setting the rig itself (four copies of the land speeds, the prefab speeds for a moment after leaving the water, and every new speed source would touch all of them).
8. **Wading and swimming move at half the hero's walk speed without the speed potion,** and follow it. The potion doesn't make him faster in the water, also not a mod's potion that speeds up walking. Before, it was half the rig's own 1.5 m/s, whatever his speed on land. Running is still off in the water.

## Consequences

- At full stick the animations play at Gothic's pace for a hero of normal height, slower for a tall player and faster for a short one; a half pushed stick still slows them down.
- The hero is a bit slower than before (in Gothic 1 1.37 instead of 1.5 m/s walking, 3.28 instead of 3.5 m/s running, 0.75 instead of 1.5 m/s sneaking). He runs exactly as fast as human NPCs and no longer gains distance on them.
- Walking may feel slow in VR. A faster walk alone would hardly touch fleeing and chases, those depend on the run.
- Leaving the water or turning back from a monster, the hero gets his land speeds again at once, without a short moment at the rig's 1.5/3.5 m/s.
- A transformed hero moves at the monster's speeds, the speed potion doesn't speed him up. In knee-deep or deeper water the water's speed counts, also for a transformed hero, and also when he transformed while wading (before, the monster's speeds counted then).
- Moving sideways while sprinting is faster than Gothic's side step animation (the VR rig has one speed for all directions), so the feet can still slide there.
- Loading a save or changing the world while wading or swimming gives the hero his land speeds and sprint back; the water's speeds come back only if he is in water again.
- Nothing is saved: the speeds are read again from the animations.
