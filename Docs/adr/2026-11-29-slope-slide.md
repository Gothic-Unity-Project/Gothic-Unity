# ADR: Sliding down steep slopes

- Date: 2026-11-29
- Technical details: the class docs of SlopeSlideDomain, HeroSlideService and HeroBodyService (Core), NpcJumpFall and NpcSlopeSlide (Core), XriSlopeSlide and VrHeroJumpFall (VR); the map of the movement code: Docs/hero-movement.md

## Context

In Gothic nobody stands on ground that is too steep: the hero and NPCs slide down it, playing the slide animation (facing downhill, or backwards), until the ground is walkable again or they slide off an edge and fall. Each guild has its own limit: humans and most monsters 45 degrees, bloodflies and demons 75, minecrawlers and swampsharks 60. A second value marks ground so close to vertical that it counts as a wall; Gothic leaves it at zero. While sliding the hero can't jump.

In the VR game the hero stood on any slope. Worse, jumping again and again carried him up any slope, even a cliff (play test in Mroczne Tajemnice, a Gothic 1 mod). NPCs never slid either.

## Decisions

1. **The hero and NPCs slide on ground steeper than their guild's slide angle, with Gothic's two values.** One rule for both, the angles come from the scripts, so mods and monsters bring their own. Flying monsters never slide, like they never fall.
2. **The slide is gravity along the slope, like OpenGothic, but never faster than 6 m/s.** Gothic has no limit; in VR a long slide would get uncomfortably fast. Not chosen: a fixed slide speed (the slide would feel the same on 46 and 80 degrees).
3. **No jump from ground steeper than the slide angle, at once, also before a slide has begun.** This is the fix for climbing a slope by jumping. Only the world and solid objects count as ground here: standing on an NPC, a monster or an item never blocks the jump. Not chosen: blocking the jump only while sliding (a quick jump right after landing would still work).
4. **The slope must be steep for a fifth of a second before the slide begins, and walkable for a tenth before it ends.** A single steep triangle of a rock or a mesh seam doesn't make anybody slide. Stairs don't either: only the ground straight under the feet counts, not the step edges beside them. For NPCs the time counts only while they walk over the steep ground: when they stop, it starts again.
5. **While the hero slides, the stick can't walk him up the slope; sideways and downhill stay free.** In Gothic the player has no control at all while sliding. In VR steering sideways helps to stay on the slope and keeps the player in charge of his view. Not chosen: no stick at all (a sudden loss of control in VR), or the stick fighting the slide (he could walk up again).
6. **A slide is no fall.** Sliding down a 50 m hillside costs no hit points; only when he slides off an edge does a normal fall begin there, with its damage counted from the edge. The scripts see a standing hero while he slides (like OpenGothic), so no footsteps and no "running" for the NPCs.
7. **A slide that gets nowhere (a wall, a crevice, a rock) ends, and he stands there.** No new slide until he moved half a meter away or stood on walkable ground. Otherwise he would be stuck in the slide pose.
8. **NPCs slide when they go down or across steep ground; walking up it stays walking.** In Gothic a slope too steep to walk up stops an NPC like a wall. Our NPCs move by their animations and their routes were never built around this; a slide back down would loop with the walk up again. Not chosen: Gothic's wall for NPCs (left for later, needs the route walking to know about it).
9. **NPCs slide only near the hero (40 m), like they fall only there.** Far away the world isn't loaded under them.

## Consequences

- Nothing new is saved: a loaded game starts standing.
- An NPC that dies, is knocked out or starts swimming mid-slide stops sliding at once. A dead or unconscious body stays as its death or knockout left it; any other gets its physics back. A fall or a climb still ends on the ground first, without the landing or idle animations.
- Not checked while climbing, swimming or wading, lying after a fall, after a teleport, while sitting or using something, or while transformed into a monster: the transformed hero still stands on any slope (his monster's own angle isn't applied yet).
- The hero with no slide animation in his model (a mod) still slides, with his normal animations.
- The fall is checked before the slide each frame, in Core (HeroBodyService): a landing on a steep slope is a landing, the slide begins after it, and no slide begins while he is in the air. A platform only measures the body and applies the result; the standing body state while sliding is Core's too, the platform asks for it before it sets walking or running.
- Flat mode can feed the same rules from its own controller once it runs again, through the same entry point.
