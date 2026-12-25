# ADR: Co-op - the host runs the story, a spectator ghost first

- Date: 2026-12-20
- Technical details: Docs/coop.md

## Context

Gothic's scripts were written for one hero and one game. Co-op mods for the original engine (Colder's GothicCoop, Universal Coop, NotR Coop) let every PC run its own full game and copy the results between them. Their own lists of open problems are desyncs: triggers that fire twice, items and monsters that exist on one PC only, NPCs in different places, a dialog counted for one player only. They repair them with a resync key or by hosting again.

The OpenGothic co-op fork goes the other way: only the host simulates the campaign, the guest shows it and sends requests.

The dev meeting asked for a first proof of concept: one player plays, a second one joins as a ghost who watches, hears and sees everything (NPCs, dialogs, subtitles, the host's hands), can pick things up, but takes no part in the story.

## Decisions

1. **Only the host runs the story: scripts, AI, time, spawns, triggers and saves. A joined player runs none of it and sees the host's NPCs as puppets.** The story then exists once and can't drift apart. Not chosen: every player runs his own game and the results are copied (the original-engine mods) - every desync they report comes from it. Not chosen: lockstep - random numbers, frame time, physics and different frame rates on PC and Quest make identical simulations impossible.

2. **Full co-op will give every player his own script character, switched in whenever something happens for that player, plus a hand-made list per game and mod of script variables that belong to one player.** So one player can be a mercenary and the other a fire mage, with one shared story. Not chosen: each player the hero of his own separate story (an earlier idea of the same day) - it needs the copying of decision 1.

3. **The first step is a spectator ghost.** It proves the transport, joining, NPC puppets, voices, subtitles and dialogs before anyone changes the scripts. The ghost can pick items up, but can't use them, can't talk to NPCs and is invisible to them. Dialog and cutscene choices are always the host's.

4. **Loot is per player: every player has his own copy of the items lying in the world and in chests.** Nobody fights over who picks what up, and quest items are there for everyone. The other player sees an item only in your hand. Not chosen: one shared copy (whoever takes it first has it) - it makes players race for loot and can take a quest item away from the other.

5. **Network: LiteNetLib with our own small messages.** MIT, plain UDP, works on PC and Quest. Not chosen: Mirror (its spawn model doesn't fit objects we build at runtime from the game files), Unity Netcode for GameObjects (prefab-bound spawning, licence restrictions), proprietary SDKs (not compatible with our licence or tied to a cloud).

6. **The ghost connects by an address in the game settings file; the host sends its save and the ghost loads it.** No menu work for a proof of concept, works in the Editor and in builds. Both players need the same game, version and mod.

## Consequences

- Nothing in a player's save changes. The ghost never saves.
- Left for later: world changes (the ghost rejoins), NPCs spawned after joining, NPCs far from the host stay frozen for the ghost, more than one ghost, connecting over the Internet.
- Full co-op still needs the per-player script characters and variable lists, intents from the guest, and a decision on who measures VR melee hits.
