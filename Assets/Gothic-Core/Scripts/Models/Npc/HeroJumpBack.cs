namespace Gothic.Core.Models.Npc
{
    /// <summary>
    /// A started jump back of the hero: how far (m) and how long (s) the platform moves him back.
    /// </summary>
    public readonly struct HeroJumpBack
    {
        public readonly float Meters;
        public readonly float Seconds;

        public HeroJumpBack(float meters, float seconds)
        {
            Meters = meters;
            Seconds = seconds;
        }
    }
}
