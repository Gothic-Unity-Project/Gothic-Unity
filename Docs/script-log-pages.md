# Script log pages (The Chronicles Of Myrtana's bestiary and wanted posters)

The Chronicles Of Myrtana 2.0 (a Gothic 2 mod) has two more pages in its quest log (`MENU_LOG`): **Bestiariusz**
(an entry per monster: where it lives, a tip, damage type, resistance, weakness, a picture) and **Listy gończe**
(wanted posters: who, where, the reward, a portrait; "(Do oddania)" once ready to hand in, done ones only counted).
Its scripts fill them from engine hooks and write into the engine's menu items - neither exists here. The writes are
taken as data, the quest log menu shows them. Decision record:
[2026-12-22-km-bestiary-wanted](adr/2026-12-22-km-bestiary-wanted.md).

## How the mod does it

| Engine hook (HookEngineF in `INITMENUUTILS`) | Script | Does |
|---|---|---|
| `0x47C090` oCMenu_Log::SetLogTopics | `OCMENU_LOG__SETLOGTOPICS_HOOK` | `BESTIARY_SETTOPICS`, `BOUNTYLOG_SETTOPICS`: list lines |
| `0x47F3E0` (log shown) | `OCMENU_LOG__SHOW_HOOK` | `*_REFRESHUNLOCK`: clears `IT_DISABLED` of the page buttons |
| `0x47BEE0` (log closed) | `OCMENU_LOG__CLOSE_HOOK` | `*_CLEARTMP` |
| `0x4E6550` zCMenuItemList::DrawFront | `ZCMENUITEMLIST__DRAWFRONT_HOOK` | selected line -> `*_SELECTEDITEMID`, completed count text |
| `0x4E0360` / `0x4E03A0` zCMenuItem::Show / Hide | `MENUITEM_SHOW_HOOK` / `_HIDE_HOOK` | `*_UPDATESELECTEDITEM`: the viewer's texts and picture |
| `0x4E3340` zCMenuItemText::HandleEvent | `..._HANDLEEVENT_HOOK` | strafe / arrow keys: previous / next entry |

