# Save games

How Gothic-Unity saves and loads a game, which ZenKit pitfalls it works around and how to store additional state.
Entry point: `SaveGameService` (`Assets/Gothic-Core/Scripts/Services/World/SaveGameService.cs`).
Why it's built this way: Docs/adr/2026-10-26-save-games.md and Docs/adr/2026-12-12-save-games-like-gothic.md (replaces
decision 2 of the first).

## Folder layout

Gothic's own folder and slots, shared with the original game: `<Gothic>/Saves/savegameN/`. A mod started by its own
game ini has GothicStarter's folder: `g2_classic.ini` -> `saves_g2_classic/`. A mod with its own game folder keeps its
saves in there. Folders are found in any case (`SaveSlotFolderDomain`). The load/save menu shows as many slots as the
scripts' `MENU.DAT` has (G1 15, G2 20). `Saves_GothicUnity*` of earlier builds isn't read anymore.

We only touch `savegameN` folders. `current/`, the quicksave, Steam's cloud file and a player's own copies stay as they
are.

| File | Content | Written by |
|------|---------|------------|
| `SAVEINFO.SAV` | Title, world, date, game time, play time (load menu) | ZenKit |
| `THUMB.SAV` | Thumbnail. Never empty: an empty file makes `SaveGame.Load()` fail | ZenKit |
| `SAVEHDR.SAV` | Path of the current world below `_work/data/worlds` like Gothic (`NEWWORLD\NEWWORLD.ZEN`; G1 `WORLD.ZEN`). Without the folder Gothic2.exe renders the world black. Not read when loading (`SAVEINFO.SAV` names the world) | ZenKit, folder added by `SaveGameWorldDomain` |
| `SAVEDAT.SAV` | Daedalus globals (int), told infos, log topics, game time, guild attitudes | ZenKit |
| `<WORLD>.SAV` | One per visited world: VOB tree (incl. NPCs near the hero, hero itself), far NPC list, waynet | ZenKit |
| `UNITYSAVE.json` | Header + sections for state Gothic doesn't store | `UnitySaveDomain` |

A save is written into `savegameN.gothic-unity-tmp` first and replaces the whole slot afterward
(`ReplaceSlotFolder()`): a failed save keeps the old slot and the save menu says so. A crash between the two folder
moves leaves `savegameN.gothic-unity-bak`: the save menu restores it and removes leftover temporary folders
(`RecoverInterruptedSaves()`).

`UNITYSAVE.json` is written last and holds a fingerprint of the slot (`SaveSlotFingerprint`: names and sizes of all
`.SAV` files, content of `SAVEDAT.SAV` and `SAVEINFO.SAV`). Gothic.exe copies our file into the slots it saves itself:
the fingerprint doesn't match there, and the file is ignored with a warning. So is one of another schema version. It's
checked when a slot is loaded, not when the menu lists the slots.

## What is stored where

Everything Gothic's format can hold is stored in it, so original saves load the same way:

