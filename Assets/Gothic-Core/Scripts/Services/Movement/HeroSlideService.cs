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
    /// straight under the feet and calls Tick every frame (VR: VrHeroJumpFall, from the rig port); it moves the body
    /// with Velocity and removes the player's own steps up the slope meanwhile.
    /// - A slide is no fall: the body stays on the ground (the platform counts it as grounded), no fall damage. Off an
    ///   edge the slide ends and HeroFallService's normal fall begins from there.
    /// - Body state: BS_STAND while sliding (OpenGothic: BS_NONE for S_SLIDE/S_SLIDEB) - VR: VRHeroMovement.
    /// Not checked (no slide, the jump allowed): climbing, transformed (the puppet stands on any slope - its own guild
    /// isn't applied), no gravity or water, in the air, lying after a fall flat, down or busy (sitting, mobs).
    /// Not saved: a loaded game starts standing.
    /// </summary>
    public class HeroSlideService
    {
        [Inject] private readonly NpcService _npcService;
        [Inject] private readonly LedgeService _ledgeService;
        [Inject] private readonly HeroFallService _heroFallService;

        private readonly SlopeSlideState _state = new();
        // Why the hero isn't checked right now (logged when it changes), null = checked.
        private string _holdReason;

        public bool IsSliding => _state.IsSliding;

        /// <summary>
        /// World m/s along the slope - zero while not sliding.
        /// </summary>
        public Vector3 Velocity => _state.IsSliding ? _state.Velocity : Vector3.zero;

        /// <summary>
        /// The ground under the feet is too steep to jump from (no debounce: also before a slide begins). Without it
        /// the hero climbed any slope by jumping again and again.
        /// </summary>
        public bool IsTakeOffBlocked => _holdReason == null && _state.IsSteepGround;

        public HeroSlideService()
        {
            GlobalEventDispatcher.LoadGameStart.AddListener(ResetAll);
            GlobalEventDispatcher.WorldSceneLoaded.AddListener(ResetAll);
        }

        /// <summary>
        /// S_SLIDE when the body faces where it slides, S_SLIDEB when it slides backwards.
        /// </summary>
        public string GetAnimation(Vector3 facing)
        {
            return SlopeSlideDomain.GetAnimation(_state.Velocity, facing);
        }

        /// <summary>
        /// One frame's measurement of the player's body (the same sample HeroFallService gets).
        /// </summary>
        public void Tick(in HeroFallSample sample)
        {
            var hero = _npcService.GetHeroContainer();
            if (hero?.Props == null)
                return;

            var holdReason = GetHoldReason(hero, sample);
            if (holdReason != null)
            {
                Hold(sample.FeetPosition, holdReason);
                return;
            }
            _holdReason = null;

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
        public void OnTeleported(Vector3 feetPosition)
        {
            Hold(feetPosition, "teleported");
        }

        /// <summary>
        /// Why the hero isn't checked now, null if he is.
        /// </summary>
        private string GetHoldReason(NpcContainer hero, in HeroFallSample sample)
        {
            if (sample.IsClimbing)
                return "climbing";
            if (sample.IsTransformed)
                return "transformed";
            if (sample.Gravity <= 0f)
                return "no gravity (swimming, diving)";
            if (sample.IsJumping)
                return "jumping";
            if (_heroFallService.IsLyingAfterFall)
                return "lying after a fall";

            var ai = hero.Vob?.AiHuman;
            if (ai != null && ai.WaterLevel != (int)ZenGineConst.WaterLevel.Normal)
                return "in water";

            return hero.Props.BodyState is VmGothicEnums.BodyState.BsStand or VmGothicEnums.BodyState.BsWalk
                or VmGothicEnums.BodyState.BsRun or VmGothicEnums.BodyState.BsSneak
                ? null
                : $"body state {hero.Props.BodyState}";
        }

        private void Hold(Vector3 feet, string reason)
        {
            var speed = _state.Velocity.magnitude;
            if (SlopeSlideDomain.Hold(_state, feet))
                LogEnd(reason, feet, speed);
            else if (reason != _holdReason)
                Logger.LogEditor($"[HeroSlide] Not checked: {reason}", LogCat.Npc);
            _holdReason = reason;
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
            _holdReason = null;
        }
    }
}
