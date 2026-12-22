# Script screen (LeGo views, texts, item renders)

Ikarus/LeGo mods draw their own HUD on Gothic's screen: views (textured rectangles), text lines and item renders.
LeGo builds the engine's `zCView`/`zCViewText` objects by machine code and the engine draws them - neither exists in
Gothic-Unity. The calls are kept as data instead, and the platform draws them. First user: the crafting panel of
The Chronicles Of Myrtana 2.0 (a Gothic 2 mod). Decision record:
[2026-12-22-km-crafting-view](adr/2026-12-22-km-crafting-view.md).

## Flow

```
script (e.g. CRAFTINGVIEW_SHOW)
  -> LeGo function, overridden (VmLeGoScreenDomain)       ViewPtr_*, Print_Ext, Render_*, Print_Get*
  -> ScriptScreenService (ScriptScreenElement per view/text/item)  -> GlobalEventDispatcher.ScriptScreenChanged
  -> VR: VRScriptScreen (world-space canvas beside the view, redrawn in LateUpdate after a change)
```

| Class | Layer | Does |
|---|---|---|
| `Models/UI/ScriptScreenElement` | Model | one view / text / item render: virtual rect (0..8192), texture, text, font, zColor, open, order |
| `Services/UI/ScriptScreenService` | Service | the elements, the pixel screen the scripts measure in (1920x1080), change event |
| `Domain/Vm/VmLeGoScreenDomain` | Domain | the LeGo overrides below; owned by `VmIkarusLeGoDomain` |
| `Domain/Vm/VmLeGoItemDomain` | Domain | `Itm_GetPtr`: an oCItem-shaped block of virtual memory with the item's fields |
| `Gothic-VR/Adapters/UI/VRScriptScreen` | VR adapter | draws the open elements, left stick / clicks -> events |

## Overridden LeGo functions

