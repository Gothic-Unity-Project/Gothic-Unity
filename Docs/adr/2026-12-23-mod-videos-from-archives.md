# ADR: Mod videos are played from a copy taken out of the mod's archive

- Date: 2026-12-23
- Technical details: the video service and its source rule (no separate doc yet)

## Context

The original games keep their videos as files in the game's video folder, and our video player plays such a file directly. The Chronicles Of Myrtana 2.0 (a Gothic 2 mod) ships its videos only inside its own archive, so its new game intro was skipped and the boot logged a missing video folder.

## Decisions

1. **A video is looked for in the video folder first, then in the mounted archives.** A video in the folder wins over one of the same name in an archive, so a game that has its videos as files plays them exactly as before.
2. **An archive video is copied once to a cache folder in the game's own data folder and played from there.** The player needs a file to play. One folder per game and mod, so mods don't mix. Not chosen: copying all archive videos at boot (a slower boot, and disk space for videos nobody watches).
3. **The copy is reused in later sessions as long as it is complete and comes from the same archive.** A note next to the copy keeps its size and the archive entry's time; an updated mod archive gets a new copy. A copy that was interrupted is never used.
4. **The copy is made when the video starts, at once.** The archive hands out a video only in one piece, up to about 200 MB in memory; it's written out and the memory is given back right away, so the next frames don't pay for it. Not chosen: copying in the background (the video must start now, and it's a one-off per video).

## Consequences

- The Chronicles Of Myrtana's intro and other mod videos play. The first start of each video waits for its copy (a moment, once).
- The cache is never cleaned up: it keeps every copied video of every mod (up to about 200 MB each) until the player deletes the folder.
- Nothing about it is saved in save games.
