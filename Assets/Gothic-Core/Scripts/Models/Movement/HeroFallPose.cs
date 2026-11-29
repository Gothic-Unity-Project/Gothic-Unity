namespace Gothic.Core.Models.Movement
{
    /// <summary>
    /// The animations of a fall flat (deeper than NpcFallDomain.LyingFallHeight): on his face, or on his back when he
    /// went over the edge backwards. HUMANS.MDS of G1 and G2 have both sets.
    /// </summary>
    public readonly struct HeroFallPose
    {
        public static readonly HeroFallPose Front = new("S_FALL", "T_FALL_2_FALLEN", "S_FALLEN", "T_FALLEN_2_STAND",
            "S_DEAD");

        public static readonly HeroFallPose Back = new("S_FALLB", "T_FALLB_2_FALLENB", "S_FALLENB",
            "T_FALLENB_2_STAND", "S_DEADB");

        /// <summary>
        /// In the air once the drop is deeper than LyingFallHeight.
        /// </summary>
        public readonly string Flight;

        /// <summary>
        /// Hitting the ground.
        /// </summary>
        public readonly string Landing;

        /// <summary>
        /// Lying (a loop) for HeroFallService.FallenHoldSeconds.
        /// </summary>
        public readonly string Lying;

        public readonly string StandUp;

        /// <summary>
        /// Killed by the fall: after Landing he stays in this pose.
        /// </summary>
        public readonly string Dead;

        private HeroFallPose(string flight, string landing, string lying, string standUp, string dead)
        {
            Flight = flight;
            Landing = landing;
            Lying = lying;
            StandUp = standUp;
            Dead = dead;
        }

        public static HeroFallPose Get(bool isBackwards) => isBackwards ? Back : Front;
    }
}
