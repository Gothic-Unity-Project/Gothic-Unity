using Gothic.Core.Const;
using Gothic.Core.Extensions;
using NUnit.Framework;
using static Gothic.Core.Models.Vm.VmGothicEnums;

namespace Gothic.Tests.EditMode.Vobs
{
    /// <summary>
    /// Where a weapon that isn't drawn is carried (ItemInstanceExtension.GetHolsterSlotName) - NPCs and the VR hero
    /// body alike: 1H at the belt, 2H, bow and crossbow on the back.
    /// </summary>
    public class WeaponHolsterSlotTest
    {
        [Test]
        public void OneHandedSword_Belt()
        {
            Assert.AreEqual(Constants.SlotSword,
                ItemInstanceExtension.GetHolsterSlotName(ItemFlags.ItemKatNf, ItemFlags.ItemSwd));
        }

        [Test]
        public void OneHandedAxe_Belt()
        {
            Assert.AreEqual(Constants.SlotSword,
                ItemInstanceExtension.GetHolsterSlotName(ItemFlags.ItemKatNf, ItemFlags.ItemAxe));
        }

        [Test]
        public void TwoHandedSword_Back()
        {
            Assert.AreEqual(Constants.SlotLongsword,
                ItemInstanceExtension.GetHolsterSlotName(ItemFlags.ItemKatNf, ItemFlags.Item2HdSwd));
        }

        [Test]
        public void TwoHandedAxe_Back()
        {
            Assert.AreEqual(Constants.SlotLongsword,
                ItemInstanceExtension.GetHolsterSlotName(ItemFlags.ItemKatNf, ItemFlags.Item2HdAxe));
        }

        [Test]
        public void TwoHandedWithAnotherFlag_Back()
        {
            // The temple guards' swords: a 2H flag next to a 1H one still goes on the back (AiDrawWeapon draws
            // from there).
            const ItemFlags flags = ItemFlags.ItemSwd | ItemFlags.Item2HdSwd;
            Assert.AreEqual(Constants.SlotLongsword,
                ItemInstanceExtension.GetHolsterSlotName(ItemFlags.ItemKatNf, flags));
        }

        [Test]
        public void Bow_Back()
        {
            Assert.AreEqual(Constants.SlotBow,
                ItemInstanceExtension.GetHolsterSlotName(ItemFlags.ItemKatFf, ItemFlags.ItemBow));
        }

        [Test]
        public void Crossbow_Back()
        {
            Assert.AreEqual(Constants.SlotCrossbow,
                ItemInstanceExtension.GetHolsterSlotName(ItemFlags.ItemKatFf, ItemFlags.ItemCrossbow));
        }

        [Test]
        public void NoWeapon_NoSlot()
        {
            Assert.IsNull(ItemInstanceExtension.GetHolsterSlotName(ItemFlags.ItemKatRune, 0));
            Assert.IsNull(ItemInstanceExtension.GetHolsterSlotName(ItemFlags.ItemKatArmor, 0));
        }
    }
}
