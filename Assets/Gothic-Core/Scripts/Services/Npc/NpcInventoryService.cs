using System.Collections.Generic;
using System.Linq;
using Gothic.Core.Const;
using Gothic.Core.Domain.Inventory;
using Gothic.Core.Domain.Meshes.Builder;
using Gothic.Core.Domain.Npc.Actions.AnimationActions;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vm;
using Gothic.Core.Models.Vob;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Meshes;
using Reflex.Attributes;
using ZenKit.Daedalus;
using static Gothic.Core.Models.Vm.VmGothicEnums;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Services.Npc
{
    public class NpcInventoryService
    {
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly VmCacheService _vmCacheService;
        [Inject] private readonly MeshService _meshService;
        [Inject] private readonly ConfigService _configService;

        private readonly EquipDomain _equipDomain = new EquipDomain().Inject();
        private readonly NpcArmorMeshBuilder _armorMeshBuilder = new NpcArmorMeshBuilder().Inject();

        /// <summary>
        /// The NPC whose item function (on_equip/on_unequip) runs right now, null otherwise.
        /// </summary>
        public NpcInstance ItemFunctionOwner => _equipDomain.ItemFunctionOwner;

        /// <summary>
        /// The hero tried to plunder a body with nothing to take: vanilla (OpenGothic GameScript::printNothingToGet)
        /// calls the script's player_plunder_is_empty (G2 prints "nothing to get"); G1 has none and only plays an
        /// animation, which we skip.
        /// </summary>
        public void PrintNothingToGet()
        {
            var vm = _gameStateService.GothicVm;
            var function = vm.GetSymbolByName(DaedalusConst.PlayerPlunderIsEmpty);
            var hero = vm.GetHeroContainer();
            if (function == null || hero == null)
                return;

            var oldSelf = vm.GlobalSelf;
            vm.GlobalSelf = hero.Instance;
            try
            {
                vm.Call(function.Index);
            }
            finally
            {
                vm.GlobalSelf = oldSelf;
            }
        }

        /// <summary>
        /// The Chronicles Of Myrtana 2.0 (Gothic 2 mod) locks the loot of its traders and of the hero's party members
        /// (the ship's crew in the prologue): C_IsUnlootable(npc), asked by its hooks on the engine's plundering
        /// (oCNpc::DropUnconscious, oCNpc::OpenDeadNpc) - they don't run here. Games without it: everybody can be
        /// robbed.
        /// </summary>
        public bool IsUnlootable(NpcContainer npc)
        {
            var vm = _gameStateService.GothicVm;
            if (npc?.Instance == null ||
                !vm.HasSignature(DaedalusConst.CIsUnlootable, typeof(int), typeof(NpcInstance)))
                return false;

            try
            {
                if (vm.Call<int, NpcInstance>(DaedalusConst.CIsUnlootable, npc.Instance) == 0)
                    return false;
            }
            catch (System.Exception e)
            {
                Logger.LogWarningOnce("NpcInventory.IsUnlootable", $"[NpcInventoryService] " +
                    $"{DaedalusConst.CIsUnlootable} failed: {e.Message} - looting allowed (logged once).", LogCat.Npc);
                return false;
            }

            Logger.Log($"[NpcInventoryService] {npc.Instance.GetName(NpcNameSlot.Slot0)} can't be looted " +
                       $"({DaedalusConst.CIsUnlootable})", LogCat.Npc);
            return true;
        }


        public void ExtEquipItem(NpcInstance npc, int itemId)
        {
            var itemData = _vmCacheService.TryGetItemData(itemId);

            // "gibt dem Nsc direkt das angegebene Item an den Guertel"
            // (externals.d) - the engine gives the item too. Orc shamans equip their staff without CreateInvItem,
            // Mroczne Tajemnice's Rockefeller his warhammer: equipped, but not in the inventory.
            if (itemData != null && ExtNpcHasItems(npc, itemId) <= 0)
            {
                ExtCreateInvItems(npc, itemId, 1);
                Logger.Log($"[Equip] {npc.GetName(NpcNameSlot.Slot0)} got '{itemData.Name}' from EquipItem " +
                           "(not in the inventory)", LogCat.Npc);
            }

            // The engine applies protection[] + on_equip for script equips too (OpenGothic: Inventory::setSlot ->
            // applyArmor). Without it, every NPC's armor (and the hero's starting armor) protected nothing.
            // A mod's EquipItem with a symbol that's no item: nothing to equip (a null entry broke every view).
            if (itemData == null)
            {
                Logger.LogWarning($"[Equip] {npc.GetName(NpcNameSlot.Slot0)}: EquipItem symbol {itemId} is no item",
                    LogCat.Npc);
                return;
            }

            _equipDomain.EquipItemWithEffects(npc, itemData, deferItemFunctions: true);
        }

        /// <inheritdoc cref="EquipDomain.EquipItemWithEffects"/>
        public void EquipItemWithEffects(NpcInstance npc, ItemInstance item, bool deferItemFunctions = false)
        {
            _equipDomain.EquipItemWithEffects(npc, item, deferItemFunctions);
        }

        /// <inheritdoc cref="EquipDomain.UnequipItemWithEffects"/>
        public bool UnequipItemWithEffects(NpcInstance npc, ItemInstance item, bool deferItemFunctions = false,
            bool updateArmorVisual = true)
        {
            return _equipDomain.UnequipItemWithEffects(npc, item, deferItemFunctions, updateArmorVisual);
        }

        /// <summary>
        /// AI_EquipArmor: equips an armor the NPC carries (engine: nothing happens without it in the inventory).
        /// </summary>
        public void EquipArmorFromInventory(NpcInstance npc, ItemInstance armor)
        {
            if (armor == null)
                return;

            if (ExtNpcHasItems(npc, armor.Index) <= 0)
            {
                Logger.LogWarning($"[ArmorVisual] {npc.GetName(NpcNameSlot.Slot0)} doesn't carry '{armor.Name}' - " +
                                  "AI_EquipArmor ignored like in the engine.", LogCat.Npc);
                return;
            }

            if (npc.GetUserData().Props.EquippedItems.Any(i => i.Index == armor.Index))
                return;

            _equipDomain.EquipItemWithEffects(npc, armor);
        }

        /// <summary>
        /// AI_UnequipArmor: takes the armor off (it stays in the inventory), the NPC shows its naked body.
        /// </summary>
        public void UnequipArmor(NpcInstance npc)
        {
            var armor = npc.GetUserData().Props.EquippedItems.FirstOrDefault(i => i.IsTorsoArmor());
            if (armor != null)
                _equipDomain.UnequipItemWithEffects(npc, armor);
        }

        /// <summary>
        /// AI_EquipBestArmor: the carried armor with the highest total protection.
        /// </summary>
        public void EquipBestArmor(NpcInstance npc)
        {
            ItemInstance best = null;
            var bestProtection = int.MinValue;
            foreach (var content in GetAllInventoryItems(npc))
            {
                var item = _vmCacheService.TryGetItemData(content.Name);
                if (!item.IsTorsoArmor())
                    continue;

                var protection = 0;
                for (var i = 0; i < 8; i++)
                    protection += item.GetProtection((DamageType)i);

                if (protection > bestProtection)
                {
                    best = item;
                    bestProtection = protection;
                }
            }

            EquipArmorFromInventory(npc, best);
        }

        /// <summary>
        /// Like the engine (oCNpc::RemoveFromInv, OpenGothic Inventory::delItem): a script taking the last piece of an
        /// equipped item takes it off first. G2's Greg gets the hero's farmer clothes (B_GiveInvItems): the hero's
        /// protection and the item's on_unequip go, and the hero's body shows the naked body again.
        /// Only for script removals (Npc_RemoveInvItem(s)): a VR weapon held in a hand or holster is out of the
        /// backpack but still equipped.
        /// </summary>
        public void UnequipIfLastOneRemoved(NpcInstance npc, int itemIndex)
        {
            var container = npc?.GetUserData();
            var item = _vmCacheService.TryGetItemData(itemIndex);
            if (container?.Props == null || item == null || ExtNpcHasItems(npc, itemIndex) > 0 ||
                container.Props.EquippedItems.All(i => i?.Index != item.Index))
                return;

            Logger.Log($"[Equip] {npc.GetName(NpcNameSlot.Slot0)}: a script took the last '{item.Name}' - taking it " +
                       "off like the engine.", LogCat.Npc);

            // Externals run inside a script: on_unequip runs next frame, like the script equips (ExtEquipItem).
            if (item.StaysEquippedOutsideBackpack())
                _equipDomain.RemoveEquippedWeapon(container, item, withEffects: true);
            else
                _equipDomain.UnequipItemWithEffects(npc, item, deferItemFunctions: true);
        }

        /// <inheritdoc cref="EquipDomain.RemoveEquippedWeapon"/>
        public void RemoveEquippedWeapon(NpcContainer npc, string itemInstanceName)
        {
            _equipDomain.RemoveEquippedWeapon(npc, _vmCacheService.TryGetItemData(itemInstanceName));
        }

        public bool IsEquipped(NpcInstance npc, string itemInstanceName)
        {
            var item = _vmCacheService.TryGetItemData(itemInstanceName);
            return item != null && npc.GetUserData().Props.EquippedItems.Any(i => i.Index == item.Index);
        }

        /// <summary>
        /// The NPC gets new items (a script, a pickup, loot, a purchase). For the hero, like the engine's
        /// oCNpcInventory::Insert: HeroItemsReceived - a mod's scripts hook it (B_OnItemTaken).
        /// </summary>
        public void ExtCreateInvItems(NpcInstance npc, int itemIndex, int amount)
        {
            if (AddInvItems(npc, itemIndex, amount) && amount > 0 && npc.IsHero(_gameStateService.GothicVm))
                GlobalEventDispatcher.HeroItemsReceived.Invoke(itemIndex, amount);
        }

        /// <summary>
        /// The NPC's own items go back into his inventory - the VR hero puts back what he took out (backpack, holster,
        /// a hand), a trade's offer returns: no new items, HeroItemsReceived isn't raised.
        /// </summary>
        public void PutBackInvItems(NpcInstance npc, int itemIndex, int amount)
        {
            AddInvItems(npc, itemIndex, amount);
        }

        /// <returns>False if nothing was added (no NPC, no item).</returns>
        private bool AddInvItems(NpcInstance npc, int itemIndex, int amount)
        {
            // FIXME - Does it make sense? It would mean we never add an item if we loaded a SaveGame...
            // We also initialize NPCs inside Daedalus when we load a save game. It's needed as some data isn't stored
            // on save games.
            // But e.g., inventory items will be skipped as they are stored inside save game VOBs.
            // if (!_saveGameService.IsWorldEnteredFirstTime)
            //     return;

            if (npc.GetUserData() == null)
            {
                Logger.LogError($"NPC is not set for {nameof(ExtCreateInvItems)}. Is it an error on Daedalus or our " +
                                "end?", LogCat.Npc);
                return false;
            }

            var itemInstance = _gameStateService.GothicVm.GetSymbolByIndex(itemIndex)!;
            var vob = npc.GetUserData()!.Vob;

            // No item (G2's ItemHoshi: ITWR_ADDON_LPBOOK is a prototype) -
            // skipped like the engine. The exception stopped the NPC's creation.
            var itemData = _vmCacheService.TryGetItemData(itemIndex);
            if (itemData == null)
            {
                Logger.LogWarning($"[CreateInvItems] {npc.GetName(NpcNameSlot.Slot0)}: '{itemInstance?.Name}' is no " +
                                  "item - skipped.", LogCat.Npc);
                return false;
            }

            var mainFlag = (VmGothicEnums.ItemFlags)itemData.MainFlag;
            var inventoryCat = mainFlag.ToInventoryCategory();
            
            var items = vob.GetPacked((int)inventoryCat).UnpackItems();
            var itemFound = false;
            
            for (var i = 0; i < items.Count; i++)
            {
                if (items[i].Name == itemInstance.Name)
                {
                    items[i].Amount += amount;
                    itemFound = true;
                    break;
                }
            }

            if (!itemFound)
                items.Add(new ContentItem(itemInstance.Name, amount));

            vob.SetPacked((int)inventoryCat, items.PackItems());
            RaiseHeroItemsChanged(npc, itemIndex);
            return true;
        }

        public void ExtRemoveInvItems(NpcInstance npc, int itemIndex, int amount)
        {
            if (npc.GetUserData() == null)
            {
                Logger.LogError($"NPC is not set for {nameof(ExtRemoveInvItems)}. Is it an error on Daedalus or our " +
                                "end?", LogCat.Npc);
                return;
            }

            var itemInstance = _gameStateService.GothicVm.GetSymbolByIndex(itemIndex)!;
            var vob = npc.GetUserData()!.Vob;

            var itemData = _vmCacheService.TryGetItemData(itemIndex);
            if (itemData == null)
            {
                Logger.LogWarning($"[RemoveInvItems] {npc.GetName(NpcNameSlot.Slot0)}: '{itemInstance?.Name}' is no " +
                                  "item - skipped.", LogCat.Npc);
                return;
            }

            var mainFlag = (VmGothicEnums.ItemFlags)itemData.MainFlag;
            var inventoryCat = mainFlag.ToInventoryCategory();
            
            var items = vob.GetPacked((int)inventoryCat).UnpackItems();
            var itemFound = false;
            
            for (var i = 0; i < items.Count; i++)
            {
                if (items[i].Name == itemInstance.Name)
                {
                    var newAmount = items[i].Amount - amount;
                    
                    if (newAmount <= 0)
                        items.RemoveAt(i);
                    else
                        items[i].Amount -= amount;
    
                    itemFound = true;
                    break;
                }
            }

            if (!itemFound)
                return;

            vob.SetPacked((int)inventoryCat, items.PackItems());
            RaiseHeroItemsChanged(npc, itemIndex);
        }

        /// <summary>
        /// Hero only: an NPC carrying the same item doesn't count for him.
        /// </summary>
        private void RaiseHeroItemsChanged(NpcInstance npc, int itemIndex)
        {
            if (npc.IsHero(_gameStateService.GothicVm))
                GlobalEventDispatcher.HeroItemsChanged.Invoke(itemIndex);
        }

        public List<ContentItem> GetInventoryItems(NpcInstance npc, VmGothicEnums.InvCats category)
        {
            var npcVob = npc.GetUserData()!.Vob;
            return npcVob.GetPacked((int)category).UnpackItems();
        }

        /// <summary>
        /// Returns all items across every category. Each InvCats slot only exists in ZenKit if
        /// SetPacked was previously called for it — accessing a missing slot throws from native code.
        /// This method silently skips slots that were never initialized.
        /// </summary>
        public List<ContentItem> GetAllInventoryItems(NpcInstance npc)
        {
            var items = new List<ContentItem>();
            foreach (VmGothicEnums.InvCats cat in System.Enum.GetValues(typeof(VmGothicEnums.InvCats)))
            {
                if (cat == VmGothicEnums.InvCats.InvCatMax)
                    continue;
                try
                {
                    items.AddRange(GetInventoryItems(npc, cat));
                }
                catch
                {
                    // Slot was never initialized for this NPC — expected when a category has no items
                }
            }
            return items;
        }

        /// <summary>
        /// Npc_GetInvItem: the item if the NPC carries it - it also becomes the scripts' 'item' (G2: the Holy Hammer).
        /// </summary>
        public ItemInstance ExtNpcGetInvItem(NpcInstance npc, int itemId)
        {
            if (npc == null || itemId <= 0)
                return null;

            // ExtNpcHasItems needs the symbol's name.
            if (_gameStateService.GothicVm.GetSymbolByIndex(itemId) == null)
            {
                Logger.LogWarning($"Npc_GetInvItem: no symbol with index {itemId}.", LogCat.Npc);
                return null;
            }

            if (ExtNpcHasItems(npc, itemId) <= 0)
                return null;

            var item = _vmCacheService.TryGetItemData(itemId);
            if (item != null)
                _gameStateService.GothicVm.GlobalItem = item;
            return item;
        }

        public int ExtNpcHasItems(NpcInstance npc, int itemId)
        {
            var symbol = _gameStateService.GothicVm.GetSymbolByIndex(itemId);
            if (symbol == null)
            {
                Logger.LogWarning($"[NpcHasItems] {npc?.GetName(NpcNameSlot.Slot0)}: no symbol with index {itemId}.",
                    LogCat.Npc);
                return 0;
            }

            var itemInstanceName = symbol.Name;

            foreach (InvCats cat in System.Enum.GetValues(typeof(InvCats)))
            {
                if (cat == InvCats.InvCatMax)
                    continue;
                try
                {
                    foreach (var item in GetInventoryItems(npc, cat))
                    {
                        if (string.Equals(item.Name, itemInstanceName, System.StringComparison.OrdinalIgnoreCase))
                            return item.Amount;
                    }
                }
                catch
                {
                    // Category slot was never initialized for this NPC
                }
            }

            return 0;
        }
        
        public void ExtAiEquipBestMeleeWeapon(NpcInstance npc)
        {
            var container = npc.GetUserData();
            if (container == null)
                return;

            // Find already-equipped melee weapon, or pick the best from inventory.
            var equipped = container.Props.EquippedItems
                .FirstOrDefault(i => i.MainFlag == (int)ItemFlags.ItemKatNf);

            if (equipped == null)
            {
                List<ContentItem> weaponItems;
                try { weaponItems = GetInventoryItems(npc, InvCats.InvWeapon); }
                // No weapon slot - he never had a weapon (see GetAllInventoryItems), nothing to log.
                catch { return; }

                var bestDamage = -1;
                foreach (var contentItem in weaponItems)
                {
                    var symbol = _gameStateService.GothicVm.GetSymbolByName(contentItem.Name);
                    if (symbol == null) continue;
                    var itemData = _vmCacheService.TryGetItemData(symbol.Index);
                    if (itemData == null || itemData.MainFlag != (int)ItemFlags.ItemKatNf) continue;
                    if (itemData.DamageTotal > bestDamage)
                    {
                        bestDamage = itemData.DamageTotal;
                        equipped = itemData;
                    }
                }

                if (equipped == null)
                {
                    Logger.LogWarning($"[AI_EquipBestMeleeWeapon] {npc.GetName(NpcNameSlot.Slot0)}: no melee weapon " +
                                      "in inventory", LogCat.Npc);
                    return;
                }

                container.AddEquippedItem(equipped);
                Logger.Log($"[AI_EquipBestMeleeWeapon] {npc.GetName(NpcNameSlot.Slot0)}: equipped '{equipped.Name}' " +
                           $"dmg={bestDamage}", LogCat.Npc);
            }

            // Check if the weapon mesh GO exists in the stow slot or the hand slot.
            // The mesh can be lost after combat cycles; if missing, respawn it.
            var stowSlotName = equipped.GetHolsterSlotName();

            var stowGo = container.Go.FindChildRecursively(stowSlotName);
            var handGo = container.Go.FindChildRecursively(Constants.SlotRightHand);

            var meshExists = (stowGo != null && stowGo.transform.childCount > 0) ||
                             (handGo != null && handGo.transform.childCount > 0);

            if (!meshExists)
            {
                Logger.Log($"[AI_EquipBestMeleeWeapon] {npc.GetName(NpcNameSlot.Slot0)}: mesh missing — respawning " +
                           $"'{equipped.Name}'", LogCat.Npc);
                _meshService.CreateNpcWeapon(container.Go, equipped, (ItemFlags)equipped.MainFlag,
                    (ItemFlags)equipped.Flags);
            }
        }

        public void ExtAiEquipBestRangedWeapon(NpcInstance npc)
        {
            var container = npc.GetUserData();
            if (container == null)
                return;

            var equipped = container.Props.EquippedItems
                .FirstOrDefault(i => i.MainFlag == (int)ItemFlags.ItemKatFf);

            if (equipped == null)
            {
                List<ContentItem> weaponItems;
                try { weaponItems = GetInventoryItems(npc, InvCats.InvWeapon); }
                // No weapon slot - he never had a weapon (see GetAllInventoryItems), nothing to log.
                catch { return; }

                foreach (var contentItem in weaponItems)
                {
                    var symbol = _gameStateService.GothicVm.GetSymbolByName(contentItem.Name);
                    if (symbol == null) continue;
                    var itemData = _vmCacheService.TryGetItemData(symbol.Index);
                    if (itemData == null || itemData.MainFlag != (int)ItemFlags.ItemKatFf) continue;
                    equipped = itemData;
                    break; // first ranged weapon found is good enough (no damage comparison for ranged)
                }

                if (equipped == null)
                {
                    Logger.LogWarning($"[AI_EquipBestRangedWeapon] {npc.GetName(NpcNameSlot.Slot0)}: no ranged " +
                                      "weapon in inventory", LogCat.Npc);
                    return;
                }

                container.AddEquippedItem(equipped);
                Logger.Log($"[AI_EquipBestRangedWeapon] {npc.GetName(NpcNameSlot.Slot0)}: equipped '{equipped.Name}'",
                    LogCat.Npc);
            }

            // Ensure weapon mesh exists in the bow/crossbow stow slot.
            var stowSlotName = equipped.GetHolsterSlotName();
            var stowGo = container.Go.FindChildRecursively(stowSlotName);
            var handGo = container.Go.FindChildRecursively(Constants.SlotLeftHand);

            var meshExists = (stowGo != null && stowGo.transform.childCount > 0) ||
                             (handGo != null && handGo.transform.childCount > 0);

            if (!meshExists)
            {
                Logger.Log($"[AI_EquipBestRangedWeapon] {npc.GetName(NpcNameSlot.Slot0)}: mesh missing — respawning " +
                           $"'{equipped.Name}'", LogCat.Npc);
                _meshService.CreateNpcWeapon(container.Go, equipped, (ItemFlags)equipped.MainFlag,
                    (ItemFlags)equipped.Flags);
            }
        }

        /// <summary>
        /// Npc_ClearInventory like the engine (OpenGothic Inventory::clear): everything goes except the items worn or
        /// held (equipped) and mission items. Found comparing with BoroBongo's branch.
        /// </summary>
        public void ExtNpcClearInventory(NpcInstance npc)
        {
            var container = npc?.GetUserData();
            if (container?.Vob == null)
                return;

            foreach (var item in GetAllInventoryItems(npc))
            {
                var itemData = _vmCacheService.TryGetItemData(item.Name);
                if (itemData == null || ((ItemFlags)itemData.Flags).HasFlag(ItemFlags.ItemMission) ||
                    container.Props.EquippedItems.Any(equipped => equipped?.Index == itemData.Index))
                    continue;

                ExtRemoveInvItems(npc, itemData.Index, item.Amount);
            }
        }

        /// <summary>
        /// The NPC takes off its melee and ranged weapons (into the inventory) - their meshes leave the belt and back
        /// too, a drawn one the hand (found on BoroBongo's branch).
        /// </summary>
        public void ExtAiUnequipWeapons(NpcInstance npc)
        {
            var container = npc?.GetUserData();
            if (container?.Props == null)
                return;

            container.RemoveEquippedItems(i => i.MainFlag is (int)ItemFlags.ItemKatNf or (int)ItemFlags.ItemKatFf);

            // Like after AI_RemoveWeapon, a drawn weapon is gone and follow-up animations are weaponless. Fists stay.
            var weaponState = (WeaponState)container.Vob.FightMode;
            var isWeaponDrawn = weaponState is WeaponState.W1H or WeaponState.W2H or WeaponState.Bow or
                WeaponState.CBow;
            if (isWeaponDrawn)
                container.Vob.FightMode = (int)WeaponState.NoWeapon;
            if (container.Go == null)
                return;

            _armorMeshBuilder.DestroyAllWeaponMeshes(container,
                isWeaponDrawn ? DrawWeapon.GetHandSlotName(weaponState) : null);
        }

        /// <summary>
        /// Npc_GetInvItemBySlot: the amount of the slot-th item (1 based) of the inventory category - it also becomes
        /// the scripts' 'item'. Like the engine (OpenGothic Inventory::findByFlags): our packed inventory is stored per
        /// the same INV_* category. B_Plunder (G1) looks for ore in INV_MISC - before, NPCs who knocked out the hero
        /// said "not even ore" with 1000 in the backpack. Not found there: the equipped weapon/armor.
        /// </summary>
        public int ExtNpcGetInvItemBySlot(NpcInstance npc, int invType, int slot)
        {
            if (TryGetInvItemBySlot(npc, invType, slot, out var item, out var amount))
            {
                _gameStateService.GothicVm.GlobalItem = item;
                return amount;
            }

            var equipped = GetEquippedItemBySlot(npc?.GetUserData()?.Props?.EquippedItems, invType, slot);
            _gameStateService.GothicVm.GlobalItem = equipped;
            return equipped != null ? 1 : 0;
        }

        private bool TryGetInvItemBySlot(NpcInstance npc, int invType, int slot, out ItemInstance item, out int amount)
        {
            item = null;
            amount = 0;
            if (npc?.GetUserData() == null || slot < 1 || invType < (int)InvCats.InvWeapon ||
                invType >= (int)InvCats.InvCatMax)
                return false;

            List<ContentItem> items;
            try
            {
                items = GetInventoryItems(npc, (InvCats)invType);
            }
            catch
            {
                // Category slot was never initialized for this NPC - nothing in it.
                return false;
            }

            var found = 0;
            foreach (var contentItem in items)
            {
                if (contentItem.Amount <= 0)
                    continue;
                if (++found < slot)
                    continue;

                item = _vmCacheService.TryGetItemData(contentItem.Name);
                amount = contentItem.Amount;
                return item != null;
            }

            return false;
        }

        private static ItemInstance GetEquippedItemBySlot(IReadOnlyList<ItemInstance> equippedItems, int invType,
            int slot)
        {
            if (equippedItems == null)
                return null;

            ItemFlags? mainFlag = (InvCats)invType switch
            {
                InvCats.InvWeapon when slot == 1 => ItemFlags.ItemKatNf,
                InvCats.InvWeapon when slot == 2 => ItemFlags.ItemKatFf,
                InvCats.InvArmor when slot == 1 => ItemFlags.ItemKatArmor,
                _ => null
            };
            return mainFlag == null ? null : equippedItems.FirstOrDefault(i => i.MainFlag == (int)mainFlag);
        }
    }
}
