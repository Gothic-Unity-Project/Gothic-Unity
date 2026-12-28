using Gothic.Core.Domain.SaveGames;
using Gothic.Core.Models.Vm;
using NUnit.Framework;

namespace Gothic.Tests.EditMode.SaveGames
{
    /// <summary>
    /// Slot and fightMode of a save belong together: Gothic.exe shows a drawn weapon only from the hand's slot.
    /// </summary>
    public class SaveGameInventoryDomainTest
    {
        [TestCase(VmGothicEnums.WeaponState.NoWeapon, null)]
        [TestCase(VmGothicEnums.WeaponState.Fist, null)]
        [TestCase(VmGothicEnums.WeaponState.W1H, "ZS_RIGHTHAND")]
        [TestCase(VmGothicEnums.WeaponState.W2H, "ZS_RIGHTHAND")]
        [TestCase(VmGothicEnums.WeaponState.Bow, "ZS_LEFTHAND")]
        [TestCase(VmGothicEnums.WeaponState.CBow, "ZS_RIGHTHAND")]
        [TestCase(VmGothicEnums.WeaponState.Mage, null)]
        public void DrawnWeaponIsInTheHand(VmGothicEnums.WeaponState fightMode, string expectedSlot)
        {
            Assert.AreEqual(expectedSlot, SaveGameInventoryDomain.GetHandSlotName(fightMode));
        }
    }
}
