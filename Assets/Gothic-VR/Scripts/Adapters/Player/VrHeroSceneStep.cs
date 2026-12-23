using Gothic.Core.Models.Vm;
using ZenKit.Daedalus;

namespace Gothic.VR.Adapters.Player
{
    /// <summary>
    /// One step of the hero's body in a cutscene (VrHeroScenePose): a script's animation, a wait (Animation null), or
    /// one animation of a weapon draw/sheathe.
    /// </summary>
    public class VrHeroSceneStep
    {
        public string Animation;
        public float Seconds;

        /// <summary>
        /// Of a draw/sheathe: the weapon's fight mode. NoWeapon for other steps.
        /// </summary>
        public VmGothicEnums.WeaponState WeaponState = VmGothicEnums.WeaponState.NoWeapon;
        public bool IsDrawing;

        /// <summary>
        /// The weapon drawn (its sound), null for fists, magic and sheathing.
        /// </summary>
        public ItemInstance Item;

        /// <summary>
        /// The weapon changes place in this step (its DEF_FIGHTMODE event): body slot -> hand, or back.
        /// </summary>
        public bool IsWeaponMove;

        /// <summary>
        /// How he stands once this step is over (the last one of a draw: s_1HRun), null: as before.
        /// </summary>
        public string Stance;
    }
}
