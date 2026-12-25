# ADR: The scripts decide who is knocked out, NPCs hear all around

- Date: 2026-12-21
- Replaces: decision 1 of [Hits, knockout, death and experience like the engine](2026-10-31-knockout-death-xp.md) (for games and mods whose scripts define C_DropUnconscious: Gothic 2 and its mods), the hearing part of decision 2 of [NPC perceptions and AI states like the engine](2026-10-31-npc-perceptions.md)
- Technical details: Docs/npc-ai.md

## Context

In The Chronicles Of Myrtana (a Gothic 2 mod) Jorn, who has to survive the prologue, was killed by a monster. Gothic 2's engine asks the scripts whether someone whose hit points are gone is knocked out or dies, and the mod keeps its important characters alive against monsters there. We decided it ourselves: humans went down unconscious unless the attacker hated them.
NPCs also only noticed a hero standing behind them once he took a step: hearing only caught a walking or running hero within half the senses range. In the original game an NPC with something important to say talks to you as soon as you are near, and sneaking is what keeps you unheard.

## Decisions

1. **In games and mods whose scripts define C_DropUnconscious (Gothic 2 and its mods) the scripts decide knockout or death, like the engine.** Monsters, bandits and the like kill, humans knock each other out, and mods can add their own rules (Jorn survives). Gothic 1 has no such script and keeps the rule as before, and so does any script that fails when asked (it is logged as a warning). Nobody swimming is knocked out, in Gothic 1 as well, like OpenGothic. Not chosen: our own rule for everyone - mods couldn't keep their characters alive.
2. **Hearing notices the hero all around within the full senses range, unless he sneaks.** Through walls too, like noise and smell in OpenGothic; a crouching Jorn at the ruined house in The Chronicles Of Myrtana never noticed the hero outside its wall and the quest stopped. Smell needs no line of sight either. Sight stays as it was. Not chosen: hearing only steps within half the range - NPCs ignored a hero standing next to them. Sneaking past anyone is possible again because sneaking is silent now (the reason that idea was turned down before).

## Consequences

- In Gothic 2 a human the attacker hates is knocked out instead of killed, unless the scripts say otherwise (as in the original game).
- NPCs with an important dialog talk to the hero as soon as he is near, also from behind.
- Standing still behind a guard is heard now; sneaking is the way past. To watch: monsters noticing the hero from behind sooner.
