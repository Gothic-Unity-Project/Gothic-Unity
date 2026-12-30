using Gothic.Core.Const;
using JetBrains.Annotations;
using static Gothic.Core.Models.Vm.VmGothicEnums;

namespace Gothic.Core.Extensions
{
    public static class WeaponStateExtension
    {
        /// <summary>
        /// The slot (body bone and oCNpc slot) of a drawn weapon, null if the state has none. A bow is in the left hand,
        /// everything else in the right one, a crossbow too: original G1 saves (guards with a drawn crossbow) and
        /// OpenGothic (MdlVisual::updateWeaponSkeleton).
        /// </summary>
        [CanBeNull]
        public static string GetHandSlotName(this WeaponState weaponState)
        {
            return weaponState switch
            {
                WeaponState.W1H => Constants.SlotRightHand,
                WeaponState.W2H => Constants.SlotRightHand,
                WeaponState.Bow => Constants.SlotLeftHand,
                WeaponState.CBow => Constants.SlotRightHand,
                _ => null
            };
        }
    }
}
