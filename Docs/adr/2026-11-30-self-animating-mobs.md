# ADR: The hero's grab moves mobs that animate themselves, like the original

- Date: 2026-11-30
- Technical details: Docs/mobs.md

## Context

In Gothic 1, chapter 3, the hero and Gorn reach the old monastery ruins. A pillar stands at a chasm: the hero pushes it over and it falls across as a bridge. The pillar has no switch target and no script; it only has its own animation of falling over, with the sound of it scraping and crashing.

In our game the VR grab reached the pillar and did nothing, because grabbing a mob only knew levers that open something, crafting places and mobs with a dialog. The way over the chasm was blocked.

A saved game also kept a lever's or wheel's state, but the mob looked as if it was never used until it was used again.

## Decisions

1. **A mob that has its own animation for being used, and nothing else to do, plays it when the hero grabs it.** The pillar falls and lies there as a bridge you can walk on, with its sounds. Not chosen: a special case for the pillar only, which would miss other mobs of this kind in Gothic and in mods.
2. **How far one grab moves such a mob follows the original engine.** A mob at rest goes into its used state and stays there when the hero could step away from it in that state in the original (he can at the pillar, at levers). Otherwise it works once and comes back. A mob in a used state the hero has no animation to step into is final: another grab does nothing. The game data decides it - G1's hero has `t_Lever_Stand_2_S1` but no `t_PILLAR_Stand_2_S1` - so the fallen pillar can't be lifted again, as players know it from Gothic, while a lever can be pushed back. Levers and wheels with a trigger target take the same one-step rule but are never final, since a gate or a code may need the way back. Not chosen: final whenever the hero can leave the mob in that state, which would also have locked every lever without a target.
3. **A mob can't be used again while it still moves.** A second grab doesn't lift a pillar halfway down or swing a lever back halfway, as in the engine, which waits for the animation. This holds for levers and wheels too.
4. **After a load, a used mob shows its used pose at once, silently.** The pillar lies as a bridge, a pulled lever stays down. Not chosen: replaying the animation after the load, which would make the bridge fall again with its crash in front of the player.
5. **A mob that leaves the player's surroundings while moving finishes at once.** When it is near again it shows where it ended, instead of going on from the middle.
6. **The fallen pillar's collision moves with it, without an extra physics body.** It is one object moving for a few seconds. Not chosen: a moving physics body for the mob, which would change how the hands and the game's triggers see it.

## Consequences

- The old monastery ruins can be crossed in VR, and a saved game keeps the bridge.
- The bridge stays a bridge: grabbing it while crossing does nothing.
- A mob with several states moves one state per grab; the original steps through all of them in one use. None of this kind is known yet.
- The VR grab gives no extra vibration for using a mob; the hero's own body plays no animation for it.
