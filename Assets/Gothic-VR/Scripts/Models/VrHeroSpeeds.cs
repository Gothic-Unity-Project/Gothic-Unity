namespace Gothic.VR.Models
{
    /// <summary>
    /// The VR hero's speeds on land in m/s: Gothic's walk, run and sneak loops (S_WALKL, S_RUNL, S_SNEAKL) at the VR
    /// hero body's scale, so the body's feet match the ground - or the rig's own speeds without an animated body.
    /// </summary>
    public readonly struct VrHeroSpeeds
    {
        /// <summary>
        /// Gothic's speed potion (HUMANS_SPRINT.MDS) without a run loop of its own: half again as fast.
        /// </summary>
        public const float SpeedPotionFactor = 1.5f;

        /// <summary>
        /// Walk and run go this much faster than Gothic's own loops (author's choice after a playtest: at 1x the hero
        /// felt slow in VR). The loops play faster by as much, so the feet still match the ground. Sneaking stays.
        /// </summary>
        public const float WalkRunFactor = 1.4f;

        /// <summary>
        /// Before VRHeroMovement's first frame: the XRI rig's default speeds.
        /// </summary>
        public static readonly VrHeroSpeeds Fallback = new(1.5f, 3.5f, 1.5f);

        public readonly float Walk;
        public readonly float Run;
        public readonly float Sneak;

        /// <summary>
        /// Run is the speed potion overlay's own run loop (HUMANS_SPRINT's s_RunL) - the potion needs no factor then.
        /// </summary>
        public readonly bool IsSpeedOverlayRun;

        public VrHeroSpeeds(float walk, float run, float sneak, bool isSpeedOverlayRun = false)
        {
            Walk = walk;
            Run = run;
            Sneak = sneak;
            IsSpeedOverlayRun = isSpeedOverlayRun;
        }

        /// <summary>
        /// From this speed on the hero runs - BS_RUN for the scripts and the body's run animation: halfway between
        /// walking and running, so the stick walks and the sprint runs.
        /// </summary>
        public float RunThreshold => (Walk + Run) * 0.5f;

        /// <summary>
        /// The speed potion without a run loop of its own: walking and running half again as fast, sneaking not.
        /// </summary>
        public VrHeroSpeeds WithSpeedPotion()
        {
            return new VrHeroSpeeds(Walk * SpeedPotionFactor, Run * SpeedPotionFactor, Sneak, IsSpeedOverlayRun);
        }

        public override string ToString()
        {
            return $"walk {Walk:F2}, run {Run:F2}, sneak {Sneak:F2} m/s";
        }
    }
}
