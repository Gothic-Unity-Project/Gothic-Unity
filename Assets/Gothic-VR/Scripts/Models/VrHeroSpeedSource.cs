namespace Gothic.VR.Models
{
    /// <summary>
    /// Who moves the VR hero at other speeds than his land speeds (VRHeroSpeedService.SetHeroSpeedOverride). Which one
    /// wins while several are set is VRHeroSpeedService's priority list, not this order - a new source needs its place
    /// there.
    /// </summary>
    public enum VrHeroSpeedSource
    {
        // Wading, swimming or diving (VRSwimDive).
        Water,

        // Transformed into a monster (VRSpellTransformPuppet): its own speeds.
        Transformation
    }
}
