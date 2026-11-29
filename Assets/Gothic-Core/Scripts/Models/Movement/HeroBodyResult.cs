using UnityEngine;

namespace Gothic.Core.Models.Movement
{
    /// <summary>
    /// What the platform applies to the hero's body after a frame of HeroBodyService.Tick (VR: the rig port IVrRig).
    /// </summary>
    public readonly struct HeroBodyResult
    {
        /// <summary>
        /// What the fall changed this frame, handled already by HeroFallService (None while not tracked) - the
        /// platform acts on it (VR: JumpStarted starts the running jump's leap).
        /// </summary>
        public readonly HeroAirEvent AirEvent;

        /// <summary>
        /// World m/s down the slope the body slides with, zero = no slide (HeroSlideService).
        /// </summary>
        public readonly Vector3 SlideVelocity;

        /// <summary>
        /// The ground is too steep to jump from: the platform refuses the take-off (HeroSlideService).
        /// </summary>
        public readonly bool IsTakeOffBlocked;

        public HeroBodyResult(HeroAirEvent airEvent, Vector3 slideVelocity, bool isTakeOffBlocked)
        {
            AirEvent = airEvent;
            SlideVelocity = slideVelocity;
            IsTakeOffBlocked = isTakeOffBlocked;
        }
    }
}
