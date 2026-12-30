namespace Gothic.Core.Models.Vob
{
    /// <summary>
    /// Where a lamp stands - it decides whether the lamp dims by day and which surfaces it lights.
    /// </summary>
    public enum LampPlace
    {
        /// <summary>
        /// The hero's torch, spells: always at full strength, lights indoor and outdoor surfaces.
        /// </summary>
        Everywhere,

        /// <summary>
        /// Street lamps, camp fires: dims by day.
        /// </summary>
        Outdoor,

        /// <summary>
        /// Under a light mapped ceiling (house, cave, sewer): it doesn't light outdoor surfaces - the candles in a
        /// house glowed on its outside walls, the walls had no shadow for them.
        /// </summary>
        Indoor
    }
}
