using Gothic.Core.Logging;
using Gothic.Core.Models.Npc;
using Gothic.Core.Services.Npc;
using Gothic.VR.Interaction.Ports;
using Gothic.VR.Services;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;
using Melee = Gothic.VR.VRConstants.Melee;
using Object = UnityEngine.Object;

namespace Gothic.VR.Domain.Player
{
    /// <summary>
    /// Gothic's jump back in VR, owned by VRHeroBlockService: in a fight (fists or a weapon drawn) the jump button
    /// with the move stick pulled straight back slides the hero back along the ground instead of jumping. How far and
    /// how long is his fight mode's jump back animation (FightService.TryStartHeroJumpBack) - melee hits from the
    /// front miss meanwhile. Only straight back: a sideways push stays a normal jump. After a jump back its cooldown
    /// runs: a press with the stick back does nothing then, neither a jump back nor a jump.
    /// The slide stops early - and its defence with it - when movement gets locked (dialog, cutscene), the rig
    /// climbs, is teleported or leaves the ground (no sliding off a ledge).
    /// </summary>
    public class VrHeroJumpBackDomain : IVrJumpBackHandler
    {
        [Inject] private readonly VRPlayerService _vrPlayerService;
        [Inject] private readonly IVrInput _vrInput;
        [Inject] private readonly FightService _fightService;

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
            // IVrRig is a MonoBehaviour: Unity's null check, not ?.
            var rig = _vrPlayerService.Rig;
            if (rig as Object == null)
                return;
            if (!ReferenceEquals(rig, _rig))
                AttachTo(rig);

            if (!IsJumpingBack)
                return;

            var controller = rig.CharacterController;
            if (!rig.MovementEnabled || rig.IsClimbing || !rig.IsGrounded || controller == null || !controller.enabled)
            {
                Stop("movement locked, climbing or in the air");
                return;
            }

            // Fast at first, slowing down to a stop: start speed * duration / 2 = the animation's distance.
            var deltaTime = Mathf.Min(Time.deltaTime, _duration - _time);
            var speed = _startSpeed * (1f - (_time + deltaTime * 0.5f) / _duration);
            _time += deltaTime;
            controller.Move(_direction * (speed * deltaTime));
        }

        public bool TryJumpBack()
        {
            // A press during the jump back is used up - no jump out of it.
            if (IsJumpingBack)
                return true;
            if (_rig as Object == null || !_rig.MovementEnabled || !_rig.IsGrounded || _rig.IsClimbing ||
                !IsStickPulledBack())
                return false;

            var forward = Vector3.ProjectOnPlane(_rig.Head.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.0001f)
                return false;
            var start = _fightService.TryStartHeroJumpBack(forward.normalized, out var jumpBack);
            if (start != HeroJumpBackStart.Started)
                return start == HeroJumpBackStart.OnCooldown;

            _direction = -forward.normalized;
            _duration = jumpBack.Seconds;
            _time = 0f;
            _startSpeed = 2f * jumpBack.Meters / jumpBack.Seconds;
            Logger.Log($"[VrHeroJumpBack] Slides {jumpBack.Meters:F2} m back in {jumpBack.Seconds:F2} s", LogCat.VR);
            return true;
        }

        /// <summary>
        /// A new player rig (scene reload) is asked for its jump presses. A slide of the old one ends.
        /// </summary>
        private void AttachTo(IVrRig rig)
        {
            if (_rig as Object != null)
                _rig.Teleported -= OnTeleported;
            if (IsJumpingBack)
                Stop("new player rig");

            _rig = rig;
            rig.SetJumpBackHandler(this);
            rig.Teleported += OnTeleported;
        }

        private void OnTeleported(Vector3 position)
        {
            if (IsJumpingBack)
                Stop("teleported");
        }

        private void Stop(string reason)
        {
            _time = _duration;
            _fightService.EndHeroJumpBack();
            Logger.Log($"[VrHeroJumpBack] Stops early: {reason}", LogCat.VR);
        }

        private bool IsStickPulledBack()
        {
            var stick = _vrInput.GetThumbstick(_vrInput.ControlLayout.MoveSide);
            return stick.y <= -Melee.JumpBackMinStick &&
                   Mathf.Abs(stick.x) <= -stick.y * Mathf.Tan(Melee.JumpBackMaxStickAngle * Mathf.Deg2Rad);
        }
    }
}
