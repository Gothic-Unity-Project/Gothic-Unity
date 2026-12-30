# ADR: Save games like Gothic's

- Date: 2026-12-12
- Replaces: decision 2 of [Save games](2026-10-26-save-games.md)
- Technical details: Docs/save-game.md

## Context

Gothic-Unity wrote Gothic's save format, but not quite like Gothic: original Gothic couldn't load our saves without losing inventories or chest contents, and we couldn't load original saves at all.
A comparison of our saves with original Gothic 1 and 2 saves showed the differences: how inventories and equipped items are stored, item amounts in the world, chest contents, NPC details like fighting skills and attitude, timers on every object, the list of known dialogs, and a few mistakes in the save library we use.
Our saves also lived in a folder of their own, so a player had two separate sets of saves for the same game.

## Decisions

1. **A save from Gothic-Unity is a Gothic save.** Every file is written the way Gothic writes it, down to the file format, so the original game loads it and continues the same game. Only Gothic 2's save info names Gothic-Unity as the program that wrote it; Gothic 1 has no field for that. Not chosen: fixing only what visibly breaks in the original game, which leaves unknowns for every save.
2. **Gothic-Unity uses Gothic's own save folder and slots.** We are Gothic: a player sees the same saves in both games. A mod uses the folder the original starter gives it, named after the mod's ini file. What only Gothic-Unity has (VR holsters, VR favorites, achievements) is one extra file in the save slot. Not chosen: a folder of our own (decision 2 of the old record), which split the player's saves in two.
3. **The extra file is only used for the save it was written with.** It remembers which Gothic save it belongs to. If the original game overwrites the slot later, our old extra file is ignored instead of mixing two games.
4. **Original Gothic saves load in Gothic-Unity.** Chests, inventories, equipped weapons and armor, and the world continue as they were. When the hero joins a guild after loading, everyone's attitude towards him follows and anger is forgotten, like in Gothic.
5. **Saves of earlier Gothic-Unity versions are not loaded anymore.** Only our developers made them, and a game started again costs little. Not chosen: converting them on load, which would keep code for an old format alive in every later version.
6. **What Gothic forgets when loading, we forget too.** An open door is closed again, a lever is back in its first position, and script variables that Gothic doesn't save start empty. Not chosen: saving them in our extra file, which made the same save continue differently in both games and helps no mod: a mod made for Gothic can't rely on them.
7. **Mistakes in the save library are fixed in the library.** We fix them in our own copy of it, reviewed by us first, and offer the fixes to its author later. Not chosen: working around them in our game code, where every workaround has to be remembered.

## Consequences

- Saves were tested back and forth between both games, in Gothic 1 and Gothic 2. Gothic-Unity uses Gothic's save folder from this change on.
- Our game and the original game share save slots: saving in one can overwrite a save of the other, as with any two installations of Gothic.
- Saves in Gothic-Unity's old folder are ignored; nothing converts them.
- New native libraries for all platforms are needed before the release that brings this.
- Test saves stay on the developer's computer: the tests skip without a Gothic installation.
- Still open: quicksave, mods which store their own data in saves (Ikarus, LeGo), Union plugins.