Data: `BESTIARYENTRIES_ARRAY` / `BOUNTYLOGENTRIES_ARRAY` are LeGo PermMem handles of a `zCArray` of instance symbols
(`BE_WOLF`, `BL_SLIPPY`, ... of the classes `BESTIARYENTRY`, `BOUNTYLOGENTRY`). `BESTIARY_LOGENTRY(name, inst)` adds
one (the `ITWR_BESTIARY_*` books, `BODOWINBOOK_APPLY`, Marvin's `BESTIARYCOMMAND`), `BOUNTY_BEGIN(name, inst)` the
notice boards (`PC_SQ411_SHOWBOUNTY_*`). A bounty's state comes from two script variables its instance points to
(`READYPTR`/`FINISHEDPTR`, `BOUNTY_GETSTATE`). The first entry sets `BESTIARYUNLOCKED` / `BOUNTYLOGUNLOCKED`.
The log topics `TOPIC_WANTEDPOSTER`/`TOPIC_BEASTIARY` are only texts of the "new entry" messages, not topics.

## Here

```
quest log opens (QuestLogMenu.FillLists)
  -> ScriptLogPageService.Refresh -> KmLogPagesDomain.Fill: BESTIARY_SETTOPICS (script)
       -> ZCMENUITEMLIST__INSERTEND (ours) -> ScriptLogPageService.AddEntry
entry clicked -> ScriptLogPageService.Select -> KmLogPagesDomain.Select:
       BESTIARY_SELECTEDITEMID = index, BESTIARY_UPDATESELECTEDITEM (script)
       -> ZCMENUITEMTEXT_SETTEXT / ZCMENUITEM_INSERTBACK (ours) -> SetText / SetTexture
  -> QuestLogScriptPagesView (QuestLogMenu's) shows the page's viewer items with those texts and pictures
```

| Class | Layer | Does |
|---|---|---|
| `Models/UI/ScriptLogPage`, `ScriptLogEntry` | Model | a page: its menu item names, unlocked, list lines |
| `Services/UI/ScriptLogPageService` | Service | the pages, the texts/pictures set on menu items, the registered source |
| `Services/UI/IScriptLogPageSource` | Service | what a mod's scripts provide: fill, select, save |
| `Domain/Vm/KmLogPagesDomain` | Domain | the source for KM: overrides, array reading, restore; owned by `VmIkarusLeGoDomain` |
| `Domain/SaveGames/ScriptLogPagesSaveSection` | Domain | `core.scriptLogPages` |
| `Adapters/UI/Menus/QuestLogMenu` | Adapter | the log's lists, the pages' lists among them |
| `Adapters/UI/Menus/QuestLogScriptPagesView` | Adapter (plain class, the menu's) | page buttons, a list's extras, the opened entry's viewer, back / previous / next arrows |

- The names come from the scripts: prefix `BESTIARY` / `BOUNTYLOG` + `ITEMLISTNAME`, `SELNAME`, `CONTENTVIEWER*`,
  `CONTENTVIEWERNAV*` (menu item names), `_SETTOPICS`, `_UPDATESELECTEDITEM`, `_SELECTEDITEMID`, `ENTRIES_ARRAY`,
  `UNLOCKED`, `COMPLETEDCOUNT`/`COMPLETEDINFO`. A missing one: the page is left out, warned once at start.
- Overridden (only the pages call them, KM 2.0 of 2026-12): `ZCMENUITEMLIST__INSERTEND`, `__DELETECONTENT`,
  `ZCMENUITEMTEXT_SETTEXT`, `ZCMENUITEM_INSERTBACK`, `ZCMENUITEMTEXT_SETTOPLINE` (no-op).
- Not run: the hooks themselves (they read the engine's menu objects), `*_REFRESHUNLOCK` (the button shows when
  `*UNLOCKED` is set), `*_HANDLEEVENT` (the arrows step through the list, past the last comes the first, like the
  mod). The completed count text is built like `ZCMENUITEMLIST__DRAWFRONT_HOOK` builds it
  (`PRINT_KMCOMPLETEDBOUNTIES` + `BOUNTYLOGCOMPLETEDCOUNT`).
- The scripts sort with `MEM_ArraySortFunc`; Ikarus' quicksort needs `MEM_ReplaceFunc`, labels and recursive locals,
  so it is ours (`VmIkarusLeGoDomain.ArraySortFunc`, stable, for every mod).
- Gothic menu texts break lines at a written-out `\n`: the service turns it into a line break.
- Pictures (`BE_WOLF.tga`, `WP_SLIPPY.TGA`, the scroll background) are back pictures put on the item while the menu
  runs (`AbstractMenu.SetItemBackPic`, one material per texture, kept).
- The page's previous / next arrows use the mod's own pictures (`MENU_SLIDER_L/R.TGA` of its NAV items) at their
  place; back is the topic viewer's arrow, bottom left.

## Save/load

- In Gothic the arrays are LeGo objects, saved in LeGo's own file next to the savegame - not loaded here
  (`VmIkarusLeGoDomain.OpenLeGoSave`). The handles are script variables and come back with `SAVEDAT.SAV`, pointing to
  another object of the new game. So: `UNITYSAVE.json` section `core.scriptLogPages` = per page the instance names in
  its array (`{"BESTIARY": ["BE_WOLF", ...], "BOUNTYLOG": ["BL_SLIPPY", ...]}`).
- `Reset()` (new game, before loading): the handle variables are set to 0, `INIT_BESTIARY`/`INIT_BOUNTYLOG` (in
  `INIT_GLOBAL`) make new arrays.
- `Restore()` runs before the world: the names wait and go into the arrays the first time a page is filled or the
  game is saved (an instance already in there isn't added twice).
- Everything else the pages read is a script variable saved by Gothic: `*UNLOCKED`, the bounties' `BOUNTY_*_SPAWN*`
  states, the books' read flags (`USE_BESTIARY_*.ITWR_*_CHECKREAD`).
- A savegame from before this section: the pages are empty after loading (as before), the buttons show if unlocked.

## Logs

`[KmLogPages]` (Ui): pages found at start, missing symbols, restored entries, failing scripts (once).
`[QuestLog]` (Ui): pages shown, items missing in the menu. `[ScriptLogPage]` (editor): entries per page.
