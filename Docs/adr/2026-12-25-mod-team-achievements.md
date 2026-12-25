# ADR: A mod team's own achievements (The Chronicles of Myrtana)

- Date: 2026-12-25
- Technical details: Docs/achievements.md ("Mods with their own Steam achievements")

## Context

With a mod our base lists are off, and a mod may bring its own list in its folder (decision 5 of the achievements record). The Chronicles of Myrtana (a Gothic 2 mod, on Steam) already has 40 Steam achievements with titles, descriptions and icons made by its team, and its scripts unlock them themselves through a native Steam library that doesn't exist in Gothic-Unity. The team gave us permission to use their achievements for free if we credit them, under the GothicMOD licence.

## Decisions

1. **We ship the mod team's own list, with their titles, descriptions and icons, unchanged and credited.** Their wording, in English, German and Polish, as on their Steam page, and their pictures. The achievements page names the team, and a credit file next to the icons says which parts are theirs and carries their licence notice. This doesn't change our own rule for Gothic 1 and 2 (own texts, no official icons): it applies only where the authors allow it. Not chosen: writing our own texts for their achievements, which would split one achievement into two names for the same players.
2. **Gothic-Unity can ship a list for a mod.** It is used when the mod brings none of its own, found by the mod's ini name. The mod's own file still wins. Not chosen: asking players to copy a file into their mod folder, which nobody would do.
3. **The mod's own unlock calls count.** Where the scripts unlock an achievement themselves (a dialog, a death, equipping a set), that call unlocks ours, and their stat counters (scrolls written, arrows made, bounties) become our counters with a progress bar. The list says which script functions those are. Where the mod checks in a background loop our engine doesn't run, the list repeats those checks on the story variables instead. Not chosen: rewriting every condition by hand, which would drift from the mod's rules with every update.
4. **A list may bring its own pictures.** An icon can be a picture file next to the list, with a grey one for locked achievements. Not chosen: icons from the installation only - the team's icons are not in the game files.

## Consequences

- 39 achievements (Steam's archived one and the scripts' entries without a Steam page are left out); one, three time potions at once, stays locked until our engine runs LeGo's background functions and buffs.
- Achievements whose unlock sits in a script our engine doesn't reach yet stay locked until it does; nothing is unlocked wrongly.
- The team's work is under the GothicMOD licence (non-commercial); Gothic-Unity is free, so that fits. A future paid distribution would have to leave this list out.
