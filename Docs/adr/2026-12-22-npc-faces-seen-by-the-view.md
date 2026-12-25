# ADR: NPC faces move where the player looks from

- Date: 2026-12-22
- Replaces: decision 5 of [NPC faces move like in Gothic](2026-10-31-npc-faces.md)

## Context

Faces only moved within 12 meters of the player's head. A cutscene camera shows the picture from far away from the hero: in The Chronicles Of Myrtana's prologue on the ship and in trialogues the mouths of the people talking didn't move. The original moves every face in the world.

## Decisions

1. **Faces move within 12 meters of where the player looks from:** the cutscene camera while it shows the picture, otherwise the hero's head. Not chosen: a bigger distance for everyone, which costs a head mesh update per frame for every blinking face around on a Quest 2.
2. **Who talks in the hero's dialog or in a cutscene moves the mouth at any distance,** also the other speakers of a trialogue. They are the few faces the player is meant to watch. Ambient chatter of NPCs among themselves doesn't move the mouth anyway.

## Consequences

- Cutscene speakers move their lips and blink as seen by the camera, the faces near the hero stand still while the camera is elsewhere.
- Far speakers cost a head mesh update per frame only while they talk in a dialog or a cutscene.
