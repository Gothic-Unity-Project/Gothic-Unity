namespace Gothic.VR.Models
{
    /// <summary>
    /// Where the view is while the hero lies after a fall deeper than FALLDOWN_HEIGHT and gets up again
    /// (VrHeroDownPose, HeroFallService's deep landing).
    /// HINT: Stored as int in Gothic.ini (VRConstants.IniNames.HeroLandingView). Never change the values.
    /// </summary>
    public enum VrHeroLandingView
    {
        /// <summary>
        /// The body falls, the camera stays at the player's head (less motion).
        /// </summary>
        StayAtHead = 0,

        /// <summary>
        /// The view goes down with the body and comes back up while he stands up.
        /// </summary>
        MoveWithBody = 1
    }
}
