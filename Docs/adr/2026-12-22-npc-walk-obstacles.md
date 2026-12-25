# ADR: Walking NPCs get past obstacles

- Date: 2026-12-22
- Technical details: Docs/npc-ai.md > Obstacles on the way

## Context

NPCs walking their routine, following the hero or running to a point never noticed that something blocked them: Jorn (The Chronicles of Myrtana, a Gothic 2 mod) ran on the spot against a fallen trunk on the road, forever. Only a fighting NPC chasing a target higher up climbed a ledge. In the original game a blocked NPC reacts: brushing an obstacle at an angle it turns a bit and walks along it, running into it head-on on the way to a waypoint, a point or an enemy it climbs it (the jump-up animations up to about 2 m for humans), on its way to an item or when fleeing it only turns, on its way to the next free point it gives up that walk. Nothing ever teleports past an obstacle.

The original game also puts NPCs back at their routine's waypoint when they show up again after being out of the player's range. That already works here for culled NPCs with a daily routine. An NPC falling through the world, however, stopped after 100 m of falling and stayed hanging below the world - or was never brought back at all: an NPC more than about 50 m from the player is switched off before it has fallen 100 m (a bandit on the beach of The Chronicles of Myrtana stepped aside in a fight into a cliff and fell through the world).

## Decisions

1. **Every kind of NPC walk reacts to obstacles like the engine, always on, without a switch:** walks to a waypoint, a free point, another NPC, an item, the next free point, fleeing, and the fight's run after its target. It's how Gothic behaves. What each walk may do follows the engine: walks to a waypoint, a free point, an NPC and the fight's run climb; walks to an item and fleeing only walk around; a blocked walk to the next free point ends, so the NPC picks another one. Not chosen: climbing for all walks, which would let fleeing NPCs and item seekers jump onto tables the original never climbs. The walk to a bench or another mob is left out: it goes into the mob on purpose.
2. **"Blocked" is cheap: a few times a second the distance an NPC really made is compared with what its walk animation should have made; less than a third is blocked.** Only then the obstacle in front is probed, once. Not chosen: probing ahead every frame, too expensive for many NPCs on standalone headsets.
3. **Brushing an obstacle at an angle, the NPC turns 5 to 35 degrees to a free side and walks that way for a second and a half before it turns to its goal again - the engine's "bounce".** Head-on it climbs if it may (decision 1) and the obstacle is in its jump reach and it has the jump-up animations; otherwise it tries the same turns to walk around. When nothing is found in front (another NPC, deep water - the probe only sees the world and solid objects), it walks on as before. Not chosen: turning away from unknown blocks, which made NPCs wobble at a dialog partner or drift off a chased target.
4. **If it can neither climb nor walk around, or is blocked a fourth time at the same spot, it stops and stands there** while the same kind of walk still wants to go the same way. It walks again when its goal moves to another side, when it is pushed away, or after 10 seconds; a fight's run isn't held back by a stop of its routine walk there. A fleeing NPC waits a moment and looks for another way. No teleport: like the engine, it never jumps past an obstacle it can't get over. Not chosen: running on the spot until the script gives up, which is what happened before and looks broken.
5. **The fight's run uses the same rule, so a chasing NPC also climbs an obstacle when its target stands at the same height.** Before, it only climbed when the target stood higher and the navigation mesh had no way up.
6. **An NPC that falls through the world - 100 m without ground, or with no ground below it within 100 m, checked at once while it falls - goes back to its waypoint and starts over, like a culled one showing up again.** The waypoint is the engine's: its daily routine's, without a routine the one the scripts gave it, then the last one it reached or where it was spawned, else the one nearest to where it fell. A dead body goes back too, so its loot stays reachable; a knocked-out NPC is only moved there and stays down until it gets up as usual. Followers, guides and summons come back next to the hero instead and keep following, like after sleeping. Culled NPCs with a routine already came back at their routine's waypoint; that stays as it is. Not chosen: a longer distance before the NPC is switched off, which costs performance everywhere for a rare case.

## Consequences

- Each block is logged once (climbs, slides along, stops and why).
- Fleeing NPCs no longer run into low crates and rocks until their step ends: they walk around them or wait and pick another way.
- An NPC stopped at an obstacle for good stands there until its routine or the scripts send it elsewhere - like in the original game, where it pushes against it.
- Closed doors stop walking NPCs; the scripts then let them open it ([Walking NPCs open closed doors on their way](2026-12-22-npc-open-doors.md)).
- A fall from a cliff over a canyon deeper than 100 m ends at the waypoint right away instead of after 100 m.
- Monsters without a routine that wander off and get culled still come back where they were culled; whether the original game returns them to their spawn point is open.
- Nothing new is saved: a loaded game starts every walk fresh.
