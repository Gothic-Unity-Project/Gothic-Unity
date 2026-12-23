using System;
using Gothic.Core.Const;
using Gothic.Core.Models.Npc;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services.Npc;

namespace Gothic.Core.Domain.Npc
{
    /// <summary>
    /// Gothic's rules for drawing and sheathing a weapon (HUMANS.MDS), shared by the NPCs' DrawWeapon/UndrawWeapon and
    /// the VR hero's body in a cutscene. Pure: weapon state in, animation and slot names out.
    /// - Standing: t_Run_2_1H (the hand to the hilt) and t_1H_2_1HRun (out), then he stands in s_1HRun. Sheathing is
    ///   the same backwards: t_1HRun_2_1H, t_1H_2_Run, then s_Run. The same for 2H, BOW, CBOW, FIST and MAG.
    /// - An NPC on the move draws in one step: running t_1H_2_1HRun, walking the upper body's t_Move_2_1HMove.
    /// - Where the weapon hangs (ZS_SWORD, ZS_LONGSWORD, ZS_BOW, ZS_CROSSBOW) and the hand that holds it drawn:
    ///   bows and crossbows ZS_LEFTHAND, everything else ZS_RIGHTHAND.
    /// - What a draw command draws: AI_ReadyMeleeWeapon the melee weapon (none: fists), AI_ReadyRangedWeapon the bow or
    ///   crossbow (none: nothing), AI_DrawWeapon the melee weapon, else the ranged one, else fists.
    /// </summary>
    public static class WeaponDrawRules
    {
        private const string _standingStance = "s_Run";

        /// <summary>
        /// The standing draw, in order (empty for NoWeapon).
        /// </summary>
        public static string[] GetStandingDrawAnimations(VmGothicEnums.WeaponState weaponState)
        {
            if (weaponState == VmGothicEnums.WeaponState.NoWeapon)
                return Array.Empty<string>();

            var prefix = AnimationService.GetWeaponAnimationPrefix(weaponState);
            return new[] { $"t_Run_2_{prefix}", $"t_{prefix}_2_{prefix}Run" };
        }

        /// <summary>
        /// The standing sheathe, in order (empty for NoWeapon).
        /// </summary>
        public static string[] GetStandingSheatheAnimations(VmGothicEnums.WeaponState weaponState)
        {
            if (weaponState == VmGothicEnums.WeaponState.NoWeapon)
                return Array.Empty<string>();

            var prefix = AnimationService.GetWeaponAnimationPrefix(weaponState);
            return new[] { $"t_{prefix}Run_2_{prefix}", $"t_{prefix}_2_Run" };
        }

        /// <summary>
        /// The step of the standing draw/sheathe in which the weapon changes place (its DEF_FIGHTMODE event): drawing
        /// the second (t_1H_2_1HRun), sheathing the first (t_1HRun_2_1H).
        /// </summary>
        public static int GetWeaponMoveStep(bool isDrawing)
        {
            return isDrawing ? 1 : 0;
        }

        /// <summary>
        /// How he stands with the weapon drawn (s_1HRun), or without one (s_Run).
        /// </summary>
        public static string GetStance(VmGothicEnums.WeaponState weaponState)
        {
            if (weaponState == VmGothicEnums.WeaponState.NoWeapon)
                return _standingStance;

            var prefix = AnimationService.GetWeaponAnimationPrefix(weaponState);
            return $"s_{prefix}Run";
        }

        /// <summary>
        /// An NPC's draw in one step: running the layer-1 t_1H_2_1HRun, walking the layer-2 t_Move_2_1HMove.
        /// </summary>
        public static string GetDrawAnimation(VmGothicEnums.WeaponState weaponState, VmGothicEnums.WalkMode walkMode)
        {
            var prefix = AnimationService.GetWeaponAnimationPrefix(weaponState);
            return walkMode == VmGothicEnums.WalkMode.Run
                ? $"t_{prefix}_2_{prefix}Run"
                : $"t_Move_2_{prefix}Move";
        }

        /// <summary>
        /// An NPC's sheathe in one step: running t_1HRun_2_1H, walking t_1HMove_2_Move.
        /// </summary>
        public static string GetSheatheAnimation(VmGothicEnums.WeaponState weaponState,
            VmGothicEnums.WalkMode walkMode)
        {
            var prefix = AnimationService.GetWeaponAnimationPrefix(weaponState);
            return walkMode == VmGothicEnums.WalkMode.Run
                ? $"t_{prefix}Run_2_{prefix}"
                : $"t_{prefix}Move_2_Move";
        }

        /// <summary>
        /// Where the weapon of this fight mode hangs while it isn't drawn.
        /// </summary>
        public static string GetStowSlotName(VmGothicEnums.WeaponState weaponState)
        {
            return weaponState switch
            {
                VmGothicEnums.WeaponState.W2H => Constants.SlotLongsword,
                VmGothicEnums.WeaponState.Bow => Constants.SlotBow,
                VmGothicEnums.WeaponState.CBow => Constants.SlotCrossbow,
                _ => Constants.SlotSword
            };
        }

        /// <summary>
        /// The hand that holds the drawn weapon. Both bows and crossbows are held in the left hand in Gothic - the
        /// right hand draws the arrow/bolt.
        /// </summary>
        public static string GetHandSlotName(VmGothicEnums.WeaponState weaponState)
        {
            return IsRanged(weaponState) ? Constants.SlotLeftHand : Constants.SlotRightHand;
        }

        public static bool IsRanged(VmGothicEnums.WeaponState weaponState)
        {
            return weaponState is VmGothicEnums.WeaponState.Bow or VmGothicEnums.WeaponState.CBow;
        }

        /// <summary>
        /// A weapon in a hand: melee or ranged, not fists or magic.
        /// </summary>
        public static bool IsWeapon(VmGothicEnums.WeaponState weaponState)
        {
            return weaponState is VmGothicEnums.WeaponState.W1H or VmGothicEnums.WeaponState.W2H ||
                   IsRanged(weaponState);
        }

        /// <summary>
        /// The fight mode a draw command ends in. meleeState: W1H/W2H of the equipped melee weapon or NoWeapon,
        /// rangedState: Bow/CBow of the equipped ranged weapon or NoWeapon. NoWeapon: nothing is drawn.
        /// </summary>
        public static VmGothicEnums.WeaponState ChooseDrawnState(WeaponDrawRequest request,
            VmGothicEnums.WeaponState meleeState, VmGothicEnums.WeaponState rangedState)
        {
            var hasMelee = meleeState is VmGothicEnums.WeaponState.W1H or VmGothicEnums.WeaponState.W2H;
            var hasRanged = IsRanged(rangedState);
            return request switch
            {
                WeaponDrawRequest.Magic => VmGothicEnums.WeaponState.Mage,
                WeaponDrawRequest.Melee => hasMelee ? meleeState : VmGothicEnums.WeaponState.Fist,
                WeaponDrawRequest.Ranged => hasRanged ? rangedState : VmGothicEnums.WeaponState.NoWeapon,
                _ => hasMelee ? meleeState : hasRanged ? rangedState : VmGothicEnums.WeaponState.Fist
            };
        }
    }
}
