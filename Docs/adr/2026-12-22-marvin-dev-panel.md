# ADR: A development page in Marvin mode and a hitbox view you can switch in game

- Date: 2026-12-22
- Replaces: the part of decision 2 of [UI and Marvin](2026-11-03-ui-and-marvin.md) that kept cheat buttons off the Marvin panel (the rest of decision 2, the commands themselves, stays in force)
- Technical details: Docs/marvin.md

## Context

Testing combat in VR is slow. To check a punch or a sword hit, a tester has to walk to an enemy in the world, find the right weapon, and live with the hero's current strength and skill. Whether a hit should have landed can't be seen: the hit volumes of the hands, the weapon and the enemy are invisible, and enemies hit the hero by distance and angle, not by touching him.

The original game has Marvin mode with a typed console (insert, set attributes, teleport) and no visual hit volumes. Our Marvin mode already has a log view, a typed console and an inspector, and the enemies' hit boxes could be shown, but only with a developer setting chosen before the game starts. The record [UI and Marvin](2026-11-03-ui-and-marvin.md) kept cheat buttons off the panel because the panel was full.

## Decisions

1. **The hitbox view is switched on and off in Marvin mode, while playing,** on the new page and with the typed command "show hitboxes". Any player can enter Marvin mode, and it stays out of the normal settings. The developer setting only decides whether the view starts on. Not chosen: a normal settings option, which every player would see; keeping it a developer setting, which needs a restart for each change.
2. **The view shows the hero's fists, the blade of the weapon in his hand, the enemies' body boxes and the enemies' melee reach.** Enemies hit the hero when he is within their reach and in front of them, so their reach is drawn on the ground as a fan instead of a box. Not chosen: showing only the colliders, which would hide the rule enemies actually use.
3. **The development room is a fourth page of the Marvin panel, usable anywhere in the real world, plus a teleport to a quiet open spot of the world.** It spawns enemies, puts any weapon of the game into a free hand, edits the hero's attributes and skills and those of a chosen enemy, and clears what it spawned. Pointing at buttons and sliders is faster in VR than typing. The page has its own room, so the panel's other pages stay as they were, and the typed commands stay. Not chosen: a separate test scene, which would be the most comfortable but the biggest build and wouldn't have the real world's ground and light; reviving the old editor-only Lab scene; only new typed commands.
4. **Spawned enemies fight like in the game, and a switch freezes them in place.** Frozen enemies stand still without thinking, so hit volumes can be checked calmly. Not chosen: dummies that never fight back, which can't test a real fight.
5. **Weapons come from the running game's scripts, grouped by type, with a search filter.** Mods get their own weapons without extra work. Not chosen: a short fixed list per game, which misses mod items.
6. **Frozen enemies still take damage but don't react to hits.** When unfrozen they go on normally. Not chosen: saving up their reactions and playing them all after the freeze.
7. **Leaving Marvin mode keeps the hitbox view and the freeze as they are.** Switching them off is the page's job. Not chosen: resetting both when Marvin mode ends.
8. **The enemy list has every character of the game, like the original insert command,** story characters included. Not chosen: hiding named characters, which would also hide useful test opponents.
9. **Raising the level gives real level-ups,** with learning points and more maximum hit points as if earned, like the existing level cheat. Lowering it only changes the number. Not chosen: changing only the number in both directions.
10. **Spawned enemies are ordinary enemies: they are saved with the game.** The page's clear button removes them. The freeze and the hitbox view are not saved. Not chosen: keeping spawns out of saves, which needs extra save code for a debugging tool.
11. **Long lists on the development page turn their pages by swiping with the laser pointer, not with buttons.** Only on this page: the console keeps its page buttons. Not chosen: swiping on every page of the panel.
12. **Every button, switch and slider of the Marvin panel gives a soft tick in the hand that points at it.** Not chosen: ticks only on the new page; ticks in every menu of the game.
13. **The panel docks lower, below the left hand,** so it no longer sits inside the arm behind the hand. Not chosen: leaving it where it was.
14. **A size button switches the panel between small and big.** Small stays the default under the hand; big is for reading and working on the panel, and it grows away from the hand. Not chosen: one bigger panel for everyone, which covers more of the view when the panel is not needed.
15. **Buttons on the panel keep a clear gap between each other,** on every tab. Not chosen: buttons touching edge to edge as before, which made it easy to point at the wrong one.

## Consequences

- Combat can be tested in minutes: teleport, spawn, pick a weapon, set the stats, switch the view on.
- It works in Gothic 1, Gothic 2 and mods, in VR only (the Marvin panel is VR only for now). Mods with their own worlds have no quiet spot to teleport to.
- With the view off nothing extra runs; with it on, only loaded enemies draw their boxes.
- A tester who saves with dev spawns around keeps them in that save, story character duplicates included. After loading, the page no longer knows which enemies it spawned, so its clear button only removes what was spawned since then.
- The quiet spot in Gothic 2 is quiet, not empty: monsters and farmers stay about 40 m away.
