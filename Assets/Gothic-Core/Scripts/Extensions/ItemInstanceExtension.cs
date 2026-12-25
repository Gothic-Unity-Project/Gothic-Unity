using System;
using System.Collections.Generic;
using System.Linq;
using Gothic.Core.Const;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vob;
using JetBrains.Annotations;
using ZenKit.Daedalus;
using static Gothic.Core.Models.Vm.VmGothicEnums;

namespace Gothic.Core.Extensions
{
    /// <summary>
    /// Item rules of the engine (equip slots), based on C_ITEM's flags and wear fields.
    /// </summary>
    public static class ItemInstanceExtension
    {
        // C_ITEM.wear: WEAR_TORSO = 1, WEAR_HEAD = 2
        private const int _wearHead = 2;

        // NpcAttribute's count - a condition on anything else is no requirement.
        private const int _attributeCount = 8;

        private static readonly ItemConditionSlot[] _conditionSlots =
            (ItemConditionSlot[])Enum.GetValues(typeof(ItemConditionSlot));

        /// <summary>
        /// C_ITEM.cond_atr[]/cond_value[]: the attributes the item needs and how much of each (weapons: strength or
        /// dexterity). Empty slots are left out.
        /// </summary>
        public static IEnumerable<(NpcAttribute Attribute, int Value)> GetRequirements(this ItemInstance item)
        {
            foreach (var slot in _conditionSlots)
            {
                var attribute = item.GetCondAtr(slot);
                var value = item.GetCondValue(slot);
                if (value > 0 && attribute >= 0 && attribute < _attributeCount)
                    yield return ((NpcAttribute)attribute, value);
            }
        }

        /// <summary>
        /// How far the NPC meets the item's requirements (GetRequirements), 0..1: the lowest current / required value
        /// over them, 1 when all are met or there is none. The one rule for "met": the damage cap
        /// (MeleeDamageDomain.IsWeaponRequirementMet, share >= 1 over all) and the VR weapon weight (strength and
        /// dexterity only) both use it. filter: the attributes that count, null for all - the others count as met.
        /// attribute, requiredValue: the requirement with the lowest share, requiredValue 0 if none counted.
        /// </summary>
        public static float GetRequirementShare(this ItemInstance item, NpcContainer npc,
            Func<NpcAttribute, bool> filter, out NpcAttribute attribute, out int requiredValue)
        {
            attribute = NpcAttribute.Strength;
            requiredValue = 0;
            var share = 1f;
            foreach (var (requiredAttribute, value) in item.GetRequirements())
            {
                if (filter != null && !filter(requiredAttribute))
                    continue;

                var attributeShare = GetAttributeShare(npc.Vob.GetAttribute((int)requiredAttribute), value);
                if (requiredValue > 0 && attributeShare >= share)
                    continue;

                share = attributeShare;
                attribute = requiredAttribute;
                requiredValue = value;
            }
            return share;
        }

        /// <summary>
        /// How much of a required value the NPC has, 0..1 (1: met, more doesn't count). No ZenKit types: tests use it
        /// without ZenKit.
        /// </summary>
        public static float GetAttributeShare(int current, int required)
        {
            if (required <= 0 || current >= required)
                return 1f;

            return Math.Max(0, current) / (float)required;
        }

        /// <summary>
        /// How much of the attribute the item needs, 0 if it doesn't ask for it.
        /// </summary>
        public static int GetRequirement(this ItemInstance item, NpcAttribute attribute)
        {
            foreach (var (requiredAttribute, value) in item.GetRequirements())
            {
                if (requiredAttribute == attribute)
                    return value;
            }
            return 0;
        }

        /// <summary>
        /// A melee weapon (ITEM_KAT_NF: swords, axes, clubs) - what can be swung, blocked with and stabbed. The one
        /// definition of "melee weapon"; never derive it from the mesh name.
        /// </summary>
        public static bool IsMeleeWeapon(this ItemInstance item)
        {
            return item != null && ((ItemFlags)item.MainFlag & ItemFlags.ItemKatNf) != 0;
        }

