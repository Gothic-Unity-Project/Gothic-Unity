# ADR: VR quick loot

- Date: 2026-12-22
- Technical details: Docs/vr-loot.md

## Context

In VR, grabbing a dead or knocked out body or a container without a lid shows its loot (a bag or slots), and a chest opens by its lid with the items lying inside. Taking the items one by one is nice the first few times, but after a fight with five wolves or in a room full of chests it is slow. The original game has no single "take everything" key either, but its inventory lets the player move a whole stack with one key press.

## Decisions

1. **Holding the trigger and then grabbing a body, a chest lid or a container takes everything at once into the hero's inventory, without showing the loot.** Grab alone works as before. The trigger is held first so an ordinary grab can never empty a container by accident. Not chosen: a button on the loot bag (exists already for dead bodies, but needs the bag first), or a menu switch that makes every grab take everything (no way to look first).
2. **Quick loot follows the same rules as taking the items one by one.** Locked chests stay locked, worn armor stays on the body, the owners around still notice the hero using their chest, and the hero hears the inventory sound and sees Gothic's own "Items received" message. Not chosen: a faster path that skips any of these.
3. **Knocked out NPCs can be quick looted too.** Robbing them one item at a time has no extra rule in the game, so taking everything at once is the same deed. The loot bag's "Take all" button still shows only for dead bodies, as before.
4. **A chest lid grabbed with the trigger is still held and opens as usual.** The player sees the chest is empty. Not chosen: letting go of the lid at once (feels like the hand slipped).
5. **No switch in the Immersion menu.** It only happens on purpose, with a chord the player has to learn.

## Consequences

- Looting many bodies and chests is quick, without losing the slow way for those who like it.
- Nothing new is saved: the items move from the body or container into the hero's inventory like before.
- The chord is not yet shown on the controls help panel.
