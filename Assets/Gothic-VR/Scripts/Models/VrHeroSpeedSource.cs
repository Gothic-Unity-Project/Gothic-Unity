namespace Gothic.VR.Models
{
    /// <summary>
    /// Who moves the VR hero at other speeds than his land speeds (VRPlayerService.SetHeroSpeedOverride). The first
    /// one set in this order wins.
    /// </summary>
    public enum VrHeroSpeedSource
    {
        // Wading, swimming or diving (VRSwimDive).
        Water,

        // Transformed into a monster (VRSpellTransformPuppet): its own speeds.
        Transformation
    }
}
