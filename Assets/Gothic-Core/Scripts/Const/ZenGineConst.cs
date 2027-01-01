namespace Gothic.Core.Const
{
    public class ZenGineConst
    {
        /// <summary>Engine defaults for FX_EarthQuake if its user strings are missing.</summary>
        public const float EarthquakeDefaultRadius = 10f;
        public const float EarthquakeDefaultSeconds = 3f;

        /// <summary>
        /// Gothic's spawn manager removes NPCs further away from the hero than this (oCSpawnManager remove range,
        /// 5000 cm; inserted again below 4500 cm) and places them at their routine's waypoint when they come back.
        /// Saves have the NPCs inside the range in the VOB tree, the others in the NPC list. SaveCompare dumps (G1 and
        /// G2): tree NPCs up to 50.1 m away, removed ones from 48.4 m. The cm values are assumed (modding knowledge).
        /// </summary>
        public const float SpawnRemoveRange = 50f;

        public enum WaterLevel
        {
            Normal = 0,
            Knee = 1,
            Chest = 2
        }
    }
}
