# ADR: The Chronicles Of Myrtana's bestiary and wanted posters in the quest log

- Date: 2026-12-22
- Technical details: Docs/script-log-pages.md

## Context

The Chronicles Of Myrtana 2.0 is a Gothic 2 mod. Its quest log has two more pages: a bestiary (one entry per monster, unlocked by reading bestiary books: where it lives, a tip, damage types, resistances, weaknesses and a picture) and wanted posters (bounties taken from notice boards, with a portrait, the reward and whether it can be handed in).
The mod fills both from hooks into the engine's log menu and writes into the engine's menu objects. Gothic-Unity has neither, so the two buttons were hidden.
The mod keeps the entries in objects of a script library (LeGo) that saves them in its own file next to the savegame; that file isn't loaded here.

## Decisions

1. **The mod's own scripts fill the pages; only the few functions that touch the engine's menu items are ours, and they hand the texts and pictures to our quest log.** The mod keeps deciding what is listed, in which order and how an entry reads. Not chosen: reading the mod's data and building the pages in C# (the mod's rules copied, a newer mod version would drift away).
2. **An entry opens over the whole log with the mod's own layout: its background, picture, title, text and details**, and our arrows: back to the list, previous and next entry (on the mod's own arrow pictures, past the last comes the first, like the mod). Not chosen: the entry as plain text in our topic viewer (the pictures are half of the bestiary).
3. **A page's button shows once the mod unlocked the page,** like the greyed-out button in the mod.
4. **What the pages hold is saved in our own part of the savegame and put back into the mod's lists after loading.** Everything else they read (unlocked, a bounty's progress, which books were read) is saved by Gothic already. Not chosen: loading LeGo's own save file (a much larger piece of work for every LeGo object).

## Consequences

- Bestiary and wanted posters can be read in the VR quest log.
- Savegames made before this change have empty pages after loading, as before; the pages fill again with new entries.
- The mod's key navigation (strafe keys) isn't used: the arrows on the page do it.
- The pages are built from code at runtime, no prefab changed.
