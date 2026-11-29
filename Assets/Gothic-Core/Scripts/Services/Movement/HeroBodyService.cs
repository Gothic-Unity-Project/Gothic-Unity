using Gothic.Core.Models.Movement;
using Reflex.Attributes;
using UnityEngine;

namespace Gothic.Core.Services.Movement
{
    /// <summary>
    /// The one entry point for the hero's body each frame: the platform measures it (HeroBodySample - VR:
    /// VrHeroJumpFall from the rig port), calls Tick and applies the result. The order of the rules is decided here,
    /// not per platform:
    /// 1. HeroFallService - jumps, falls, fall damage, the lying landing.
    /// 2. HeroSlideService - slides down steep slopes, no take-off from them. After the fall: a landing on a steep
    ///    slope is a landing, the slide begins after it (it reads the fall's phase and the landing's lying lock).
    /// The result carries the fall's event of the frame (HeroAirEvent: JumpStarted starts the VR leap). The platform
    /// still reads the two services' state for its body (HeroFallService.Phase / IsRunningJump / TakeOffVelocity,
    /// HeroSlideService.IsSliding, the body state while sliding: HeroSlideService.TryGetLocomotionBodyState) - it
    /// only never ticks them itself.
    /// </summary>
    public class HeroBodyService
    {
        [Inject] private readonly HeroFallService _heroFallService;
        [Inject] private readonly HeroSlideService _heroSlideService;

        /// <summary>
        /// One frame's measurement of the player's body. Called every frame by the platform, also on the ground.
        /// </summary>
        public HeroBodyResult Tick(in HeroBodySample sample)
        {
            var airEvent = _heroFallService.Tick(sample);
            _heroSlideService.Tick(sample);
            return new HeroBodyResult(airEvent, _heroSlideService.Velocity, _heroSlideService.IsTakeOffBlocked);
        }

        /// <summary>
        /// The player was teleported: a fall or slide measured so far ends there.
        /// </summary>
        public void OnTeleported(Vector3 feetPosition)
        {
            _heroFallService.OnTeleported(feetPosition);
            _heroSlideService.OnTeleported(feetPosition);
        }
    }
}
