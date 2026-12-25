using Gothic.Core.Logging;
using Gothic.Core.Models.Movement;
using Gothic.Core.Services.Movement;
using Gothic.VR.Interaction.Models;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Domain.Player
{
    /// <summary>
    /// Which reach the hands have for ledges (VrLedgeReach), from the hero's air phase (HeroFallService.Phase):
    /// Blocked while he can't catch a ledge (LedgeService.CanCatchLedge: falling, unless the player's option allows
    /// it), Jump in his jump and for the grace after its landing (not while climbing), else Normal. Logged when it
    /// changes. Owned by VrLedgeReach.
    /// </summary>
    public class VrLedgeReachMode
    {
        private readonly LedgeService _ledgeService;
        private readonly float _jumpReach;
        private readonly float _jumpGrace;

        // The jump reach holds until this time, set while jumping.
        private float _jumpEndTime = float.MinValue;

        /// <param name="jumpReach">The hands' reach in a jump (m), for the log.</param>
        /// <param name="jumpGrace">Seconds after a jump's landing in which the jump reach still holds.</param>
        public VrLedgeReachMode(LedgeService ledgeService, float jumpReach, float jumpGrace)
        {
            _ledgeService = ledgeService;
            _jumpReach = jumpReach;
            _jumpGrace = jumpGrace;
        }

        public VrLedgeReachKind Current { get; private set; } = VrLedgeReachKind.Normal;

        /// <summary>
        /// The Immersion option ledgeGrabFalling: a falling hero catches ledges, with the normal reach.
        /// </summary>
        public bool IsGrabWhileFalling { get; set; }

        /// <summary>
        /// Once per frame, before the hands look for lips. time: Time.time. true if the mode changed.
        /// </summary>
        public bool Update(HeroAirPhase phase, bool isClimbing, float time)
        {
            if (phase == HeroAirPhase.Jumping)
                _jumpEndTime = time + _jumpGrace;
            else if (phase == HeroAirPhase.Falling)
                _jumpEndTime = float.MinValue;

            VrLedgeReachKind mode;
            if (!_ledgeService.CanCatchLedge(phase, IsGrabWhileFalling))
                mode = VrLedgeReachKind.Blocked;
            else if (!isClimbing && time <= _jumpEndTime)
                mode = VrLedgeReachKind.Jump;
            else
                mode = VrLedgeReachKind.Normal;

            if (mode == Current)
                return false;

            Current = mode;
            Logger.Log(mode switch
            {
                VrLedgeReachKind.Jump => $"[Ledge] Jump reach on: lips within {_jumpReach:F2} m of a hand can be " +
                                         "gripped.",
                VrLedgeReachKind.Blocked => "[Ledge] Falling: no ledge can be grabbed (Immersion option " +
                                            "ledgeGrabFalling is off).",
                _ => $"[Ledge] Normal reach ({phase})."
            }, LogCat.VR);
            return true;
        }
    }
}
