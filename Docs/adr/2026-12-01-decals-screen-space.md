# ADR: Decals are drawn on the ground (treasure X marks)

- Date: 2026-12-01
- Technical details: Docs/world-lighting.md

## Context

Gothic 2 marks a place to dig with a decal on the ground: a red-and-black X painted onto the soil. The treasure itself is an invisible usable object below it. Our decals were placed twice their distance from the world's origin, hundreds of meters away, and the renderers didn't draw decals at all. Players saw no X and couldn't find the dig spots.

## Decisions

1. **A decal stands where the world puts it.** Its stored position is a position in the world, like every other object's. Not chosen: snapping the dig spot to its loader, the earlier workaround, which broke again as soon as objects below others were placed correctly.
2. **The renderers draw decals in screen space, on PC and on Quest.** It projects the texture onto whatever surface lies below it, works with our own world shaders and on mobile GPUs. Not chosen: the other technique (DBuffer), which only works with Unity's standard shaders, so nothing appeared on our world. Also not chosen for now: drawing each decal as a flat textured quad like the original engine. It would cost no extra pass, but it needs its own mesh builder and doesn't wrap around uneven ground.
3. **Digging up a treasure says and shows it like the original.** The hero says "I think I found something" right away, and the dig effect plays on the item that comes out of the ground.

## Consequences

- Every decal in the game is visible now, not only the X marks. Some may look off and need their own fixes.
- Decals are still behind the developer setting for decal visuals, which is off in the default configuration. Until it is switched on, players don't see the X marks in a normal build.
- Screen space decals need the depth of the scene. On Quest this may cost frame time and has not been measured yet. If it is too expensive, the Quest renderer goes back without decals or the flat quad from decision 2 is built.
