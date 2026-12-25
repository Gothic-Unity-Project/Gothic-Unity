# ADR: A save game keeps how an NPC leans or sits

- Date: 2026-12-25
- Technical details: Docs/save-game.md

## Context

Some NPCs lean on a wall or a tree, or sit on the ground, without any furniture. They walk to a spot, then their leaning animation moves them back against the wall.

Gothic's save format doesn't hold this pose. After loading, such an NPC stood where the lean had left him, close enough to his spot not to walk back to it, and leaned again from there. The second lean moved him once more: in The Chronicles of Myrtana (a Gothic 2 mod) Maik in Silbach leaned on the air beside his tree, or hung in the air against its trunk.

OpenGothic saves the pose and the spot an NPC holds, so a loaded NPC simply goes on leaning.

## Decisions

1. **A save game stores the pose of every NPC near the hero who leans or sits without furniture, and the spot each NPC holds.** After loading, he goes on leaning where he was, without playing the lean again. Not chosen: putting the NPC back on his spot before he leans again - simpler, but he visibly stood up and leaned once more after every load, and it isn't what OpenGothic does.
2. **NPCs far from the hero aren't stored.** They start their routine over after loading anyway.
3. **An NPC who is culled out and comes back into view stands up from such a pose**, like one sitting on a bench: his routine walks him back and he leans again.
4. **The spots NPCs hold belong to one world and are made anew whenever a world is loaded.** Before, a spot taken by an NPC before a load stayed taken: loading the same save twice, NPCs found their spot taken and stood somewhere else.

## Consequences

- Saves of older builds have no poses: their NPCs lean again once after loading, like before.
- Only poses without furniture are stored. Sitting on benches and chairs is already handled through the furniture.
