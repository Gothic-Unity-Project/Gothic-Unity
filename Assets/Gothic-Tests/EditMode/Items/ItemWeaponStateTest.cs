using Gothic.Core.Extensions;
using NUnit.Framework;
using static Gothic.Core.Models.Vm.VmGothicEnums;

namespace Gothic.Tests.EditMode.Items
{
    /// <summary>
    /// The fight mode an item is drawn in, from C_ITEM.mainflag and C_ITEM.flags (Marvin's weapon list groups by it).
    /// </summary>
    public class ItemWeaponStateTest
    {
        [Test]
        public void Sword_IsOneHanded()
        {
            Assert.AreEqual(WeaponState.W1H, Of(ItemFlags.ItemKatNf, ItemFlags.ItemSwd));
        }

        [Test]
        public void Axe_IsOneHanded()
        {
            Assert.AreEqual(WeaponState.W1H, Of(ItemFlags.ItemKatNf, ItemFlags.ItemAxe));
        }

        [Test]
        public void TwoHandedSwordAndAxe_AreTwoHanded()
        {
            Assert.AreEqual(WeaponState.W2H, Of(ItemFlags.ItemKatNf, ItemFlags.Item2HdSwd));
            Assert.AreEqual(WeaponState.W2H, Of(ItemFlags.ItemKatNf, ItemFlags.Item2HdAxe));
        }

        [Test]
        public void Bow_IsBow()
        {
            Assert.AreEqual(WeaponState.Bow, Of(ItemFlags.ItemKatFf, ItemFlags.ItemBow));
        }

        [Test]
        public void Crossbow_IsCrossbow()
        {
            Assert.AreEqual(WeaponState.CBow, Of(ItemFlags.ItemKatFf, ItemFlags.ItemCrossbow));
        }

        [Test]
        public void RangedFlag_WinsOverMelee()
        {
            Assert.AreEqual(WeaponState.Bow, Of(ItemFlags.ItemKatNf | ItemFlags.ItemKatFf, ItemFlags.ItemSwd));
        }

        [Test]
        public void NoWeapon_ForOtherItems()
        {
            Assert.AreEqual(WeaponState.NoWeapon, Of(ItemFlags.ItemKatMun, ItemFlags.ItemMulti));
            Assert.AreEqual(WeaponState.NoWeapon, Of(ItemFlags.ItemKatRune, 0));
            // A melee weapon flag without the melee category (mainflag) isn't a weapon.
            Assert.AreEqual(WeaponState.NoWeapon, Of(ItemFlags.ItemKatNone, ItemFlags.Item2HdSwd));
        }

        [Test]
        public void IsTwoHanded_SwordOrAxeBit_EvenWithOtherFlags()
        {
            Assert.IsTrue(ItemInstanceExtension.HasTwoHandedFlags((int)ItemFlags.Item2HdAxe));
            Assert.IsTrue(ItemInstanceExtension.HasTwoHandedFlags((int)(ItemFlags.Item2HdSwd | ItemFlags.ItemMulti)));
            Assert.IsFalse(ItemInstanceExtension.HasTwoHandedFlags((int)ItemFlags.ItemSwd));
        }

        private static WeaponState Of(ItemFlags mainFlag, ItemFlags flags)
        {
            return ItemInstanceExtension.GetWeaponState((int)mainFlag, (int)flags);
        }
    }
}
