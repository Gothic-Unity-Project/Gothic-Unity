using Gothic.Core.Logging;
using Gothic.Core.Services.Npc;
using Gothic.VR.Interaction.Ports;
using Gothic.VR.Services;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Domain.Player
{
    /// <summary>
    /// Gothic's jump back in VR, owned by VRHeroBlockService: in a fight (fists or a weapon drawn) the jump button
    /// with the move stick pulled straight back slides the hero back along the ground instead of jumping. How far and
    /// how long is his fight mode's jump back animation (FightService.TryStartHeroJumpBack) - melee hits from the
    /// front miss meanwhile. Only straight back: a sideways push stays a normal jump.
    /// </summary>
    public class VrHeroJumpBackDomain : IVrJumpBackHandler
    {
        [Inject] private readonly VRPlayerService _vrPlayerService;
        [Inject] private readonly IVrInput _vrInput;
        [Inject] private readonly FightService _fightService;

        // The stick counts as pulled back from this far down, within this angle of straight back.
        private const float _minStickBack = 0.6f;
        private const float _maxStickAngle = 30f;

        private IVrRig _rig;
        private Vector3 _direction;
        private float _startSpeed;
        private float _duration;
        private float _time;

        private bool IsJumpingBack => _time < _duration;

        /// <summary>
        /// Every frame (VRHeroBlock): asks for the jump presses of the current rig, moves the hero while he jumps back.
        /// </summary>
        public void Tick()
        {
            // A new player rig (scene reload) is asked for its jump presses again. IVrRig is a MonoBehaviour: Unity's
            // null check, not ?.
            var rig = _vrPlayerService.Rig;
            if (rig as Object == null)
                return;
            if (!ReferenceEquals(rig, _rig))
            {
                _rig = rig;
                _time = _duration = 0f;
                rig.SetJumpBackHandler(this);
            }

            if (!IsJumpingBack)
                return;

            // Fast at first, slowing down to a stop: start speed * duration / 2 = the animation's distance.
            var deltaTime = Mathf.Min(Time.deltaTime, _duration - _time);
            var speed = _startSpeed * (1f - (_time + deltaTime * 0.5f) / _duration);
            _time += deltaTime;
            var controller = rig.CharacterController;
            if (controller != null && controller.enabled)
                controller.Move(_direction * (speed * deltaTime));
        }

        public bool TryJumpBack()
        {
            // A press during the jump back is used up - no jump out of it.
            if (IsJumpingBack)
                return true;
            if (_rig as Object == null || !_rig.IsGrounded || _rig.IsClimbing || !IsStickPulledBack())
                return false;

            var forward = Vector3.ProjectOnPlane(_rig.Head.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.0001f ||
                !_fightService.TryStartHeroJumpBack(forward.normalized, out var meters, out var seconds))
                return false;

            _direction = -forward.normalized;
            _duration = seconds;
            _time = 0f;
            _startSpeed = 2f * meters / seconds;
            Logger.Log($"[VrHeroJumpBack] Slides {meters:F2} m back in {seconds:F2} s", LogCat.VR);
            return true;
        }

        private bool IsStickPulledBack()
        {
            var stick = _vrInput.GetThumbstick(_vrInput.ControlLayout.MoveSide);
            return stick.y <= -_minStickBack &&
                   Mathf.Abs(stick.x) <= -stick.y * Mathf.Tan(_maxStickAngle * Mathf.Deg2Rad);
        }
    }
}
