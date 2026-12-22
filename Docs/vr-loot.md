# VR loot

How the VR hero takes items out of bodies and containers. Decisions: [VR quick loot](adr/2026-12-22-vr-quick-loot.md).

## Where loot comes from

| Source | Grab without trigger | Code |
|---|---|---|
| Dead or knocked out NPC (`NpcContainer.IsDown`, `EnableNpcLooting`) | loot sockets and/or a tinted loot backpack (`DeveloperConfig.NpcLootMode`) | `VRNpc` -> `VRNpcLoot.Toggle` |
| Chest with a lid (`oCMobContainer` with an `.MDS`) | the lid opens by hand, the content spawns into the chest's slots | `VrHinge`, `VrChestSlots` |
| Container without a lid (e.g. orc mummies) | a tinted loot backpack next to it | `VRMobInteraction` -> `VRMobUseService` -> `VRStaticContainerLoot` |

The owners behind the views come from `InventoryTransferService` (Core): `NpcInventoryOwner` (Daedalus inventory of the NPC, worn armor stays), `ContainerInventoryOwner` (the container's `contents` string, saved with the world) and `PlayerInventoryOwner` (the hero).

New items for the hero and his own put back are two calls: `IInventoryOwner.Add` / `PlayerService.AddItem` (loot, a purchase, a script: like the engine's `oCNpcInventory::Insert`, `HeroItemsReceived` - a mod's `B_OnItemTaken` sees it) and `PutBack` / `PutBackItem` (a hand puts an item into his backpack or holster, a trade's offer returns). A hand's grab asks `VobContainer.IsNewItemForHero`: false for a VOB made from his inventory (backpack, holsters, favorites ring), a trader's unpaid goods, and once an item was his.

## Take all

`VrLootService.TakeAll(owner, soundPosition, sourceName)` is the one place for "everything at once": `InventoryTransferService.TakeAll` (each item the owner gives away, `IInventoryOwner.CanTake`, is removed from it and added to the hero - the same owner calls as taking the items one by one), the `INV_OPEN` sound, Gothic's own "N Items received!" (`VmService.PrintItemsTaken`) and a log line `[VrLoot] Took all from '<source>': <n> item(s)`. Users:

- the loot backpack's "Take all" button (`VRBackpack.OnTakeAllClick`, Immersion option `lootTakeAll`, dead NPCs and lidless containers only),
- the quick loot below.

## Quick loot

Chord: the grabbing hand's **trigger is already held when its grip grabs** (`VrLootService.IsQuickLootGrab`: `IVrInput.GetButton(hand, Trigger).IsActive` at the `Grabbed` event, hand or distance grab).

| Source | Quick loot | Code |
|---|---|---|
| Dead or knocked out NPC | everything at once, no loot shown, an open loot closes, an emptied corpse can't be grabbed anymore; nothing to take: "nothing to get" | `VRNpc.OnGrabbed` -> `VRNpcLoot.TakeAll` |
| Chest with a lid | lid grab takes the content; the lid is held and opens as usual; content already in the slots is removed (`VrChestSlots.RemoveTakenContent`); locked or still filling its slots: nothing | `VRVobContainer.OnLidGrabbed` |
| Container without a lid | everything at once, an open loot backpack closes; locked: nothing | `VRMobUseService.TryToggleStaticContainerLoot` |

Game rules stay the ones of the single take: the grab itself still tells the NPCs around that the hero uses the mob (`VRFocus` -> `HeroPerceptionService.OnHeroUsesMob`, PERC_ASSESSUSEMOB - owners react), locks are only opened by lock picking or the key, items move through the same inventory owners (Daedalus inventory, container contents). Items out of a body or a container were never world items, so taking them is no PERC_ASSESSTHEFT - the same as taking them one by one.

## Save / load

Nothing new is saved: the items end in the hero's inventory and leave the NPC's inventory or the container's `contents`, which the save game already stores.
