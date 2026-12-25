using Gothic.Core.Const;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Npc;
using UnityEngine;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Npc.Actions.AnimationActions
{
    /// <summary>
    /// AI_Flee: runs a few meters away from the enemy (Action.Instance0) - ZS_Flee_Loop
    /// issues it again every loop, so the NPC keeps running while the fear lasts. Without it, scared NPCs stood still.
    /// A fleeing NPC doesn't run into walls or off cliffs: it takes the direction closest to straight away that is free
    /// of walls and of drops deeper than FALLDOWN_HEIGHT (NpcFallDomain). If its run still leads to such an edge (the
    /// arc while it turns away from the enemy), it stops there and turns on the spot. Cornered, it stays where it is.
    /// Before, it ran straight away from the enemy - off the cliffs next to the Old Camp to its death.
    /// </summary>
    public class Flee : AbstractWalkAnimationAction2
    {
        private const float _fleeDistance = 6f;
        private const float _maxSeconds = 3f;
        // The first direction that gets the NPC at least this far is taken.
        private const float _escapeDistance = 2f;
        // Less than this in every direction: cornered.
        private const float _minRunDistance = 1f;
        // The run ends this far in front of a wall.
        private const float _wallMargin = 0.5f;
        // While running, a deep drop this close ahead stops the NPC until it faces safe ground again. The run's
        // destination stays at least this far from a drop, too.
        private const float _edgeStopDistance = 1f;
        // Held at an edge and facing the destination this closely: turning won't help, the step ends.
        private const float _facingDestinationAngle = 10f;
        // Cornered, the NPC waits this long before ZS_Flee_Loop asks again (each ask probes every direction).
        private const float _corneredWaitSeconds = 0.5f;
        private const float _logInterval = 5f;
        // Straight away first, then the free direction closest to it - never back towards the enemy.
        private static readonly float[] _escapeAngles = { 0f, 45f, -45f, 90f, -90f, 135f, -135f };
        // Walls: the world mesh and static vobs (the Default layer).
        private static readonly int _wallLayers = 1 << Constants.DefaultLayer;

        // ZS_Flee_Loop asks again every half second when the NPC is cornered, and an NPC can stop at a ragged edge
        // more than once per step - both are logged every few seconds only (real time: Time.time restarts with every
        // play session in the editor, a static doesn't).
        private static float _nextCorneredLogTime;
        private static float _nextEdgeLogTime;

        private Vector3 _destination;
        private float _startTime;
        private bool _isHeldAtEdge;
        private bool _isCornered;

        public Flee(AnimationAction action, NpcContainer npcContainer) : base(action, npcContainer)
        {
        }

        public override void Start()
        {
            _startTime = Time.time;
            var position = NpcGo.transform.position;
            var enemyGo = Action.Instance0?.GetUserData()?.Go;
            var away = enemyGo != null ? position - enemyGo.transform.position : -NpcGo.transform.forward;
            away.y = 0f;
            if (away.sqrMagnitude < 0.0001f)
                away = -NpcGo.transform.forward;

            if (!TryGetEscapeDestination(position, away.normalized, out _destination))
            {
                if (Time.realtimeSinceStartup >= _nextCorneredLogTime)
                {
                    _nextCorneredLogTime = Time.realtimeSinceStartup + _logInterval;
                    Logger.Log($"[Flee] {NpcInstance.GetName(NpcNameSlot.Slot0)} is cornered (walls or deep drops " +
                               "all around) - stays where it is.", LogCat.Ai);
                }
                _isCornered = true;
                return;
            }

            base.Start();
        }

        protected override Vector3 GetWalkDestination()
        {
            return _destination;
        }

        // Like the engine (GT_Flee): an obstacle is walked around, never climbed.
        protected override NpcGoToHint GoToHint => NpcGoToHint.Flee;

        /// <summary>
        /// Can't get past a low obstacle (a crate, a rock below the wall ray): it stops, the next step looks for a way
        /// again. (With the flee PR #592 it waits like a cornered one.)
        /// </summary>
        protected override void OnBlockedByObstacle()
        {
            StopWalk();
            _startTime = Time.time;
        }

        public override void Tick()
        {
            if (_isCornered)
            {
                IsFinishedFlag = Time.time - _startTime >= _corneredWaitSeconds;
                return;
            }

            if (!IsFinishedFlag && Time.time - _startTime > _maxSeconds)
            {
                StopWalk();
                IsFinishedFlag = true;
                return;
            }

            if (!IsFinishedFlag && !IsJumpingOrFalling && HoldAtEdge())
                return;

            base.Tick();
        }

        protected override void OnDestinationReached()
        {
            base.OnDestinationReached();
            IsFinishedFlag = true;
        }

        /// <summary>
        /// Straight away from the enemy, or the free direction closest to it. False if every direction ends within a
        /// meter at a wall or a deep drop.
        /// </summary>
        private bool TryGetEscapeDestination(Vector3 position, Vector3 away, out Vector3 destination)
        {
            var bestDistance = 0f;
            var bestDirection = away;
            foreach (var angle in _escapeAngles)
            {
                var direction = Quaternion.Euler(0f, angle, 0f) * away;
                var distance = GetFreeRunDistance(position, direction);
                if (distance <= bestDistance)
                    continue;

                bestDistance = distance;
                bestDirection = direction;
                if (distance >= _escapeDistance)
                    break;
            }

            destination = position + bestDirection * bestDistance;
            return bestDistance >= _minRunDistance;
        }

        /// <summary>
        /// How far the NPC gets in this direction, up to the flee distance: short of a wall, and only over ground
        /// without a deep drop, keeping a meter from it (the drop lies somewhere in the meter after the last ground).
        /// </summary>
        private float GetFreeRunDistance(Vector3 position, Vector3 direction)
        {
            var distance = _fleeDistance;
            if (Physics.Raycast(position, direction, out var wall, _fleeDistance, _wallLayers,
                    QueryTriggerInteraction.Ignore))
                distance = Mathf.Max(0f, wall.distance - _wallMargin);

            var safeDistance = NpcFallDomain.GetSafeRunDistance(GameStateService.GuildValues, NpcContainer, position,
                RestHeight, direction, distance);
            return safeDistance < distance ? Mathf.Max(0f, safeDistance - _edgeStopDistance) : distance;
        }

        /// <summary>
        /// A deep drop right ahead: stand and turn towards the destination until the ground ahead is safe, then run on.
        /// If the edge is still ahead when the NPC faces the destination, the step ends. True while held.
        /// </summary>
        private bool HoldAtEdge()
        {
            var npcTransform = NpcGo.transform;
            var safeAhead = NpcFallDomain.GetSafeRunDistance(GameStateService.GuildValues, NpcContainer,
                npcTransform.position, RestHeight, npcTransform.forward, _edgeStopDistance);
            if (safeAhead >= _edgeStopDistance)
            {
                if (_isHeldAtEdge)
                {
                    _isHeldAtEdge = false;
                    StartWalk();
                }
                return false;
            }

            if (!_isHeldAtEdge)
            {
                _isHeldAtEdge = true;
                StopWalk();
                if (Time.realtimeSinceStartup >= _nextEdgeLogTime)
                {
                    _nextEdgeLogTime = Time.realtimeSinceStartup + _logInterval;
                    Logger.Log($"[Flee] {NpcInstance.GetName(NpcNameSlot.Slot0)} stops at an edge and turns away.",
                        LogCat.Ai);
                }
            }

            var toDestination = _destination - npcTransform.position;
            toDestination.y = 0f;
            if (toDestination.sqrMagnitude < 0.0001f ||
                Vector3.Angle(npcTransform.forward, toDestination) < _facingDestinationAngle)
            {
                // The way to the destination leads over the edge now: ZS_Flee_Loop's next step looks again.
                IsFinishedFlag = true;
                return true;
            }

            HandleRotation();
            return true;
        }
    }
}
