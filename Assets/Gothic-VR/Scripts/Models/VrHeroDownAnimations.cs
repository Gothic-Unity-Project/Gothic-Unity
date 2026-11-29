using Gothic.Core.Models.Movement;

namespace Gothic.VR.Models
{
    /// <summary>
    /// The VR hero body's animations for one reason to lie (VrHeroDownPose): going down, lying (a loop), getting up,
    /// from lying to dead and lying dead. Knocked out and dead on his back, asleep like ZS_MagicSleep, a lying landing
    /// in its FallPose.
    /// </summary>
    public readonly struct VrHeroDownAnimations
    {
        public static readonly VrHeroDownAnimations Knockout = new("T_STAND_2_WOUNDEDB", "S_WOUNDEDB",
            "T_WOUNDEDB_2_STAND", "T_WOUNDEDB_2_DEADB", "S_DEADB");

        public static readonly VrHeroDownAnimations Asleep = new("T_STAND_2_VICTIM_SLE", "S_VICTIM_SLE",
            "T_VICTIM_SLE_2_STAND", "T_DEADB", "S_DEADB");

        public static readonly VrHeroDownAnimations Dead = new("T_DEADB", "S_DEADB", null, "T_DEADB", "S_DEADB");

        public readonly string Down;
        public readonly string Lying;

        /// <summary>
        /// Lying to standing, null: he doesn't get up.
        /// </summary>
        public readonly string Up;

        /// <summary>
        /// Lying to dead, null: straight to LyingDead.
        /// </summary>
        public readonly string ToDead;

        public readonly string LyingDead;

        private VrHeroDownAnimations(string down, string lying, string up, string toDead, string lyingDead)
        {
            Down = down;
            Lying = lying;
            Up = up;
            ToDead = toDead;
            LyingDead = lyingDead;
        }

        public static VrHeroDownAnimations Of(FallPose pose)
        {
            return new VrHeroDownAnimations(pose.Landing, pose.Lying, pose.StandUp, null, pose.Dead);
        }
    }
}
