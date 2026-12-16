# VR help panels

Clicking the Gothic logo in the VR menu swaps the menu ring for three help panels at eye level; clicking it again
brings the menus back (`GothicLogoHandler` raises `GlobalEventDispatcher.GothicLogoClicked`, `TutorialHandler`
switches). Decision records: [2026-11-13-vr-help-panels](adr/2026-11-13-vr-help-panels.md),
[2026-11-22-vr-help-panels-swap](adr/2026-11-22-vr-help-panels-swap.md).

| Panel | Where | Content |
|---|---|---|
| `Quest2` (controls) | in place of the status menu | controller drawing, labels follow the control layout |
| `Hero Slots` | in place of the open Gothic menu | hero outline, the 4 body slots (both hips, backpack left shoulder, holster right shoulder) |
| `Help` | in place of the quest log | tabs left (`VRHelpTabs`), one page per topic right: controller drawing + text; the last tabs are the achievements list and the Chronicle |

## Files

- `Gothic-VR/Resources/VR/Prefabs/UI/Tutorials.prefab` - the three panels and their placement. Instances: player
  prefab `MenuHandler/Tutorials` (in game) and `MainMenu.unity` (main menu, same placement and swap).
- `Gothic-VR/Resources/VR/Prefabs/UI/ControllerHelpPage.prefab` - the controller drawing with one label per stick,
  stick click and button of both hands (`VRControllerHelpPage`). Used by `Quest2` and every help tab.
- Texts: string table `Gothic-UI` (`Gothic-Core/Localizations/`), keys `vr.controls.*` and `vr.help.*`, EN and DE.

## Placement

`MenuHandler` is scaled (0.35, 0.35, 1). The `Tutorials` root scales z by 0.35 so the panels have a uniform world
scale - otherwise yaw shears the panels. Hence the panels' local z is divided by 0.35 (-2.857 = 1 m towards the
player) and the side panels use the world yaw of the menus they replace (±49.8°, which is what their ±22.5° become
under the non-uniform scale). All three stand at y 0 like the menus, no tilt.

## Swap

`TutorialHandler` owns the state; it reacts only to clicks on its own `_logo` (main menu and player logo may
coexist). The `Tutorials` root stays active, `_panels` are switched.

- Show: `_panels` on; `_hiddenWhileShown` (player prefab: `StatusMenu`, `QuestMenu`) and the open Gothic menu
  (`MenuHandler.CurrentMenu`; asked on click, as `MenuHandler` opens `MENU_MAIN` before the panels' `Awake`) off.
  The logo stays visible and is the only way back.
- Hide (logo again): panels off, the hidden menus on.
- The next `MenuOpened` while shown (back button in a sub menu, or the menu reopened after a close, which opens
  `MENU_MAIN`): panels off, `_hiddenWhileShown` on; `MenuHandler` already activated the new menu. Nothing listens
  to `MenuClosed`.
- Main menu scene: the same swap; `_hiddenWhileShown` is empty there (no side menus).

## Labels follow the control layout

`VRControllerHelpPage.OnEnable` reads `IVrInput.ControlLayout` (default layout when not injected) and asks
`VrControlLayout.GetRole(side, slot)` for each stick and face-button label:

- The role's text from `_roleTexts` is shown; on a stick click the entry's `ClickText` ("Click: Jump") if set.
- `VrControlRole.None` or no entry: the label and its line are hidden.
- Trigger and grip labels show `_triggerText` / `_gripText` on both hands; empty hides them.

Changing a button while the panels are open shows on the next open.

## Adding a help tab

1. Add keys `vr.help.<topic>.tab`, `.text` and, if needed, `.trigger`, `.grip` (EN + DE) to `Gothic-UI`.
2. In `Tutorials.prefab` under `Help`: duplicate a `Tabs/Tab <topic>` button and a `Pages/Page <topic>`, point
   their `LocalizeStringEvent`s and the page's `ControllerHelpPage` texts at the new keys.
3. Append the button to `VRHelpTabs._tabs` and the page to `_pages` (same order). The buttons are 1.1 units apart
   from y 3.0 down (7 tabs: swim, trade, magic, ranged, ring, achievements, chronicle end at y -3.6); the headline
   starts at y -4.4, so an 8th tab needs them to move closer.

## Core page tabs: achievements, Chronicle

`Tab achievements` (key `achievements.tab`) with `Pages/Page achievements`, and `Tab chronicle` (key `chronicle.tab`)
with `Pages/Page chronicle`, each with `VRHelpCorePageTab`: the first time the page is shown it instantiates the Core
page prefab in its `_pagePrefab` (`Gothic-Core/Resources/Prefabs/UI/Achievements/AchievementsPage` /
`Chronicle/ChroniclePage`, 640 x 900 Canvas units at scale 0.01 = the 6.4 x 9 page). A direct prefab reference, not a
`PrefabType`: an enum serialized as a number would point at another prefab once an entry is inserted above it. The
page injects itself (`Awake`).
The achievements page (`AchievementsPage`) rebuilds on every open (first page), on a page flip and on an unlock while
open. It shows 4 lines per page (`_linesPerPage`), no scrolling: Gothic's up/down arrows (`O.TGA`, `U.TGA`, as in the
game menus, `UiPageArrow`) sit in the top/bottom right corner of the list, only when there is a page before/after.
They are UI pictures (RawImage + Button), not the menus' MeshRenderer arrows (`UiButtonTextured`): `VRUiOnTop` draws
meshes before UI pictures, so the panel background would cover them. The list ends above the "VR Hilfe" footer.
The Chronicle page (`ChroniclePage`, `Docs/chronicle.md`) uses the same arrows, but fills its pages by measured text
heights instead of a fixed line count.
In the in-game menu (`MenuHandler`, drawn on top of the world by `VRUiOnTop`), `VRHelpCorePageTab` calls
`VRUiOnTop.Apply()` on every show, after the page's own build: the page is loaded after the menu's on-top pass, and
pictures left at the default UI material (icons, line backgrounds, progress bars, page arrows) would be covered by the
on-top panel background. Lines cloned later (page flip) are copies of templates that pass already covered. Texts are
wrapped by `VRUiOnTop` itself when they change. The main menu's help panel has no `VRUiOnTop`.

The Chronicle's red seals (`ChronicleSeal`: on the Gothic-Unity logo, on `Tab chronicle`) are prefab children that
toggle their `Graphic.enabled`, never their GameObject: `VRUiOnTop.Apply` includes inactive children, so a seal shown
later already has the on-top material.
Seal prefab: `Gothic-Core/Resources/Prefabs/UI/Chronicle/ChronicleSeal.prefab`. Instances: `Tab chronicle` (right
edge), and the logo's top right corner on the logo instances in `VR - Player XRI.prefab` (`MenuHandler/Gothic-logo`)
and `MainMenu.unity` - not in the shared `Gothic-Unity-logo.prefab`, which the loading screen uses too.

`VRHelpPanelAchievementRecheck` on `Help` re-checks the story variables each time the panel opens (a fallback
moment), so the tabs stay a plain switcher. See `Docs/achievements.md`.
