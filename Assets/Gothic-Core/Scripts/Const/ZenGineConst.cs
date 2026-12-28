namespace Gothic.Core.Const
{
    public class ZenGineConst
    {
        /// <summary>Engine defaults for FX_EarthQuake if its user strings are missing.</summary>
        public const float EarthquakeDefaultRadius = 10f;
        public const float EarthquakeDefaultSeconds = 3f;

        /// <summary>
        /// Name prefixes of the rocking boats (loop movers) of Gothic 2's harbour (NW_HARBOUR_BOAT_). They rotate
        /// slower than other slow movers (MoverMotionRules.IsBoat, OpenGothic's boat factor).
        /// </summary>
        public static readonly string[] BoatMoverPrefixes = { "NW_HARBOUR_BOAT_", "HARBOURBOAT" };

        /// <summary>
        /// The same for The Chronicles Of Myrtana (a Gothic 2 mod): its boats in the harbour (Q308_) and at the coast
        /// (P17_). Kept apart to move with that mod's support.
        /// </summary>
        public static readonly string[] ChroniclesOfMyrtanaBoatMoverPrefixes = { "Q308_MOVER_BOAT_", "P17_BOAT_" };

        public enum WaterLevel
        {
            Normal = 0,
            Knee = 1,
            Chest = 2
        }
    }
}
