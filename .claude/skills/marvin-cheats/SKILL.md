---
name: marvin-cheats
description: How the in-game Marvin (cheat/debug) menu works in Gothic-Unity and how to decide whether a new setting
    belongs there instead of DeveloperConfig / GameSettings.json. Use before adding a new debug toggle, tunable
    parameter or cheat, or when asked to extend the Marvin menu.
---

# Marvin / cheats

Marvin is the in-game debug menu (name from Gothic's own marvin mode). Before adding a parameter to
`DeveloperConfig`, check first whether it is rather an **in-game Marvin setting**.

## How Marvin works

- Lives in `Gothic-VR/Scripts/Adapters/Marvin/` (VR only). Flat mode has no equivalent as of now.
- `MarvinRootHandler` shows four tabs, wired by its serialized `_tabButtons` / `_tabContents` arrays (same order):
  **Logs** (`MarvinLogsTabHandler`, UberLogger view with severity/category filter), **Marvin** (`MarvinTabHandler`),
  **Inspector** (`MarvinInspectorTabHandler`) and **Dev** (`MarvinDevTabHandler`). Full guide: `Docs/marvin.md`.
- The whole menu is only active while `MarvinService.IsMarvinMode` is true. Every player can toggle it in game
  (no flag needed): menu open → type `marvin`/`42` or click the Gothic-Unity logo 3 times → menu close
  (`MarvinService.OnMenuClosed`, event `GlobalEventDispatcher.MarvinModeChanged`).
  `DeveloperConfig.ActivateMarvinMode` is only a developer shortcut to start with it on (off in `Production.asset`).
- Inspector flow: "Choose VOB" sets `MarvinService.IsMarvinSelectionMode` and the next hand grab stores the object
  in `MarvinService.MarvinSelectionGO`; "Select Hero" picks the player controller directly. The tab then calls
  `GetComponentsInChildren<IMarvinPropertyCollector>()` on that object and renders what they return.
- To expose values, a MonoBehaviour implements `IMarvinPropertyCollector` (`Gothic.Core.Models.Marvin`, so Core
  adapters can use it too) and returns `MarvinPropertyHeader` (section title) and
  `MarvinProperty<T>(name, getter, setter, min, max)` entries. Supported: `bool`, `int`, `float`.
  Example: `VRPlayerWeaponInteraction.CollectMarvinInspectorProperties`.
- `MarvinService` (Core) holds the selection state and the debug view switches (`IsViewOn` / `SetView`, event
  `GlobalEventDispatcher.MarvinViewChanged`). A new debug view = a `MarvinView` entry in
  `Gothic.Core.Models.Marvin` + a listener on `MarvinViewChanged` in the drawing adapter. Its start value may come
  from `DeveloperConfig` (the hitbox view reads `DeveloperConfig.ShowNpcColliders` that way). Views are runtime only.
  Existing: `MarvinView.Hitboxes` (`NpcColliderDebugAdapter`, `VRWeaponHitboxDebugView`).
- **Dev tab** = test-fight actions (spawn, freeze, weapons, stats, switches). The logic is a method on
  `MarvinDevService` (Core, ProjectScope); the buttons are a `MarvinDevSection` subclass (VR,
  `Gothic-VR/Scripts/Adapters/Marvin/`) built through `MarvinUiFactory`. Hover haptics are added automatically to
  every `Selectable` of the panel. Details: `Docs/marvin.md`.
- **Marvin tab = command console** (like the original F2 console, typed on the `VirtualKeyboard`). Grammar in
  `MarvinCommandService.BuildCommands()`: `root.Add("goto").Add("waypoint").Add(value).Runs(values => ...)`,
  `.Describe()`, `.Only(GameVersion...)`. Values: `MarvinClosedSetValue` (waypoints, instances, guilds - lazy, via
  `MarvinPrefixIndex`) or `MarvinNumberValue`. A node with `Runs()` and further children = optional value.
  The actions live in `MarvinCheatDomain`. Only commands in the grammar can be typed, so add a command only
  together with its action. Document new commands in the wiki page `Player/Cheats-and-Marvin-Mode.md`.

## Marvin or DeveloperConfig?

| Fits Marvin (runtime) | Fits DeveloperConfig / GameSettings.json |
|---|---|
| Tuning value you want to feel out in VR (forces, velocities, thresholds) | Needed before or during boot (paths, mod, game version, log level) |
| Debug switch you flip right before a scenario (e.g. ZSpy logs) | Editor-only helpers, spawn/skip options |
| Debug visualisation you switch while playing (a `MarvinView`) | Visualisation needed from boot in every build |
| Attached to one object type (weapon, NPC, hero) | Anything read once at registration/startup |

Caveats:
- Values cached at startup (e.g. `VmExternalDomain.RegisterExternals`) must be re-read live, otherwise the toggle
  does nothing.
- Global settings have no "selected object" - they need a persistent collector or an entry in the Marvin tab.
- Keep the Inspector value as the start value; Marvin only changes it for the current runtime.

## Reference: original Gothic cheats and tools

- Console commands: https://wiki.worldofgothic.de/doku.php?id=diverses:konsolen-befehle
- Cheats overview: https://www.worldofgothic.de/gothic/gothic_cheats.htm
- Modding guide/tutorial: https://mondgesaenge.de/MDB/guide_tutorial.htm
- zSpy (script debug output): https://gothic-modding-community.github.io/gmc/zengin/tools/zSpy/

**There may be more settings than listed here.** Check `./OpenGothic/common/marvin.cpp` (if present) and tell the user to check the original Gothic 1/2
(marvin mode, console, Gothic.ini) for further candidates before inventing a new parameter.
