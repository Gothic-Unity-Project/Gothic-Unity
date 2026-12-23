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

## Round 2 (2026-12-23)

### Context

More of the mod's engine hooks never ran. The Volfzacke tomb puzzle (main quest Q514) moves a warrior to a field when the player only points at a dialog line - the engine runs that in its dialog update, which we don't have, so the puzzle couldn't be solved. Its quests ask which music zone the hero is in (Brenda in SQ512, the time skip in Q102, the cutscenes that stop the player entering a city too early). Its scripts knock NPCs and the hero out by an engine call that did nothing, so story NPCs stayed standing in the Q514 and Q515 cutscenes.

### Decisions

4. **Only the Volfzacke puzzle's "a dialog line is highlighted" hook is done in VR.** Pointing at a field sends the warrior there, pointing at "back" brings him back, as in the original game. The mod's other hooks of that kind (tic-tac-toe, the barber, furniture, typed answers) are not done: they only preview, the chosen line still works. Not chosen: running every such hook - they read engine dialog state we don't have, and typed answers need a keyboard.
5. **The mod learns the music zone when the hero enters another zone, and at the start of a world (also after loading a game).** Its quests only ask which zone the hero is in. Not chosen: also telling it when day turns into night inside a zone, as the engine's music does - the quests don't read that part.
6. **A knockout by the mod's scripts is the knockout of a lost fight.** The NPC drops his weapon and lies unconscious, the hero goes down the same way. A hit whose own mod hooks already knocked the victim out does no more damage and no second knockout. Not chosen: an own state for it - the mod's quests expect the normal unconscious NPC.
7. **Our option "advanced enemy behaviour" (Gothic.ini [GAME] kmAdvancedEnemyBehaviour, off by default) switches the mod's setting on and never back off.** This is on purpose: the player wants to see the mod's extra fight animations at least once. Off means "the mod's difficulty decides" - the Hardcore difficulty switches it on itself, writing "off" would take that away. The option itself: [NPC attack chains](2026-12-22-npc-attack-chains.md), decision 5.

### Consequences

- A game saved while the option was on keeps the advanced enemy behaviour after the option is turned off. Known gap, not fixed.
- Day turning into night inside one zone doesn't reach the mod until the hero changes zones.
- The other dialog-preview hooks, typed answers and the remaining engine calls are still open.
