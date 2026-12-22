# ADR: NPC attack chains like the engine, and an option for The Chronicles Of Myrtana's advanced enemies

- Date: 2026-12-22
- Technical details: Docs/npc-ai.md > Fight moves and their swings

## Context

Gothic's fight tables give an NPC moves like "side attack", "front attack", "triple", "whirl" and "master combo". The engine turns each into a fixed chain of swings: left and right swings, and the front combo that goes on part by part. A swing asked for while the one before is in its combo window starts right there. After a hit it took, the engine's next move first comes from the table "I take a hit" (FA_MY_W_STRAFE).

Our port had chains of its own (a side attack was one random swing, the front attack two side swings, the master six swings in another order), a side swing waited for the end of the one before, and the "I take a hit" table was never used. Monsters were asked for side swings Gothic's monsters don't have.

The Chronicles Of Myrtana 2.0 (a Gothic 2 mod) builds on exactly these moves: with its "advanced enemy behaviour" every enemy changes its fight tactic each time it loses 10 % of its hit points, humans get special combos whose right swing is a kick, monsters their own side attacks. The mod only switches this on for the hardest difficulty or a custom one; a "strong opponent" gets it always. Its "I take a hit" table makes strong tactics parry after a hit.

## Decisions

1. **The chains of swings are the engine's (OpenGothic's FightAlgo).** Side: left, right. Front: left or right, then the front combo. Triple: front, right, left or left, right, front. Whirl: left, right, left, right. Master: left, right and four times the front combo. A side swing out of weapon range is left out. Not chosen: keeping our chains, which never showed a mod's right-swing kick in a side attack and played the master combo in the wrong order.
2. **A swing asked for in the combo window of another animation starts at once, its combo counts anew.** Like the engine; before, it waited for the end of the swing before.
3. **A side swing the model doesn't have is its front swing.** Gothic's monsters and fist fighters only have the front swing, and the engine plays it for every swing of a fist fight. A mod that gives a monster side swings (The Chronicles Of Myrtana) gets them. Not chosen: always the front swing for fists like OpenGothic - the mod's monster side attacks would never show.
4. **After a hit it took, an NPC's next fight move comes from the "I take a hit" table first, like the engine.** Without a move there the usual tables decide. In vanilla Gothic 2 only three tactics have one (a strafe).
5. **Our own option "advanced enemy behaviour" for The Chronicles Of Myrtana, off by default.** On, the mod's scripts see its advanced enemy behaviour switched on, without the mod's other Hardcore parts (hit points, damage, learning points, ...). Off, the mod's difficulty decides as in the original game. It is a Gothic.ini option ([GAME] kmAdvancedEnemyBehaviour) like our other player options. Not chosen: a developer flag - it is a player's choice; the mod's custom difficulty - it asks for every Hardcore part at once.

## Consequences

- NPCs swing in the engine's order and rhythm in all games; combos with side swings are faster, as the next swing starts in the window.
- Strong tactics of the mod parry or strafe after a hit, as in the original.
- The option applies to a new game and to every load; switched off again, a game that had it keeps the mod's value saved in the game. The menu row for it is still missing (it needs its texts in the localization table).
- The mod re-chooses the tactic only each 10 % of hit points and only once the NPC is out of its fight and hit animations: many fast hits in a row can make it choose twice at once, so a special combo is replaced before it was used. That is the mod's own script and stays as it is.
- Not done: the engine's tables for running up to the enemy ("I run towards him").
