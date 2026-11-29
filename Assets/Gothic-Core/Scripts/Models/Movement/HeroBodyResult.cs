using UnityEngine;

namespace Gothic.Core.Models.Movement
{
    /// <summary>
    /// What the platform applies to the hero's body after a frame of HeroBodyService.Tick (VR: the rig port IVrRig).
    /// </summary>
    public readonly struct HeroBodyResult
    {
        /// <summary>
        /// World m/s down the slope the body slides with, zero = no slide (HeroSlideService).
        /// </summary>
        public readonly Vector3 SlideVelocity;

        /// <summary>
        /// The ground is too steep to jump from: the platform refuses the take-off (HeroSlideService).
        /// </summary>
        public readonly bool IsTakeOffBlocked;

        public HeroBodyResult(Vector3 slideVelocity, bool isTakeOffBlocked)
        {
            SlideVelocity = slideVelocity;
            IsTakeOffBlocked = isTakeOffBlocked;
        }
    }
}
