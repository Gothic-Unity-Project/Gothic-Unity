# ADR: The Chronicles Of Myrtana's engine calls - items taken, choices of another dialog

- Date: 2026-12-22
- Technical details: Docs/vr-loot.md, Docs/npc-ai.md

## Context

The Chronicles Of Myrtana 2.0 (a Gothic 2 mod) hooks the engine where an item goes into the hero's inventory: its scripts see every item he gets and convert some on the spot - a raw teleport rune becomes the rune, a quest weed is counted, a found head starts a quest. It also gives dialog choices to another dialog than the one running, which the engine keeps until that dialog runs. Without the engine, the items were never seen and the other dialog's choices ended the script with an error.

## Decisions

1. **Every item that is new to the hero goes through the mod's "item taken" scripts, like in the original game.** New means: given by a script, picked up, looted from a corpse or a chest, bought, a cheat. Not chosen: running the scripts on every change of the inventory - in VR the hero takes items out of his backpack and puts them back all the time, the scripts would count or convert the same item again.
2. **An item the hero already owns doesn't count as new when it comes back.** Put back into the backpack, a holster or the favorites ring, a trade offer that was cancelled, an item a workbench hands back, and the inventory of a loaded game. In the original game some of these also reach the mod's scripts; for the hero they are the same item, and the mod's scripts only convert items once.
3. **Dialog choices a script gives to another dialog are kept for that dialog**, as the engine does, and shown when it runs. Not chosen: dropping them with an error - the mod's quests lose their choices, and the original games are unchanged by it.

## Consequences

- Every place that puts an item into the hero's inventory has to say whether it is new for him or his own coming back; the two ways are documented in the loot map.
- A mod that relies on the scripts seeing items moved inside the inventory (the original engine's behaviour for some moves) doesn't get that in VR.
