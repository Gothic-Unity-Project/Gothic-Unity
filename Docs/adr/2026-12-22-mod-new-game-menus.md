# ADR: Mod new game menus

- Date: 2026-12-22
- Technical details: none yet (no menu doc); the code comments of the menu handling and the PR description

## Context

Each Gothic menu is shown by a hand-made menu look of ours. A menu without one was skipped, and a few yes/no questions before a new game were answered "yes" right away.
Two Gothic 2 mods ask more before a new game. The Chronicles Of Myrtana 2.0 asks "Are you sure?" (yes starts the game, no goes back). New Balance first asks for the difficulty: "Gothic" or "Nightmare", each with a page or two of options (sleeping, traps, food, monster strength, ...), and a last page with "Start game". We skipped all of it: New Balance always started on the "Gothic" difficulty with whatever its options were.
New Balance's choice isn't in its menu scripts: its plugin notes in Gothic.ini which difficulty menu was opened, and the game scripts read it back from Gothic.ini when Xardas lets the hero go.
The Chronicles also have a Hardcore mode with nine pages of settings. Their scripts show it only when a value is set, and only their own program sets it (probably when the Hardcore add-on is owned on Steam). The scripts as they are lead to "Are you sure?".

## Decisions

1. **A mod's menus behind "New game" that have no look of ours are shown with the options menu's look,** built from the mod's own menu scripts: texts, buttons, choices and sliders where the mod puts them. Buttons open the next menu, go back, or start the new game. Not chosen: a hand-made look per mod menu (many pages, for two mods); answering the questions right away as before (the player couldn't pick New Balance's difficulty).
2. **The original games keep their menus as they are,** also Gothic 2's own "new game?" question, which still starts right away, and the yes/no questions of the other mods we skip (Dolina Zombie, Świat Skazańców). Not chosen: the generic look for every menu without a look of ours, which would also open Gothic 2's extended options and The Chronicles' second options page (a separate decision).
3. **Choices and sliders of those menus write Gothic.ini like the options menu does,** under the mod's section and name, so the mod's scripts read them when the game starts.
4. **Opening New Balance's "Gothic" or "Nightmare" menu writes the difficulty into Gothic.ini, like its plugin,** and New Balance's scripts can read and write Gothic.ini numbers. A short list of its menus, not a general rule: the mods are few.
5. **The Chronicles' Hardcore mode is never on in Gothic-Unity VR.** Their own program turns it on (probably when the Hardcore add-on is owned on Steam), we don't; the Hardcore pages would work the same way if it were on. Not chosen: an option of ours or always on - not wanted for now.

## Consequences

- New Balance: "New game" shows the difficulty choice and its pages; "Start game" starts the game, and Xardas's first dialog picks up the difficulty and options. The Chronicles: "New game" asks "Are you sure?" first.
- Save games: the difficulty and options end up in the game's own variables when the game starts, which are saved and loaded with it. Gothic.ini keeps the last choice, as in the original.
- A value Gothic.ini doesn't have yet (a fresh mod install) is kept for the session only: our Gothic.ini writing adds only our own new values. Open: should mod menu values be added too?
- The Chronicles' Hardcore "Next" button names three pages, their program picks one by the chosen level; we always take the first ("Are you sure?"), so the custom level's settings pages can't be reached yet.
- The generic look is the options menu's look in code; a menu look of its own for it waits for the Editor tooling.