| State | Storage |
|-------|---------|
| Hero / NPC stats (level, xp, lp, attributes, protection, missions, hit chances, guild) | oCNpc VOB (`NpcProxy.CopyStatsFromInstance()`) |
| True guild (`Npc_SetTrueGuild`) | oCNpc `guildTrue`, also at runtime (`NpcContainerExtension.GetTrueGuild()`) |
| Attitude towards the hero (permanent, temporary) | oCNpc `attitude`, `tmpAttitude`, the same numbers as at runtime (see "Attitudes") |
| AiVars | oCNpc VOB (`SaveGameNpcDomain.FlushAiVars()`; G1 50 values, G2 100) |
| Inventory | oCNpc `packed` strings, items separated by `,` like Gothic (see "Gothic's save layout") |
| Equipped items | oCNpc item list: one item object each (script flags + `ITEM_ACTIVE`), weapons also in their holster slot (`ZS_SWORD`, `ZS_LONGSWORD`, `ZS_BOW`, `ZS_CROSSBOW`, `inInv`) or, if `fightMode` says it's drawn, in the hand (`ZS_RIGHTHAND`, bow `ZS_LEFTHAND`), armor in `ZS_TORSO` (helmets `ZS_HELMET`): Gothic.exe dresses NPCs from that slot |
| Weapon a goblin/skeleton only holds (`Npc_SetToFightMode`; `fightMode` 1) | slot `ZS_RIGHTHAND`, `inInv`. G1: item object with `ITEM_ACTIVE`, not in `packed`. G2: stays in `packed`, the slot has its own object with `ITEM_NFOCUS`. At runtime the same slot and object (filled by the constructor, `NpcInventoryService.HoldFistModeWeapon()`), not equipped; only G1's move from `packed` into the item list is done when saving |
| Routine, waypoint | oCNpc `CurrentRoutine` (`NpcRoutineService`), `ScriptWaypoint` (`AiHandler`) |
| AI state started by `AI_StartState` (attack, flee, unconscious, ...) | oCNpc `curState` with `isRtnState` = false. Loading makes it the next state, it restarts from its start function like in Gothic (`SaveGameNpcDomain.ContinueSavedState()`). Not `ZS_Talk` |
| Hero knocked out | oCNpc `curState` `ZS_UNCONSCIOUS`, valid, index -4 like Gothic (`NpcKnockoutDomain`); cleared when he gets up. Loading lays him down before the NPCs act, his recovery time starts once the world is visible |
| NPC target (`Npc_SetTarget`) | oCNpc `enemy` reference (`SaveGameWorldDomain.StoreTargets()`): NPCs of the same save and the hero (while saving) |
| Dead NPCs | HP <= 0 (`BsDead` is set when loading, they lie on the ground: `S_DeadB`) |
| Items in the world (taken, dropped, moved) | world VOB tree (`WorldContainer.Vobs`), position from the item's body |
| Chest content | at runtime `oCMobContainer.Contents` (VR: `VrChestSlots` follows its slots); saved as item objects like Gothic, `contains` empty |
| Movers (reached key, a move in progress) | `zCMover.ActKeyframe`, `NextKeyframe`, `ActKeyframeF`, `AdvanceDir`, `MoverState` (`MoverAdapter`) |
| Remaining trigger activations (zCTrigger, oCTriggerScript, zCTriggerList) | `CountCanBeActivated` (`ZenKitExtension.TryConsumeActivation()`) |
| Trigger list in progress (next target, seconds until it's sent) | `zCTriggerList.ActTarget`, `zCVob.NextOnTimer` (`TriggerListHandler`, `IsTimerPending()`) |
| Script globals, infos, log topics, time, guild attitudes | `SAVEDAT.SAV` (`SaveGameDaedalusDomain`) |
| Told infos | `SAVEDAT.SAV` info list: every C_INFO of the scripts, like Gothic (`SaveGameDaedalusDomain.PrepareInfoStates()`) |
| G1 script int arrays (index > 0) | `UNITYSAVE.json` section `core.scriptArrays` |
| Float, string and NPC script variables (Gothic saves ints only) | `UNITYSAVE.json` section `core.scriptVars` |
| Rain window of the day | `UNITYSAVE.json` section `core.sky` (`SkyService`; we can't write Gothic's sky controller, see pitfalls). Original saves: read from the world's sky controller (`SkyService.ResetRainWindow()`) |
| Current mob states (wheels, levers, open doors and chests) | `UNITYSAVE.json` section `core.mobStates` (`VobContainer.MobState`, per world, by type and position) |
| VR holster items | `UNITYSAVE.json` section `vr.carriedItems` |

Items in the VR hands are inventory (`VRPlayerService.SetGrab()`). They're inside the backpack after loading.

## Saving

The runtime layout (below) is converted into Gothic's layout right before ZenKit writes a world, and undone afterward
by `GothicSaveLayoutScope` (`Dispose()`, also when writing fails): NPC inventories (`SaveGameInventoryDomain`), world
items and chests (`SaveGameVobDomain`). An NPC whose world we leave stays in Gothic's layout until its next
visit converts it back.

Items a model script added to an NPC's inventory for his hand (`NpcProperties.SlotItems`, not `IsOwn`: the smith's
hammer at the anvil, the hot blade at the forge) are left out of the saved inventory. The hand is empty after loading
and the animation adds them again. An item he had before is saved.

