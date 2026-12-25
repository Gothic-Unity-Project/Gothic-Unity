# ADR: The Chronicles Of Myrtana's crafting panel in VR

- Date: 2026-12-22
- Technical details: Docs/script-screen.md

## Context

The Chronicles Of Myrtana 2.0 is a Gothic 2 mod. When the hero cooks, brews, writes scrolls, makes runes, arrows or weapons, or buys from some traders, each recipe is a line in the dialog box. Next to the box a panel shows the highlighted recipe: two tabs ("Ingredients" and "Properties"), the item, and each ingredient with how many the hero has and needs, green when there are enough.
The mod draws that panel itself with LeGo, a script library that creates the engine's screen objects (views, text lines, item renders). The engine draws them; Gothic-Unity has no such engine objects, so nothing was shown. What starts the panel is a hook into the engine's dialog box that runs every frame and reads the highlighted line; we don't run engine hooks, and our dialog box had no "highlighted line" at all. The strafe keys switch the tabs.

## Decisions

1. **LeGo's screen functions are ours, for every mod: views, text lines and item renders become a list of things on a virtual Gothic screen, and the platform draws them.** The mod's own scripts still decide what the panel shows, so its texts, colours and layout stay the mod's. Not chosen: a panel of our own for this one mod, built from its recipe data (more of the mod's rules copied into C#, and every other LeGo screen would still be empty).
2. **In VR the screen is a panel beside the player's view, at the place it appears and only as big as what is drawn on it.** It stays where it was put until everything on it is gone. A picture over the whole screen (the mod's fade to black) isn't drawn: we have our own fade for that. Not chosen: the whole Gothic screen in front of the eyes (mostly empty, covers the dialog box), or a panel that follows the head (tiring to read).
3. **The item is its 3D model, turning in front of the panel,** like Gothic's inventory renders. Not chosen: no item at all (the panel looks empty without it).
4. **The line the pointer is on is the highlighted line.** Pointing away keeps the last one, as Gothic always has one line highlighted; choosing a line or closing the box ends it. Nothing is highlighted before the pointer touches a line (Gothic starts on the first one).
5. **What the engine hook did is done in C# for this mod only, when the highlighted line changes:** it finds the recipe for the line and lets the mod's script draw the panel. Not chosen: running the mod's own hook function, which reads the engine's dialog box from memory - we would have to fake the engine's dialog objects.
6. **The tabs switch with the left stick pushed sideways, or by clicking the arrows on the panel.** Moving is locked in a dialog, so the stick is free. Not chosen: buttons (all are taken in VR).
7. **VR only.** The flat-screen mode isn't built yet.

## Consequences

- Cooking, alchemy, scrolls, runes, smithing, arrows and the traders' item panels of The Chronicles show their panel next to the dialog box.
- Other LeGo mods that print permanent texts or show views now have them on that panel too; timed LeGo texts become our screen messages.
- Not done yet: LeGo's handle-based views (status bars, buff lists), moving, resizing and colouring views, sprites. They still show nothing.
- Nothing of the panel is saved (LeGo's own save file isn't loaded); it is drawn again on the next highlighted line.
- The panel is built from code; a prefab for it waits for the Editor tooling. Its size and place are fixed, not an option.