        /// <summary>
        /// A ranged weapon (ITEM_KAT_FF: bows and crossbows).
        /// </summary>
        public static bool IsRangedWeapon(this ItemInstance item)
        {
            return item != null && ((ItemFlags)item.MainFlag & ItemFlags.ItemKatFf) != 0;
        }

        /// <summary>
        /// A two-handed weapon (ITEM_2HD_SWD or ITEM_2HD_AXE, other flags may be set too - temple guards' swords):
        /// carried on the back, drawn as W2H, swung with the 2H talent and animations.
        /// </summary>
        public static bool IsTwoHanded(this ItemInstance item)
        {
            return item != null && IsTwoHanded((ItemFlags)item.Flags);
        }

        /// <summary>
        /// IsTwoHanded by C_ITEM.flags alone.
        /// </summary>
        public static bool IsTwoHanded(ItemFlags flags)
        {
            return (flags & (ItemFlags.Item2HdSwd | ItemFlags.Item2HdAxe)) != 0;
        }

        /// <summary>
        /// A crossbow (ITEM_CROSSBOW) - a ranged weapon that isn't one is a bow.
        /// </summary>
        public static bool IsCrossbow(this ItemInstance item)
        {
            return item != null && IsCrossbow((ItemFlags)item.Flags);
        }

        /// <summary>
        /// IsCrossbow by C_ITEM.flags alone.
        /// </summary>
        public static bool IsCrossbow(ItemFlags flags)
        {
            return (flags & ItemFlags.ItemCrossbow) != 0;
        }

        /// <summary>
        /// The body slot where a weapon that isn't drawn is carried - NPCs and the VR hero body alike: a one-handed
        /// melee weapon at the belt (ZS_SWORD), a two-handed one on the back (ZS_LONGSWORD), a bow (ZS_BOW) or
        /// crossbow (ZS_CROSSBOW) on the back. Null for an item that is no melee or ranged weapon.
        /// </summary>
        public static string GetHolsterSlotName(this ItemInstance item)
        {
            return item == null ? null : GetHolsterSlotName((ItemFlags)item.MainFlag, (ItemFlags)item.Flags);
        }

        /// <summary>
        /// GetHolsterSlotName by C_ITEM.mainflag and flags. Any 2H flag, like AiDrawWeapon: a two-hander with any
        /// other flag (temple guards' swords) hung at the belt and drawing it looked for it on the back - the guards
        /// attacked empty-handed.
        /// </summary>
        public static string GetHolsterSlotName(ItemFlags mainFlag, ItemFlags flags)
        {
            return mainFlag switch
            {
                ItemFlags.ItemKatNf => IsTwoHanded(flags) ? Constants.SlotLongsword : Constants.SlotSword,
                ItemFlags.ItemKatFf => IsCrossbow(flags) ? Constants.SlotCrossbow : Constants.SlotBow,
                _ => null
            };
        }

        /// <summary>
        /// Bow (ITEM_KAT_FF without ITEM_CROSSBOW), CBow (ITEM_CROSSBOW) or NoWeapon (no ranged weapon): the ranged
        /// part of GetWeaponState, for callers that only care about bows and crossbows (colliders, the VR hero's
        /// ranged components).
        /// </summary>
        public static WeaponState GetRangedWeaponState(this ItemInstance item)
        {
            return item == null ? WeaponState.NoWeapon : GetRangedWeaponState(item.MainFlag, item.Flags);
        }

        /// <summary>
        /// IsTwoHanded from C_ITEM.flags, for callers that only have the flags.
        /// </summary>
        public static bool HasTwoHandedFlags(int flags)
        {
            return IsTwoHanded((ItemFlags)flags);
        }

