namespace Gothic.Core.Models.Movement
{
    /// <summary>
    /// The animations of a fall flat (deeper than NpcFallDomain.LyingFallHeight) in HUMANS.MDS: on the face, or on the
    /// back after going over the edge backwards. G1 and G2 have both sets. The hero falls on either (HeroFallService),
    /// NPCs on the front only (NpcJumpFall). Before that, and for any shallower fall, both fall upright: FallDown,
    /// landing on the feet with FallDownToStand.
    /// </summary>
    public readonly struct FallPose
    {
        /// <summary>
        /// The upright fall in the air (the first falling pose, before a fall flat).
        /// </summary>
        public const string FallDown = "S_FALLDN";

        /// <summary>
        /// Landing on the feet from the upright fall.
        /// </summary>
        public const string FallDownToStand = "T_FALLDN_2_STAND";

        public static readonly FallPose Front = new("S_FALL", "T_FALL_2_FALLEN", "S_FALLEN", "T_FALLEN_2_STAND",
            "S_DEAD");

        public static readonly FallPose Back = new("S_FALLB", "T_FALLB_2_FALLENB", "S_FALLENB", "T_FALLENB_2_STAND",
            "S_DEADB");

        /// <summary>
        /// In the air once the drop is deeper than LyingFallHeight.
        /// </summary>
        public readonly string Flight;

        /// <summary>
        /// Hitting the ground.
        /// </summary>
        public readonly string Landing;

        /// <summary>
        /// Lying (a loop) until getting up (the hero: HeroLanding.StandUpStart).
        /// </summary>
        public readonly string Lying;

        public readonly string StandUp;

        /// <summary>
        /// Killed by the fall: after Landing he stays in this pose.
        /// </summary>
        public readonly string Dead;

        private FallPose(string flight, string landing, string lying, string standUp, string dead)
        {
            Flight = flight;
            Landing = landing;
            Lying = lying;
            StandUp = standUp;
            Dead = dead;
        }

        public static FallPose Get(bool isBackwards) => isBackwards ? Back : Front;
    }
}
