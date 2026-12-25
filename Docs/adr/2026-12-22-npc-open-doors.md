# ADR: Walking NPCs open closed doors on their way

- Date: 2026-12-22
- Technical details: Docs/npc-ai.md > Doors on the way, Docs/mobs.md

## Context

Since walking NPCs get past obstacles ([Walking NPCs get past obstacles](2026-12-22-npc-walk-obstacles.md)) a closed door was the one thing they still walked straight through: its leaf doesn't stop their walk. In the original game a closed door blocks the NPC, and an NPC that runs into one tells itself about it (the "a mob is in my way" perception). The game's scripts decide what happens: in Gothic 2 and its mods (The Chronicles of Myrtana too) the NPC opens the door, steps off it so it stays open and goes on with its routine; in Gothic 1 it opens the door and stays at it, and the next time a door is in its way it waits a moment instead (a half-finished rule of Gothic 1's scripts). Without the perception (monsters, fighting NPCs) the door simply stops it. OpenGothic does the same.

## Decisions

1. **A closed door in the way stops a walking NPC in front of it and sends it the engine's perception, in every game, always on.** The scripts then open it or not, as in the original. It's how Gothic behaves; the user decided to have it. Not chosen: opening doors in our own code, which would skip what mods and Gothic 1 want.
2. **The door is found by a cheap look ahead a few times a second; the NPC stops about an arm's length before the leaf, only if its goal lies behind the door.** A waypoint in front of a door doesn't open it. Not chosen: making door leaves solid for NPC walks, which would also make every item lying around a wall.
3. **An NPC opens the door with the original animations, and the door swings open with it, with its sounds. Leaving the door, it steps off in the open state, so the door stays open until the hero shuts it.** Gothic 2's scripts say so explicitly; Gothic 1 never sends the NPC off the door, so like the engine its next walk leaves the door first. Not chosen: NPCs shutting the doors behind them, which the original doesn't do.
4. **Locked doors like OpenGothic: an NPC opens a locked door unless it needs a pick combination and the NPC lacks its key. It doesn't unlock it: once the door is shut again, it is locked for the hero as before.** Without a way in the door stays shut and the NPC stands at it like at any obstacle it can't get past, trying again every ten seconds; the scripts got their perception and decide what else to do. NPCs don't pick locks. Not chosen: opening locked doors only with the key, which would keep routine NPCs out of (or in) every locked house; and an NPC's key unlocking the door for good, which the engine only does for the player.
5. **One door stops an NPC once: it isn't asked again for that door for ten seconds, and it walks on as soon as the door is open** (opened by itself, another NPC or the hero).

## Consequences

- NPCs in Gothic 1's Old Camp, Gothic 2's Khorinis houses and The Chronicles of Myrtana's Silbach open their doors instead of walking through them. Monsters and fighting NPCs stop at closed doors.
- Gothic 1 NPCs stay at a door they opened until their routine moves them, and every other door makes them pause first - their scripts' behaviour.
- An NPC without the key is kept out of (or in) a house whose door needs a pick combination. Whether the original game lets NPCs through such doors is unverified. While an NPC holds a locked door open, the hero walks through it.
- An NPC using a door that is already open (the hero's, another NPC's at the same door) leaves it open instead of shutting it first.
- The door swings to its one open side, also when the NPC stands on the side it opens to (the NPC walks through the leaf).
- Each door event is logged once (who, which door, whether the scripts were asked; a door that stays locked once per NPC).
- Saved: an open door stays open after loading (its state is saved like the other mobs'), a locked one too until it is shut. Not saved: which door an NPC just ran into - a loaded game starts every walk fresh.