Like Gothic, saving is refused while the hero is dead, during a dialog or without a running world (`SaveGameService.CanSave()`; the save menu shows the reason).

## Loading

1. `LoadSavedGame()` reads the save and its world first (`TryReadWorld()`). An unreadable save or world keeps the
   running game, the load menu says so. `LoadNewGame()` and `ChangeWorld()` (level change) read the world first too.
2. `UnloadGameStart` (old game still exists: dialogs end, VR rig is emptied), `LoadGameStart` (new VM).
3. `SAVEDAT.SAV` is restored into the new VM, `UNITYSAVE.json` sections get `Restore()`.
4. The world comes from the save (`IsWorldRestored`), otherwise from its .zen (`IsWorldEnteredFirstTime` ->
   `STARTUP_*` runs).
5. NPCs are created from the save's VOBs: their instance constructor runs (name, visuals, ...), afterward the saved
   VOB values win (`SaveGameNpcDomain.InitInstanceFromSave()`). The constructor's `on_equip` functions don't run,
   the saved values hold their effect already (`EquipDomain.RunItemFunction()`). `INIT_*` runs again without
   `Wld_Insert*`.
6. World start triggers don't fire for a restored world (like OpenGothic).

## Gothic's save layout

Original Gothic saves and ours are one format with one reading path. `UNITYSAVE.json` is optional: without a valid one
every section keeps its `Reset()` state. What Gothic stores differently is converted into our runtime layout once,
when a world is read from a save file:

| Gothic | Runtime | Where |
|--------|---------|-------|
| Chest content as item objects (amount each); `contains` keeps the .zen's initial content (Gothic ignores it, so do we) | `contains` string, no item objects | `SaveGameVobDomain` (`SaveGameService.TryReadWorld()`) |
| NPC inventory: partly `packed` (G1 per category, G2 one string), the rest as item objects with amount and script flags; equipped ones have `ITEM_ACTIVE` too | every item in `packed` per category, equipped ones too (`NpcProperties.EquippedItems`); the item list is empty | `SaveGameInventoryDomain.ToRuntimeLayout()`, per NPC when it's created (needs the VM for the categories) |
| World items: `amount` 1+, `flags` = script flags (mainflag \| flags) | `.zen` VOBs have 0: every reader treats 0 as 1 | written by `SaveGameVobDomain` |
| World items: `bboxMin/MaxWS` | around the mesh where it lies. 0,0,0 = Gothic doesn't draw the item | runtime never updates it, `SaveGameVobDomain` calculates it when saving |
| Item VOBs: `vobFarClipZScale` G1 2, G2 1 | ZenKit's `new Item()` has 2 | `IContextGameVersionService.ItemFarClipScale`, set when saving |
| `nextOnTimer` = FLT_MAX on every VOB (no timer) | `ZenKitExtension.IsTimerPending()`: 0 < t < `NoTimer`; ZenKit's default is `NoTimer` | `TriggerListHandler` |
| Far NPCs at position 0 (never placed; always written into the far list, also without a waypoint) | routine waypoint | `NpcInitializerDomain`, `SaveGameWorldDomain.StoreNpcs()` |
| Guild table as [other][self] | the same: only `GameStateService.GetGuildAttitude()`/`SetGuildAttitude()` know the order | `SaveGameDaedalusDomain` (1:1 copy) |
| Info list with every C_INFO (G1 ~1.5k, G2 ~4k) | the same: we fill the missing ones once per SaveGame. `Npc_KnowsInfo` looks the name up in `InfoStateIndex` (O(1)); a non-info symbol is unknown and never added | `SaveGameDaedalusDomain`, `SaveGameService.IsInfoKnown()`/`SetInfoTold()` |
| Rain window in the world's sky controller | `SkyService` rain window | `ZenKitExtension.TryGetRainWindow()` |