        /// <summary>
        /// The one place that decides the fight mode an item is drawn in: W1H, W2H (IsTwoHanded), Bow, CBow -
        /// NoWeapon for anything else. A ranged flag wins over a melee one.
        /// </summary>
        public static WeaponState GetWeaponState(this ItemInstance item)
        {
            return item == null ? WeaponState.NoWeapon : GetWeaponState(item.MainFlag, item.Flags);
        }

        /// <summary>
        /// GetWeaponState from C_ITEM.mainflag and C_ITEM.flags.
        /// </summary>
        public static WeaponState GetWeaponState(int mainFlag, int flags)
        {
            var ranged = GetRangedWeaponState(mainFlag, flags);
            if (ranged != WeaponState.NoWeapon)
                return ranged;
            if (((ItemFlags)mainFlag & ItemFlags.ItemKatNf) == 0)
                return WeaponState.NoWeapon;
            return HasTwoHandedFlags(flags) ? WeaponState.W2H : WeaponState.W1H;
        }

        private static WeaponState GetRangedWeaponState(int mainFlag, int flags)
        {
            if (((ItemFlags)mainFlag & ItemFlags.ItemKatFf) == 0)
                return WeaponState.NoWeapon;
            return ((ItemFlags)flags & ItemFlags.ItemCrossbow) != 0 ? WeaponState.CBow : WeaponState.Bow;
        }

        /// <summary>
        /// Bows and crossbows get colliders fitted to their parts, melee weapons (IsMeleeWeapon) too while
        /// pre-caching, everything else (arrows and bolts too) sliced ones. A ranged flag wins over a melee one.
        /// </summary>
        public static ItemColliderKind GetColliderKind(this ItemInstance item)
        {
            return item.GetRangedWeaponState() switch
            {
                WeaponState.Bow => ItemColliderKind.Bow,
                WeaponState.CBow => ItemColliderKind.Crossbow,
                _ => item.IsMeleeWeapon() ? ItemColliderKind.Melee : ItemColliderKind.Default
            };
        }

        /// <summary>
        /// The melee weapon among an NPC's equipped items (Npc_GetEquippedMeleeWeapon): the first melee weapon
        /// (IsMeleeWeapon) without a ranged flag - a ranged flag wins (GetColliderKind). The one rule for NPCs' fights,
        /// the scripts and the VR hero body. Null if none.
        /// </summary>
        public static ItemInstance GetEquippedMeleeWeapon(this IReadOnlyList<ItemInstance> equippedItems)
        {
            if (equippedItems == null)
                return null;

            for (var i = 0; i < equippedItems.Count; i++)
            {
                var item = equippedItems[i];
                if (item.IsMeleeWeapon() && !item.IsRangedWeapon())
                    return item;
            }
            return null;
        }

        /// <summary>
        /// The bow or crossbow among an NPC's equipped items (Npc_GetEquippedRangedWeapon): the first ranged weapon
        /// (IsRangedWeapon). Null if none.
        /// </summary>
        public static ItemInstance GetEquippedRangedWeapon(this IReadOnlyList<ItemInstance> equippedItems)
        {
            if (equippedItems == null)
                return null;

            for (var i = 0; i < equippedItems.Count; i++)
            {
                if (equippedItems[i].IsRangedWeapon())
                    return equippedItems[i];
            }
            return null;
        }

        public static bool IsArmor(this ItemInstance item)
        {
            return item != null && ((ItemFlags)item.MainFlag & ItemFlags.ItemKatArmor) != 0;
        }

        /// <summary>
        /// C_ITEM.wear = WEAR_HEAD (2): a helmet - its own slot next to the body armor (WEAR_TORSO = 1), e.g. MT's
        /// HELM, PALHELM. The original engine attaches its visual to the head instead of swapping the body.
        /// </summary>
        public static bool IsHelmet(this ItemInstance item)
        {
            return item.IsArmor() && (item.Wear & _wearHead) != 0;
        }

        public static bool IsTorsoArmor(this ItemInstance item)
        {
            return item.IsArmor() && (item.Wear & _wearHead) == 0;
        }

