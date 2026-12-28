# ADR: New Balance's menu settings are kept in the mod folder's Gothic.ini

- Date: 2026-12-25

## Context

New Balance (a Gothic 2 mod) keeps settings of its own in Gothic.ini, among them the difficulty chosen for a new game (Gothic or Nightmare). Its scripts read and write them through functions its plugin adds. A copy of New Balance in its own folder brings its own Gothic.ini with these settings in it. The game's own Gothic.ini doesn't have them. Before, the reads came from the game's Gothic.ini and the writes went nowhere, so after a restart the game was back on Gothic difficulty.

## Decisions

1. **The mod's scripts read and write their settings in one Gothic.ini: the mod folder's, if the mod runs from a folder of its own, else the game's.** That is where the mod keeps them, like in the original game started from that folder. Our own options stay in the game's Gothic.ini. Not chosen: the game's Gothic.ini for everything, which ignores what the mod's folder already holds.
2. **A setting the mod writes is created if it isn't there yet**, like the original engine does. Before, only our own VR settings could be created.
3. **A setting the scripts ask for and don't find is reported once in the log** and counts as 0, as in the original.

## Consequences

- The chosen difficulty and the mod's options survive a restart.
- The mod folder's Gothic.ini gets the settings the scripts write.
- Two settings of the same name in different sections of that file count as one, as for every other read of Gothic.ini here.