Chests: Gothic's own saves keep the .zen's initial `contains` next to the item objects; we write `contains` empty
(Gothic ignores it when loading a save).

Leaving a world (level change) stores its state into its `WorldContainer` (`StoreCurrentWorldState()`). A revisit in
the same session restores it like a save game (`IsWorldRestored`: no `STARTUP_*`, no world start triggers).

## Attitudes

Like Gothic, every NPC has two numbers towards the hero (permanent and temporary). Between two NPCs only the guild
table counts. `NpcAttitudeDomain` (owned by `NpcHelperService`) writes them:

- a new NPC gets its number from the guild table, unless its constructor sets one (G2's summoned monsters)
- a refresh sets both numbers of every NPC in the current world from the guild table, by the true guilds. Anger is gone
  then. It runs when the hero's true guild is set (`Npc_SetTrueGuild`), after `Wld_ExchangeGuildAttitudes`, and once a
  world entered the first time is created
- `Wld_SetGuildAttitude`, a new guild of another NPC and a transformation scroll don't refresh. While the hero is
  transformed, NPCs judge him by the guild table and his current guild instead of their numbers

Saving and loading don't touch the numbers. G1's `INIT_*` scripts exchange the guild table on every load, so loading
calms angry NPCs; G2's don't, so they stay angry. NPCs of other visited worlds keep the numbers from when the hero left.

## World items: who owns an item?

`GlobalEventDispatcher.StoreWorldStateStart` (before saving and before leaving a world) lets the platform decide by
the scene. VR (`VRCarriedItemsSaveService.SyncWorldItems()`):

- inside a socket (holster, backpack, chest, loot slot): not part of the world
- inside a hand: inventory; not part of the world. When leaving a world, the hand lets go of it silently: it's
  inside the backpack in the next world.
- lying around: part of the world
- child VOBs which were never taken (e.g. an item lying on a mover) are part of the world through their parent.
  The first grab detaches them (`SaveGameService.DetachChildVob()`).

## Adding state: ISaveStateSection

State which Gothic doesn't store goes into a section of `UNITYSAVE.json`:

```csharp
public class MyFeatureSaveSection : ISaveStateSection
{
    public string Key => "vr.myFeature";   // owner prefix: core., vr., flat., <modId>.
    public int Version => 1;              // increase when the data format changes

    public JToken Capture() => new JObject { ["Value"] = _value };

    // New game, and right before Restore(): forget the previous game.
    public void Reset() => _value = 0;

    // Called while loading, before the first world exists. Apply world related data later
    // (e.g. GlobalEventDispatcher.WorldSceneLoaded).
    public void Restore(JToken data, int savedVersion) => _value = data.Value<int>("Value");
}

saveGameService.RegisterSection(new MyFeatureSaveSection());
```

- Register once, before a save game can be loaded. Core's sections live in `Domain/SaveGames/` and are registered in
  `SaveGameService.Init()`. Modules register their own (VR: `ReflexVRSceneInstaller`), Core doesn't know them.
- `Reset()` runs for every section on a new game and before loading, also if the save has no data for it.
- Sections without a registered owner (newer build, other platform, removed mod) are kept when saving again.
- The header (`UnitySaveHeader`) stores build, game, mod ini and a script signature. Other scripts only log a warning.

## ZenKit pitfalls (shipped binaries)

| Problem | Workaround |
|---------|------------|
| `new Npc()` has `PhysicsEnabled=true`. In G1, ZenKit then reads a rigid body which wasn't written: the world save is unreadable and loading allocates memory endlessly | `SaveGameNpcDomain.ClearPhysicsFlag()` before saving |
| G2 has one packed inventory string without categories | ZenKit joins ours when writing; `SplitPackedInventoryAfterLoad()` sorts the items back |
| Empty `THUMB.SAV` makes `Load()` fail | `SaveGameThumbnailDomain` always writes a thumbnail |
| `SaveGame.Save()` deletes the target folder if the SaveGame was loaded from elsewhere; it copies the old folder first | We save through the loaded SaveGame into a temporary folder, then swap |
| World lookup inside a save is case-sensitive | Worlds are saved and looked up upper case without extension |
| G1 `SAVEDAT.SAV` stores one value per variable | Section `core.scriptArrays` |
| `IVirtualObject.Children` creates new wrappers on every call | The world list keeps the wrappers it creates the world with; children are found by values |
| A VOB reference (e.g. `Npc.Enemy`) is another object than the same VOB in the world lists | Found by name and position (`SaveGameNpcDomain.RestoreTargets()`) |
| oCMobInter `State` is Gothic's `stateNum` (number of states, 1 for every door/chest), not the current state | Never written. The current state is `VobContainer.MobState`, section `core.mobStates` |
| The shipped ZenKitCAPI has no `ZkSkyController_new`, worlds from a .zen have no sky controller | Rain window in section `core.sky` (`new SkyController()` throws and fails the save) |
| On IL2CPP (Quest, Pico) every C# string handed to ZenKit is sent as UTF-8 instead of the installation's code page, because IL2CPP ignores ZenKit's custom string marshaller: non-ASCII characters come back as two wrong ones. Mono (editor, Windows build) is fine | `ConcatStrings` exchanges its strings with the VM as bytes (`ZenKitVmExtension.PushNativeString()`, `VmExternalGuard.RegisterStringExternal()`). Still open: the Ikarus/LeGo overrides that return text (`STR_SubStr`, `STR_Upper`, `MEM_ReadString`, `SB_TOSTRING`), script string variables restored from a save (`ScriptVarsSaveSection`) and ZenKit's other string setters |
| `zCTriggerList.SendOnTrigger` is the message direction (always true), not "a target is pending" | `ZenKitExtension.IsTimerPending()` marks a pending target |
| `world.SkyController`: the wrapper's finalizer frees the native object and crashes | `ZenKitExtension.TryGetRainWindow()` suppresses the finalizer (the only place reading it) |
| Cutscene play lists of a loaded save are weak references: ZenKit writes them as empty objects and Gothic.exe crashes (`zCCSPlayer::Unarchive`) | `SaveGameWorldDomain` writes a fresh cutscene player (last process day and hour kept) |

Tests:
- `Assets/Gothic-Tests/PlayMode/SaveGameZenKitTest.cs`: the ZenKit pitfalls (world round trips need a configured
  Gothic installation).
- `Assets/Gothic-Tests/EditMode/SaveGames/`: `UNITYSAVE.json` (sections kept, restored, failing; ignored
  without a matching fingerprint), slot folders and world names.
- `Assets/Gothic-Tests/PlayMode/SaveGameGothicLayoutTest.cs`: every save of ours in the local installations has Gothic's
  layout.
- `Assets/Gothic-Tests/PlayMode/NpcAttitudeTest.cs`: attitudes and true guild, refresh and save round trip (needs a
  configured Gothic installation).
- `Assets/Gothic-Tests/PlayMode/SaveGameHandItemsTest.cs`: items added for the hand are left out (needs a configured
  Gothic installation).

## Known limitations

- No quicksave: Gothic's own is neither listed nor written.
- Hand items are inside the backpack after loading (a VR hand needs the grip pressed).
- Like in Gothic, an AI state restarts from its start function: queued AI actions and state timers aren't saved
  (OpenGothic saves them). Saves of older builds marked almost every state as a routine state: their NPCs start the
  routine.
- NPC references inside script variables: monsters share their instance, any NPC of it is taken.
- Gothic's oCNpc has no body state: every NPC with HP <= 0 is dead after loading. An NPC which scripts prepared with
  HP 0 without killing it lies on the ground then.
