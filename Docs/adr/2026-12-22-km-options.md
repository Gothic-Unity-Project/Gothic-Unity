# ADR: The Chronicles Of Myrtana's game options

- Date: 2026-12-22
- Technical details: Docs/npc-ai.md (LeGo engine hooks)

## Context

The Chronicles Of Myrtana 2.0 (a Gothic 2 mod) has a second page of game options ("Dalej"): unread documents marker, summon bar, vomiting, untasted dishes and a few controls. The mod's own engine library gives some of them a default when the player never chose, and the original engine tells the mod's scripts to read the options again each time the options menu closes. We have neither the library nor the engine, so the page was missing, the defaults were off and a changed option only applied at the next game start or load.

## Decisions

1. **Options that can't work in VR are off for the scripts, and their menu items are disabled.** The Gothic 1 controls, the Gothic 1 inventory categories and the inverted look-around belong to keyboard and mouse. The player's own setting stays in Gothic.ini, so the original game keeps it. Not chosen: letting the scripts read the player's value - they would change controls VR doesn't have.
2. **The options the mod switches on by default are written as "on" into the player's Gothic.ini when it has no value for them yet.** That is what the mod's engine library does; a value the player chose is never touched. Not chosen: a default only in memory - the menu would show "off" while the game behaves as "on".
3. **The mod reads its options again when the player leaves the options menu during a game, like in the original game.** A changed option applies right away. Not while a game is being started or loaded, and not for the menus of a new game, which look like the options menu. Not chosen: on every menu close - closing the load or save menu would run the mod's option scripts on a game that is just being replaced.

## Consequences

- The player's Gothic.ini gets up to four new lines the first time the mod runs; the original game reads them too, with the same meaning.
- A mod hooking the options at other places of the engine still only learns about changes at the next start.
