# ADR: Fighting NPCs keep to the ground and stop at walls

- Date: 2026-12-22
- Replaces: decision 6 of [Walking NPCs get past obstacles](2026-12-22-npc-walk-obstacles.md)
- Technical details: Docs/npc-ai.md > Obstacles on the way

## Context

A bandit on the beach of The Chronicles of Myrtana (a Gothic 2 mod) stepped aside in a fight into a cliff and fell through the world. He was never brought back: the rule "an NPC falling 100 m without ground goes back to its waypoint" didn't fire, because an NPC more than about 50 m from the player is switched off before it has fallen 100 m. In the original game every move of an NPC, also a side step or a jump back in a fight, is checked against the world: it can't go into a wall, it steps up and down small steps and stops at anything higher. Only walking NPCs had that here, fighting NPCs moved without it.

## Decisions

1. **Every move of a fighting NPC is checked like a walk: it slides along a wall and stops in a corner, keeps to the ground up and down small steps, and stops at ground higher than a step.** It's how Gothic behaves. Not chosen: turning the walk's physics on in fights, which would let the player push fighting NPCs around and change how fights feel.
2. **An NPC falling with no ground below within 100 m goes back to its waypoint at once**, not only after it has fallen 100 m. Everything else of the earlier rule stays: the waypoint is its daily routine's (then the one the scripts gave it, the last one it reached, the nearest), followers come back next to the player, a dead body goes back too. Not chosen: a longer distance before the NPC is switched off, which costs performance everywhere for a rare case.
3. **An NPC switched off (out of the player's range) while falling, sliding or climbing ends that move.** It shows up at its routine's waypoint again like any other NPC coming back into range, instead of finishing a fall that started minutes ago.

## Consequences

- A fighting NPC no longer sinks into slopes or walks into rocks; on uneven ground it now moves up and down with the ground.
- A side step against a rock or a ledge higher than a step stops where it is (the animation plays on the spot), like in the original.
- A fall from a cliff over a canyon deeper than 100 m ends at the waypoint right away instead of after 100 m.
- Nothing new is saved.