        /// <summary>
        /// The body mesh an NPC wears with this armor - the one rule for an NPC spawned with it (Mdl_SetVisualBody)
        /// and one equipping it later (EquipDomain): its visual_change, else the body itself. A helmet or hood given as
        /// the armor, or one without visual_change, keeps the body (Dolina Zombie's executioner zombies never
        /// appeared). Null armor: the body.
        /// </summary>
        public static string GetBodyMdm([CanBeNull] this ItemInstance armor, string body)
        {
            return armor == null || armor.IsHelmet() || string.IsNullOrEmpty(armor.VisualChange)
                ? body
                : armor.VisualChange;
        }

        /// <summary>
        /// Items with a body slot: one armor, one amulet, one belt, two rings.
        /// </summary>
        public static bool IsWearable(this ItemInstance item)
        {
            return item != null &&
                   (((ItemFlags)item.MainFlag & ItemFlags.ItemKatArmor) != 0 ||
                    ((ItemFlags)item.Flags & (ItemFlags.ItemAmulet | ItemFlags.ItemRing | ItemFlags.ItemBelt)) != 0);
        }

        /// <summary>
        /// Weapons (ITEM_KAT_NF, ITEM_KAT_FF) stay equipped outside the backpack, like Gothic: they come off when
        /// dropped, not when taken into a hand or holster. Everything else comes off with the last one leaving the
        /// inventory.
        /// </summary>
        public static bool StaysEquippedOutsideBackpack(this ItemInstance item)
        {
            return item.IsMeleeWeapon() || item.IsRangedWeapon();
        }

        /// <summary>
        /// The equipped items that have to leave their slot before this item can be equipped.
        /// </summary>
        public static IEnumerable<ItemInstance> GetEquipConflicts(this ItemInstance item,
            IEnumerable<ItemInstance> equippedItems)
        {
            // Helmets (WEAR_HEAD) and body armor (WEAR_TORSO) are separate slots.
            if (((ItemFlags)item.MainFlag & ItemFlags.ItemKatArmor) != 0)
                return equippedItems.Where(i => i.IsArmor() && i.IsHelmet() == item.IsHelmet());

            if (((ItemFlags)item.Flags & ItemFlags.ItemAmulet) != 0)
                return equippedItems.Where(i => ((ItemFlags)i.Flags & ItemFlags.ItemAmulet) != 0);

            if (((ItemFlags)item.Flags & ItemFlags.ItemBelt) != 0)
                return equippedItems.Where(i => ((ItemFlags)i.Flags & ItemFlags.ItemBelt) != 0);

            // One melee weapon and one bow/crossbow (Gothic's slots) - several stayed equipped (the backpack showed [E]
            // on each in turn).
            if (((ItemFlags)item.MainFlag & ItemFlags.ItemKatNf) != 0)
                return equippedItems.Where(i => ((ItemFlags)i.MainFlag & ItemFlags.ItemKatNf) != 0);
            if (((ItemFlags)item.MainFlag & ItemFlags.ItemKatFf) != 0)
                return equippedItems.Where(i => ((ItemFlags)i.MainFlag & ItemFlags.ItemKatFf) != 0);

            if (((ItemFlags)item.Flags & ItemFlags.ItemRing) != 0)
            {
                // Two ring slots: free the oldest one only when both are taken.
                var rings = equippedItems.Where(i => ((ItemFlags)i.Flags & ItemFlags.ItemRing) != 0).ToList();
                return rings.Count >= 2 ? rings.Take(1) : Enumerable.Empty<ItemInstance>();
            }

            return Enumerable.Empty<ItemInstance>();
        }

        /// <summary>
        /// Runes are all called "Runa"/"Rune" - the spell is their description, like in the backpack.
        /// </summary>
        public static string GetSpellName(this ItemInstance item)
        {
            return string.IsNullOrEmpty(item?.Description) ? item?.Name : item.Description;
        }
    }
}