| Function | Here |
|---|---|
| `Print_GetScreenSize` | sets `Print_Screen` to 1920x1080 and `Print_Ratio` (the engine viewport is 0 here) |
| `Print_ToVirtual`, `Print_ToPixel` | with that screen |
| `Print_GetStringWidth`, `Print_GetFontHeight` | from the game's `.fnt` (`FontService`) |
| `Bar_GetInterfaceScaling` | 1.0 (KM scales its panels by the HP bar view, which doesn't exist) |
| `ViewPtr_Create` | a `zCView`-sized memory block (its address is the pointer) + a `View` element |
| `ViewPtr_SetTexture/Open/Close/Top/Delete` | on our views; any other pointer runs LeGo's own function |
| `Print_Ext` | time -1: a `Text` element, handle from `0x7E000000` up; else a timed `PrintScreen` message, -1 |
| `Print_DeleteText`, `Hlp_IsValidHandle` | our text handles; other handles go to LeGo's own function |
| `Render_AddItemPrio` | an `Item` element (closed until `Render_OpenView`) + a `RenderItem` memory block |
| `Render_AddViewPrio` | a `RenderItem` block for our view, the view counts as open (LeGo draws listed views) |
| `Render_OpenView/CloseView/Remove` | on our entries; `Remove` deletes the view too, like LeGo |
| `Itm_GetPtr` | `VmLeGoItemDomain`: C_Item fields copied to their offsets, so `C_Item` and Ikarus' `oCItem` read |
| `Hlp_GetInstanceID(_^(ptr))` | the item's instance for an `Itm_GetPtr` block (`VmVirtualMemory.SetInstanceId`), also in `oCItem.instanz` |

The `RenderItem` block has `view`, `inst`, `view_open`, `itmPtr` (non-zero for items) written, so script code reading
it works (KM's `Render_Top`). Not done: LeGo's `View_*` handle API (its views go to LeGo's own functions, nothing is
drawn), `ViewPtr_SetColor/SetAlpha/Move/Resize`, `ViewPtr_AddText`, `Print_GetText`, sprites, bars.

## VR drawing

- Only open elements are drawn; a view over the whole screen (`IsScreenTint`, KM's fade view) is not - the fade is
  `ScriptFadeChanged`.
- The panel is the bounding box of what is drawn, 0.8 mm per script pixel, 1 m away, 25 degrees left of the view and
  15 cm below the eyes. In a dialog (player pinned) placed when the first element appears and kept until all are
  gone; outside a dialog (a mod's HUD text) it follows the head every frame.
- Views: `RawImage` with the Gothic texture; clicking one raises `ScriptScreenElementClicked(pointer)`.
- Texts: Gothic font sprites (`GothicText`, tinted), font size = the `.fnt` line height in script pixels. zColor
  alpha 0 counts as opaque.
- Item renders: the item's mesh (`VobService.CreateItemMesh`, colliders removed), centered, 80 % of its view,
  4 cm in front of the panel, turning. The same item is kept across redraws.
- Left stick sideways, only in a dialog (moving is locked then): `ScriptScreenNavigated(-1/1)`.
- Redrawn (all children made again) only after a change, in `LateUpdate`; 30 redraws in a row log a warning once
  (a script changing the screen every frame - then reuse by element id is the next step).
- Virtual <-> pixel conversion: `ScriptScreenService.ToVirtual/ToPixel` only (also LeGo's `Print_ToVirtual/ToPixel`).

## The Chronicles Of Myrtana's crafting panel

`KmCraftingViewDomain` (owned by `VmExternalService`, only if `CRAFTINGVIEW_SHOW`/`CRAFTINGVIEW_UPDATE` exist) is
`CRAFTINGVIEW_UPDATE` in C#. The mod calls it from an engine hook every frame (`oCInformationManager::Update`); here
it runs when the highlighted dialog line changes:

- `VRDialog` adds a `VRDialogItemHover` to each line; pointing at a line calls `DialogService.HighlightInfo` /
  `HighlightChoice` -> `DialogHighlightDomain` -> `GlobalEventDispatcher.DialogOptionHighlighted`. A chosen line or a
  closed box raises `null`. Pointing away keeps the last line (Gothic always has one highlighted).
- C_Info lines: `C_Info.nr` ranges pick the recipe array (`WEAPONRECIPEINSTANCE` 10000, `POTIONRECIPEINSTANCE`
  10100, `MEALRECIPEINSTANCE` 10200, `SCROLLRECIPEINSTANCE` 10300, `RUNECRAFTING` 10400, `RUNEUPGRADE` 10450,
  `ARMORUPGRADE` 10500, `MISCRECIPE` 10800, weapons again at 20000) -> `CRAFTINGVIEW_SHOW(recipe, mode, 1)`.
- Choice lines ("1.", "Wszystko. (3)"): the recipe in crafting (`POTIONALCHEMY_INSTANCE`, ..., first one set) and the
  amount from the text, "use all" texts built like the scripts build them (`PC_CRAFTRECIPEITEM_MAX`).
- Traders: `CRAFTINGVIEW_CHECK*` (by `CRAFTINGVIEW_DIALOGMODE`) map the line's text to an item, shown without tabs.
- Tabs: `ScriptScreenNavigated` or a click on `CRAFTINGVIEW_NAVL/NAVR` toggles `CRAFTINGVIEW_SELECTEDTAB` and shows
  `CV_CURRENTITEM/MODE/AMOUNT` again (`CRAFTINGVIEW_TABSWITCHER`).
- Empty recipe arrays (their init didn't run) are filled once with `CRAFTINGVIEW_SETUPRECIPESARRAY`.
- A `CRAFTINGVIEW_ISOPEN` from a savegame without our views is reset instead of hiding views that don't exist.
- The tables (nr ranges, variable names) are from KM 2.0's scripts of 2026-12; missing symbols are warned at start.
- Script functions run with self = the dialog partner (also for tab switches and hiding: the last highlighted line), other = the hero, restored after; a failing call is logged
  once and doesn't break the dialog.

## Save/load

Nothing is saved: LeGo keeps screen objects in its own PermMem file, which isn't loaded. A new VM (load, new game)
clears the screen (`VmLeGoScreenDomain.Stop`). The panel is rebuilt from the scripts on the next highlight.

## Logs

`[LeGo]` (ZenKit): fallback to LeGo's own function, once per function; `Itm_GetPtr` problems. `[KmCraftingView]`
(Dialog): active, tab switches, failures (once). `[VRScriptScreen]` (Ui): shown/hidden, missing item meshes.
`[Dialog] Highlighted ...` (editor only).
