using Gothic.Core.Const;
using Gothic.Core.Domain.Movement;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Movement;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services.Npc;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Services.Movement
{
    /// <summary>
    /// The hero slides down slopes steeper than his SLIDE_ANGLE like in Gothic (SlopeSlideDomain) - and can't jump off
    /// such ground (IsTakeOffBlocked, OpenGothic Npc::tryJump: no jump while sliding). The platform measures the ground
    /// straight under the feet (VR: VrHeroJumpFall, from the rig port) and HeroBodyService ticks this every frame,
    /// after the fall; the platform moves the body with Velocity and takes back the player's own steps up the slope
    /// meanwhile (SlopeSlideDomain.RemoveUphill).
    /// - A slide is no fall: the body stays on the ground (the platform counts it as grounded), no fall damage. Off an
    ///   edge the slide ends and HeroFallService's normal fall begins from there.
    /// - Body state: BS_STAND while sliding (OpenGothic: BS_NONE for S_SLIDE/S_SLIDEB), decided here - the platform
    ///   asks TryGetLocomotionBodyState before it sets walk/run/sneak (VR: VRHeroMovement).
    /// Not checked (no slide, the jump allowed): climbing, transformed (the puppet stands on any slope - its own guild
    /// isn't applied), no gravity or water, in the air (HeroFallService's phase not Grounded), lying after a fall
    /// flat, down or busy (sitting, mobs), no hero.
    /// Not saved: a loaded game starts standing.
    /// </summary>
    public class HeroSlideService
    {
        [Inject] private readonly NpcService _npcService;
        [Inject] private readonly LedgeService _ledgeService;
        [Inject] private readonly HeroFallService _heroFallService;

        private readonly SlopeSlideState _state = new();
        // Why the hero isn't checked right now (logged when it changes).
        private HeroSlideHold _hold;

        public bool IsSliding => _state.IsSliding;

        /// <summary>
        /// World m/s along the slope - zero while not sliding.
        /// </summary>
        public Vector3 Velocity => _state.IsSliding ? _state.Velocity : Vector3.zero;

        /// <summary>
        /// The ground under the feet is too steep to jump from (no debounce: also before a slide begins). Without it
        /// the hero climbed any slope by jumping again and again.
        /// </summary>
        public bool IsTakeOffBlocked => _hold == HeroSlideHold.None && _state.IsSteepGround;

        public HeroSlideService()
        {
            GlobalEventDispatcher.LoadGameStart.AddListener(ResetAll);
            GlobalEventDispatcher.WorldSceneLoaded.AddListener(ResetAll);
        }

        /// <summary>
        /// The body state the scripts see for the hero's walking while Core decides it - false: the platform's own
        /// walk/run/sneak counts. BS_STAND while he slides: no footsteps, no running for the NPCs' perceptions. A
        /// platform asks this before it sets BS_WALK / BS_RUN / BS_SNEAK.
        /// </summary>
        public bool TryGetLocomotionBodyState(out VmGothicEnums.BodyState bodyState)
        {
            bodyState = VmGothicEnums.BodyState.BsStand;
            return _state.IsSliding;
        }

        /// <summary>
        /// S_SLIDE when the body faces where it slides, S_SLIDEB when it slides backwards - null if the body's model
        /// has neither (SlopeSlideDomain.GetAnimation).
        /// </summary>
        public string GetAnimation(Vector3 facing, bool hasBackwards, bool hasForward)
        {
            return SlopeSlideDomain.GetAnimation(_state.Velocity, facing, hasBackwards, hasForward);
        }

        /// <summary>
        /// One frame's measurement of the player's body (the same sample HeroFallService gets, after it). Only
        /// HeroBodyService calls it.
        /// </summary>
        internal void Tick(in HeroBodySample sample)
        {
            var hero = _npcService.GetHeroContainer();
            if (hero?.Props == null)
            {
                // No slide velocity left behind for the platform to keep applying.
                Hold(sample.FeetPosition, HeroSlideHold.NoHero, null);
                return;
            }

            var hold = GetHold(hero, sample);
            if (hold != HeroSlideHold.None)
            {
                Hold(sample.FeetPosition, hold, hero);
                return;
            }
            _hold = HeroSlideHold.None;

            var rules = _ledgeService.HeroRules;
            var feet = sample.FeetPosition;
            var speed = _state.Velocity.magnitude;
            switch (SlopeSlideDomain.Tick(_state, feet, sample.HasGround, sample.GroundNormal, rules, sample.Gravity,
                        sample.DeltaTime))
            {
                case SlopeSlideEvent.Started:
                    Logger.Log($"[HeroSlide] Slides down a {_state.GroundAngle:F0} deg slope at {feet.y:F2} " +
                               $"(SLIDE_ANGLE {rules.SlideAngle:F0}, SLIDE_ANGLE2 {rules.SlideAngle2:F0})", LogCat.Npc);
                    break;
                case SlopeSlideEvent.Stopped:
                    LogEnd("walkable ground", feet, speed);
                    break;
                case SlopeSlideEvent.LostGround:
                    LogEnd("no ground below - falls", feet, speed);
                    break;
                case SlopeSlideEvent.Blocked:
                    LogEnd($"held at the {_state.GroundAngle:F0} deg slope", feet, speed);
                    break;
            }
        }

        /// <summary>
        /// The player was teleported: a slide ends there.
        /// </summary>
        internal void OnTeleported(Vector3 feetPosition)
        {
            Hold(feetPosition, HeroSlideHold.Teleported, _npcService.GetHeroContainer());
        }

        /// <summary>
        /// Why the hero isn't checked now, None if he is. Every frame: no strings.
        /// </summary>
        private HeroSlideHold GetHold(NpcContainer hero, in HeroBodySample sample)
        {
            if (sample.IsClimbing)
                return HeroSlideHold.Climbing;
            if (sample.IsTransformed)
                return HeroSlideHold.Transformed;
            if (sample.Gravity <= 0f)
                return HeroSlideHold.NoGravity;
            if (sample.IsJumping)
                return HeroSlideHold.Jumping;
            // Off a low ledge above a steep slope: the fall lands first (its damage counted), the slide after it.
            if (_heroFallService.Phase != HeroAirPhase.Grounded)
                return HeroSlideHold.Airborne;
            if (_heroFallService.IsLyingAfterFall)
                return HeroSlideHold.LyingAfterFall;

            var ai = hero.Vob?.AiHuman;
            if (ai != null && ai.WaterLevel != (int)ZenGineConst.WaterLevel.Normal)
                return HeroSlideHold.InWater;

            return hero.Props.BodyState is VmGothicEnums.BodyState.BsStand or VmGothicEnums.BodyState.BsWalk
                or VmGothicEnums.BodyState.BsRun or VmGothicEnums.BodyState.BsSneak
                ? HeroSlideHold.None
                : HeroSlideHold.Busy;
        }

        /// <summary>
        /// Ends a running slide and logs why - the reason only when it changed, so the text is built once.
        /// </summary>
        private void Hold(Vector3 feet, HeroSlideHold hold, NpcContainer hero)
        {
            var speed = _state.Velocity.magnitude;
            var wasSliding = SlopeSlideDomain.Hold(_state, feet);
            if (wasSliding || hold != _hold)
            {
                var reason = GetText(hold, hero);
                if (wasSliding)
                    LogEnd(reason, feet, speed);
                else
                    Logger.LogEditor($"[HeroSlide] Not checked: {reason}", LogCat.Npc);
            }
            _hold = hold;
        }

        private string GetText(HeroSlideHold hold, NpcContainer hero)
        {
            return hold switch
            {
                HeroSlideHold.Climbing => "climbing",
                HeroSlideHold.Transformed => "transformed",
                HeroSlideHold.NoGravity => "no gravity (swimming, diving)",
                HeroSlideHold.Jumping => "jumping",
                HeroSlideHold.Airborne => $"in the air ({_heroFallService.Phase})",
                HeroSlideHold.LyingAfterFall => "lying after a fall",
                HeroSlideHold.InWater => "in water",
                HeroSlideHold.Busy => $"body state {hero?.Props?.BodyState}",
                HeroSlideHold.Teleported => "teleported",
                HeroSlideHold.NoHero => "no hero",
                _ => hold.ToString()
            };
        }

        private void LogEnd(string reason, Vector3 feet, float speed)
        {
            var distance = SlopeSlideDomain.GetSlidDistance(_state, feet);
            Logger.Log($"[HeroSlide] Slide ended ({reason}) after {distance:F1} m at {speed:F1} m/s, at {feet.y:F2}",
                LogCat.Npc);
        }

        private void ResetAll()
        {
            SlopeSlideDomain.Hold(_state, Vector3.zero);
            _state.HasPreviousFeet = false;
            _hold = HeroSlideHold.None;
        }
    }
}
