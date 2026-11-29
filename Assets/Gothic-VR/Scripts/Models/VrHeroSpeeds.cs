namespace Gothic.VR.Models
{
    /// <summary>
    /// The VR hero's speeds on land in m/s: Gothic's walk, run and sneak loops (S_WALKL, S_RUNL, S_SNEAKL) at the VR
    /// hero body's scale, so the body's feet match the ground - or the rig's own speeds without an animated body.
    /// All 0 (default) before the VR rig exists.
    /// </summary>
    public readonly struct VrHeroSpeeds
    {
        /// <summary>
        /// The running jump's leap without its animation's root motion: G1's T_RUNL_2_JUMP (5.27 m/s) against its
        /// S_RUNL (~3.3 m/s).
        /// </summary>
        public const float RunJumpFallbackFactor = 1.6f;

        public readonly float Walk;
        public readonly float Run;
        public readonly float Sneak;

        /// <summary>
        /// Run is the speed potion overlay's own run loop (HUMANS_SPRINT's s_RunL) - the potion needs no factor then.
        /// </summary>
        public readonly bool IsSpeedOverlayRun;

        // T_RUNL_2_JUMP's own forward speed, 0 = unknown (RunJump falls back to the run speed's factor).
        private readonly float _runJump;

        public VrHeroSpeeds(float walk, float run, float sneak, bool isSpeedOverlayRun = false, float runJump = 0f)
        {
            Walk = walk;
            Run = run;
            Sneak = sneak;
            IsSpeedOverlayRun = isSpeedOverlayRun;
            _runJump = runJump;
        }

        /// <summary>
        /// Forward speed of a running jump's leap: T_RUNL_2_JUMP's root motion at the body's scale, else
        /// RunJumpFallbackFactor times the run.
        /// </summary>
        public float RunJump => _runJump > 0f ? _runJump : Run * RunJumpFallbackFactor;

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
            var factor = VRConstants.Movement.SpeedPotionFactor;
            return new VrHeroSpeeds(Walk * factor, Run * factor, Sneak, IsSpeedOverlayRun, _runJump * factor);
        }

        public override string ToString()
        {
            return $"walk {Walk:F2}, run {Run:F2}, sneak {Sneak:F2}, running jump {RunJump:F2} m/s";
        }
    }
}
