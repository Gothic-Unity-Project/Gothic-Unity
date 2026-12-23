# ADR: The scripts see the weapon the VR hero holds or has equipped

- Date: 2026-12-23
- Technical details: Docs/vr-melee.md ("Weapons drawn by scripts")

## Context

Gothic's scripts ask whether the hero has a melee or ranged weapon equipped, and which one. Gothic 2 asks it in a few dialogs: Alrik (who runs fights behind the tavern in Khorinis) checks it before a fight, a bandit at the pass reacts to it. The Chronicles Of Myrtana (a Gothic 2 mod) asks it about a hundred times: Thiago's dialogs, weapon checks before a fight, weapon buffs and amulets. For the VR hero the answer was always "no", because the fight code must not treat his equipped sword as the weapon he hits with - in VR he hits with what his hands hold. So these dialogs never saw his weapon.

## Decisions

1. **The scripts see the weapon the VR hero holds in a hand, else the one he has equipped.** That is what Gothic's own hero would have: a drawn weapon or the one in his belt. Not chosen: only the held one - a sword in the backpack is still his equipped sword for Gothic, Thiago would not see it.
2. **The fight code keeps its own answer: none for the VR hero.** His hits, blocks and the weapon he drops come from his hands, not from his equipment. Not chosen: one answer for both - an equipped sword in the backpack would hit, block and fall out of his hand.
3. **One rule tells which equipped item is the melee and which the ranged weapon,** for NPCs, scripts and the weapons shown on the VR hero's body alike; an item with both flags counts as ranged.

## Consequences

- Dialogs that check the hero's weapon work in VR: Alrik, Thiago and the weapon checks of The Chronicles Of Myrtana see his weapon.
- Guards still react only to a drawn weapon, not to an equipped one, as in Gothic.
- Nothing new is saved: the answer is read from his hands and his equipment.
