using Gothic.Core.Const;
using Gothic.Core.Domain.Movement;
using Gothic.Core.Logging;
using Gothic.Core.Models.Movement;
using Gothic.Core.Models.Vm;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Adapters.Npc
{
    /// <summary>
    /// An NPC's slide down a steep slope (SlopeSlideDomain, the guild's SLIDE_ANGLE), worker of NpcJumpFall: going down
    /// or across ground steeper than it slides the NPC down with S_SLIDE / S_SLIDEB, BS_STAND, until walkable ground,
    /// a block, or an edge (NpcJumpFall's fall takes over with the slide's speed). Walking up such a slope stays
    /// walking (ours - Gothic stops it like at a wall): waypoint routes over steep ground don't loop between walking up
    /// and sliding down.
    /// Moves the body itself (a wall ray ahead, held on the ground below) - NpcJumpFall decides the state.
    /// </summary>
    public class NpcSlopeSlide
    {
        // A wall ray hit with a normal.y above this (~80 deg) is the rising slope beside it, not a wall.
        private const float _wallMaxNormalY = 0.17f;

        private readonly NpcMoveBody _body;
        private readonly SlopeSlideState _state = new();
        private string _animationName;

        public NpcSlopeSlide(NpcMoveBody body)
        {
            _body = body;
        }

        /// <summary>
        /// Not checked (can't move, far from the hero) or walking up the slope: the steep time starts again.
        /// </summary>
        public void Hold()
        {
            SlopeSlideDomain.Hold(_state, _body.Feet);
        }

        /// <summary>
        /// Stands still: the steep time starts again, a block stays (SlopeSlideDomain.Rest).
        /// </summary>
        public void Rest()
        {
            SlopeSlideDomain.Rest(_state, _body.Feet);
        }

        /// <summary>
        /// Steep ground under a moving NPC long enough: the slide begins (the body taken, its animation playing) - not
        /// while it walks up the slope. moved: its horizontal move this frame.
        /// </summary>
        public bool TryStart(RaycastHit ground, Vector3 moved)
        {
            if (SlopeSlideDomain.IsMovingUphill(moved, ground.normal))
            {
                Hold();
                return false;
            }

            if (SlopeSlideDomain.Tick(_state, _body.Feet, true, ground.normal, _body.Rules,
                    NpcMoveBody.Gravity, Time.deltaTime) != SlopeSlideEvent.Started)
                return false;

            _body.Npc.Props.BodyState = VmGothicEnums.BodyState.BsStand;
            _body.TakeOver();
            _animationName = null;
            PlayAnimation();

            Logger.Log($"[NpcJumpFall] {_body.Name} slides down a {_state.GroundAngle:F0} deg slope (SLIDE_ANGLE " +
                       $"{_body.Rules.SlideAngle:F0}).", LogCat.Ai);
            return true;
        }

        /// <summary>
        /// Down the slope at the slide's speed, along walls, held on the ground below. None: it slides on. Stopped /
        /// Blocked: it stands (logged). LostGround: off an edge, it's moved there and falls on with fallVelocity (a
        /// fall from here - the slide itself is no drop).
        /// </summary>
        public SlopeSlideEvent Tick(out Vector3 fallVelocity)
        {
            fallVelocity = Vector3.zero;
            var dt = Time.deltaTime;
            var position = _body.Transform.position;
            var move = _state.Velocity * dt;
            var moveH = new Vector3(move.x, 0f, move.z);
            // Against a wall: the slide gets nowhere and ends as blocked. Across a slope the ray may hit the slope
            // rising beside the NPC - only near-vertical hits are walls.
            if (moveH.sqrMagnitude > 0f && Physics.Raycast(position, moveH.normalized, out var wall,
                    moveH.magnitude + NpcMoveBody.WallLookAhead, 1 << Constants.DefaultLayer,
                    QueryTriggerInteraction.Ignore) && wall.normal.y <= _wallMaxNormalY)
                move = Vector3.zero;

            var next = position + move;
            if (!_body.TryGetGround(next, out var ground))
            {
                fallVelocity = _state.Velocity;
                Hold();
                StopAnimation();
                Logger.Log($"[NpcJumpFall] {_body.Name} slides off an edge.", LogCat.Ai);
                _body.Transform.position = next;
                return SlopeSlideEvent.LostGround;
            }

            _body.Transform.position = ground.point + Vector3.up * _body.RestHeight;
            var slideEvent = SlopeSlideDomain.Tick(_state, ground.point, true, ground.normal, _body.Rules,
                NpcMoveBody.Gravity, dt);
            if (slideEvent != SlopeSlideEvent.None)
            {
                LogEnd(slideEvent == SlopeSlideEvent.Blocked ? "blocked" : "walkable ground");
                return slideEvent;
            }

            PlayAnimation();
            return SlopeSlideEvent.None;
        }

        /// <summary>
        /// The NPC can't move any more: the slide ends at once (logged).
        /// </summary>
        public void Stop(string reason)
        {
            Hold();
            LogEnd(reason);
        }

        public void StopAnimation()
        {
            if (_animationName != null)
                _body.Animations.StopAnimation(_animationName);
            _animationName = null;
        }

        /// <summary>
        /// S_SLIDE facing downhill, S_SLIDEB backwards (S_SLIDE if the model has no S_SLIDEB) - again when the
        /// direction changed or Npc_ClearAIQueue stopped it.
        /// </summary>
        private void PlayAnimation()
        {
            var animationName = SlopeSlideDomain.GetAnimation(_state.Velocity, _body.Transform.forward,
                _body.HasTrack(DaedalusConst.AniSlideBack), _body.HasTrack(DaedalusConst.AniSlide));
            if (animationName == null)
                return;

            var animations = _body.Animations;
            if (animationName == _animationName && animations.IsPlaying(animationName))
                return;

            StopAnimation();
            _animationName = animationName;
            animations.PlayAnimation(animationName);
        }

        private void LogEnd(string reason)
        {
            Logger.Log($"[NpcJumpFall] {_body.Name} slide ended ({reason}) after " +
                       $"{SlopeSlideDomain.GetSlidDistance(_state, _body.Feet):F1} m.", LogCat.Ai);
        }
    }
}
