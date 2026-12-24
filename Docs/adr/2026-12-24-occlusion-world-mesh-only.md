# ADR: Only the world mesh is occlusion culled

- Date: 2026-12-24

## Context

The world's occlusion data is baked from the world mesh. Everything else - VOBs, NPCs, particle effects, the player's hands, body and menus, arrows, spells - is created at runtime, after the bake, and Unity tests it as a dynamic object against the baked cells.

At some places (an alley in Khorinis) the baked cells put the camera inside a wall. Every VOB and NPC around vanished, the hands and the menu got cut, and all of it flickered with each degree the head turned.

The original game has no baked occlusion: it draws by distance and the portals of indoor rooms.

## Decisions

1. **Only the world mesh uses the baked occlusion data.** Everything created at runtime is culled by the view frustum and our distance culling only. Not chosen: keeping occlusion for dynamic objects and re-baking with other settings (smallest occluder, backface threshold) - not tried; it would need a new bake per world and a check of every such place, and a missed place shows the same bug again.
2. **One rule, one place.** Every place that creates a renderer at runtime calls one helper that takes it out of occlusion culling; the player's own prefab content is handled once when the rig starts and a menu when it opens. Not chosen: a check once a second over the whole player - it hides which renderers were missing and costs every second of a session.

## Consequences

- No more vanishing or flickering VOBs, NPCs, hands and menus.
- VOBs, NPCs and effects behind walls are drawn again where occlusion used to skip them. On Quest this costs frame time in dense places (the Old Camp, Khorinis); the distance culling still limits it.
- A new renderer created at runtime has to call the helper too, or it can vanish at those places again.
