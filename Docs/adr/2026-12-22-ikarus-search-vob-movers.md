# ADR: Mod scripts can find movers and see when they arrive

- Date: 2026-12-22
- Technical details: Docs/mobs.md (Movers the scripts look at)

## Context

Script mods built on Ikarus can ask the engine for a VOB by its name and read or change its engine fields. The Chronicles Of Myrtana 2.0 (a Gothic 2 mod) does this in 437 functions, almost all with movers (gates, platforms, crates, corpses that slide away): it triggers a mover, waits until the mover says it has arrived, then turns the VOB's collision back on. A few quests also slow movers down, e.g. MG104: a lever with the slowdown spell makes a racing gate rise slowly enough to pass it.
Gothic-Unity has no engine objects, so the search always found nothing: the scripts didn't wait for any mover, and speed changes were lost.
Movers that should close again by themselves after a while (the "open for a time" kind) stayed open forever.

## Decisions

1. **Searching a mover by its name gives the scripts a mover object in the memory we already emulate for Ikarus.** Whether it moves, its speed and its stay-open time are the real mover's, on every read and write. Not chosen: faking every engine VOB type at once (each one needs its own fields; movers are 421 of the 437 uses).
2. **The mover reports opening/closing while it moves and open/closed when it stands, like the engine.** A loop mover keeps saying "opening" while its loop runs, as before.
3. **A speed the scripts set counts at once, also in the middle of a move.** The gate keeps its position and goes on at the new speed.
4. **A mover that opens for a time closes again after its stay-open time; triggered while open, it waits the whole time again,** like the original game.
5. **A move that was going on when the mover went out of view continues when it comes back.** Before, the mover stood still for good, and the scripts would have waited for it forever.
6. **Names of other VOBs still give nothing, logged once per name.** Not chosen now: music zones (5 uses), the dice master's mobs (51), one teleport to a VOB, a snow effect and morph animations (these need engine calls).

## Consequences

- The Chronicles' mover events wait for their mover like in the original: MG104's gate and pipe, MG102's shrines, MG103's platforms, Q514's chess buttons and the many "mover, then collision back on" scenes.
- A changed speed is saved with the world; how long a timed mover has already stayed open isn't: after a load it waits its whole time again.
- A mover the player isn't near when triggered still doesn't move (as before): its scripts see it standing and go on at once.
