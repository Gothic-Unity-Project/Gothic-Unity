# ADR: Fleeing NPCs avoid walls and deadly drops

- Date: 2026-12-06

## Context

A beaten NPC runs away from the hero. It ran in a straight line away from him, whatever was there: into walls, and off the cliffs around the Old Camp, where the fall killed it. In Gothic, a fleeing NPC doesn't throw itself off a cliff.

## Decisions

1. **A fleeing NPC runs straight away from its enemy if it can, otherwise in the free direction closest to that.** Free means no wall in the way and no drop deeper than the height its kind survives unhurt (the same height that decides fall damage). It never turns back towards the enemy. Not chosen: running along the way network like the original engine - a bigger change, left for later. Also not chosen: the navigation mesh chasing NPCs use - it only exists around the hero, is shaped for humans although monsters flee too, and treats every drop as a wall, so a fleeing NPC couldn't jump down a small ledge.
2. **Drops it survives unhurt don't stop it,** so it still jumps down a small ledge to get away, like a chasing NPC does.
3. **If its run still heads for a deadly edge, it stops before it and turns on the spot,** then runs on once it faces safe ground. This covers the curve it runs while turning away from the enemy.
4. **With walls or deadly drops on every side, it stays where it is** and tries again a moment later.

## Consequences

- Beaten diggers and cowards no longer die from running off cliffs or get stuck running into walls.
- Turning at an edge happens without a turning animation.
- Flying creatures, swimmers and kinds without a fall height aren't limited by drops.
- Low obstacles below hip height (crates, small rocks) aren't seen as walls yet; the NPC runs into them until its step ends.
