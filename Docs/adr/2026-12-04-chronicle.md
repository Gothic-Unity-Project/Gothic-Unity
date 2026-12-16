# ADR: Chronicle - what's new in the game

- Date: 2026-12-04
- Technical details: Docs/chronicle.md

## Context

Each release brings new things, improvements and fixes, but players only learn about them from GitHub or Discord, where the notes are written for developers.
The original games have no changelog in the game. Their patches came with a readme file nobody opened.
Hardcore Gothic players want the game to look and feel like the original, so a changelog must never get in the way.

## Decisions

1. **A "Chronicle" page in the help panel, not a pop-up.** It sits next to the tutorial and achievements, in game and in the main menu, and a "What's new" button on the game selection menu opens it too. Not chosen: a window after each update - it interrupts players who don't care.
2. **A small red seal marks a release the player hasn't opened yet**, on the Gothic-Unity logo, the Chronicle tab and the "What's new" button. It disappears after one look. What was seen is kept in a small file of the player, the same for all games. Not chosen: no mark at all - nobody would find the page; storing it per game or in save games - the changes are the same for every game.
3. **Written for players, in Gothic's voice, not as technical notes.** Entries are grouped in a few kinds with Gothic names: Newly forged (new), Sharpened (improved), Meatbugs squashed (fixed), and when a release needs them Swifter (faster) and Still lurking (known problems). Not chosen: the PR titles - too technical; many fine-grained kinds - too much to read in a headset.
4. **Everyone sees every entry.** An entry that is only for one game says so in its text. Not chosen: filter buttons per game - more to build and to click for a short list.
5. **The kinds are shown with pictures from the player's own installation**, drawn like the achievement icons (a glowing raw blade, a hammer, a potion). Where no game is loaded yet, as on the game selection menu, there are no pictures. Not chosen: our own artwork, which nobody has drawn yet; Gothic's pictures bundled with the game, which we can't ship.
6. **The texts are a readable data file with every language of the game inside it.** English and German are written now, English is shown where a language is missing, and the community can add the others without a programmer. Not chosen: English only, which shuts out players who don't read it; texts in code.

## Consequences

- Every release needs a few hand-written lines in the Chronicle file, in English and German at least.
- The game selection menu only shows when more than one game or mod is installed, so most players meet the Chronicle in the help panel.
- The game selection menu shows the Chronicle in English, because the game's language is only known once a game is chosen.
- Flat has no in-game menu yet, so Flat players see the Chronicle only on the game selection menu.
