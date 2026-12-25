using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Npc;
using UnityEngine;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Npc
{
    /// <summary>
    /// A walking or running NPC gets past what blocks it, like the engine (OpenGothic MoveAlgo::onMoveFailed and
    /// Npc::tryJump): every few tenths of a second its progress is compared with its walk animation's speed. Blocked,
    /// it probes once (INpcWalkProbe.TryGetObstacleAhead) and then
    /// - glancing off it (the obstacle's normal at least 0.4 sideways): walks along it, turned 5..35 degrees to a free
    ///   side, without turning to its goal for 1.5 s (the engine's bounce); no samples while it turns into the slide;
    /// - head-on: climbs it with JumpUpLow/JumpUpMid if its goto hint allows it (Way, Enemy) and the ledge is in
    ///   reach, else walks around it like above; AI_GotoNextFP's walk ends (the engine's clearGoTo);
    /// - no free side, or blocked again and again at one spot: stops. It stands there while the same kind of walk
    ///   still wants to go the same way (Held) - no teleport, like the engine;
    /// - nothing in front (the probe sees the world and solid vobs only - another NPC, deep water): walks on as before;
    /// - a closed door right ahead (its leaf doesn't block the walk, a probe a few times a second sees it): stops there
    ///   like at a wall and says so once per door (Door) - the caller sends PERC_MOVEMOB, the scripts open it. It walks
    ///   again once the door is open.
    /// A stateless rule set, its state passed in (NpcWalkBlock on the NPC); the caller turns and stops the NPC.
    /// Logs once per block. Not saved.
    /// </summary>
    public static class NpcWalkObstacleDomain
    {
        public enum Step
        {
            // Walk on, steering to the goal.
            Free,
            // Walk on along the obstacle: turn to NpcWalkBlock.SlideDirection instead of the goal.
            Sliding,
            // NpcJumpFall took over (a climb) - the walk waits for it.
            Climbing,
            // Can't get past: stand (or end the walk) while Held says so.
            Stopped,
            // Stopped at a closed door (NpcWalkBlock.StopDoor) for the first time in a while: like Stopped, and the
            // engine's PERC_MOVEMOB is due (NpcAiService.PerceiveDoorInTheWay).
            Door
        }

        // Progress is sampled this often while the walk loop plays.
        public const float SampleSeconds = 0.3f;
        // A gap longer than this between two ticks: the NPC didn't walk meanwhile, the sampling starts over.
        private const float _gapSeconds = 0.25f;
        // Blocked: less than this part of the walk animation's way in a sample.
        public const float MinProgress = 0.3f;
        // Slower walk loops don't count (turning on the spot, blending).
        private const float _minSpeed = 0.1f;

        // How far ahead the probe looks for the obstacle, and how far a side must be free to walk along it.
        private const float _probeDistance = 0.6f;
        private const float _freeSideDistance = 0.8f;
        // The engine's glancing threshold: |dot(side, normal)| at least this.
        public const float GlancingThreshold = 0.4f;
        // The engine's bounce: 5..35 degrees to either side, held 1.5 s.
        private const int _slideMinAngle = 5;
        private const int _slideMaxAngle = 35;
        private const int _slideAngleStep = 5;
        private const float _slideSeconds = 1.5f;
        // A new slide first turns (up to 35 deg) and speeds up again: no progress samples meanwhile.
        public const float SlideSettleSeconds = 0.5f;
        private const float _unknownBlockLogSeconds = 8f;

        // A door ahead: probed this often, this far (a running NPC's way until the next probe), and the NPC stops this
        // close to its leaf - the engine's collision with the door.
        private const float _doorProbeSeconds = 0.25f;
        private const float _doorProbeDistance = 1.6f;
        private const float _doorReachDistance = 0.7f;
        // The leaf must still be in front (cos 45 deg): the NPC may have turned away since the last probe.
        private const float _doorAheadMinDot = 0.7f;
        // A door it stopped at stops it again (without a new PERC_MOVEMOB) only after this.
        private const float _doorEventSeconds = 10f;

        // Blocked this many times within this distance of the first block and this time: gives up there.
        public const int MaxTries = 3;
        private const float _sameSpotDistance = 1.5f;
        private const float _triesSeconds = 8f;

        // Stopped: held while the NPC stands this close to the stop and wants to go within this angle of the same
        // way, for at most this long (then it tries again - a blocking NPC may have gone).
        private const float _heldDistance = 0.5f;
        private const float _heldAngle = 30f;
        public const float HeldSeconds = 10f;

        /// <summary>
        /// A progress sample is due: the caller needs the walk animation's speed for Tick (else any value).
        /// </summary>
        public static bool IsSampleDue(NpcWalkBlock state, float now)
        {
            return now - state.LastTickTime > _gapSeconds || now - state.SampleTime >= SampleSeconds;
        }

        /// <summary>
        /// One frame of a walk or run. probe: what the NPC sees ahead, jumpFall: its climbs. position: the NPC's root,
        /// forward: its heading, toGoal: horizontal direction to where it walks, speed: the walk animation's horizontal
        /// speed (m/s, only read when IsSampleDue).
        /// </summary>
        public static Step Tick(NpcWalkBlock state, INpcWalkProbe probe, INpcJumpFall jumpFall, NpcGoToHint hint,
            NpcContainer npc, Vector3 position, Vector3 forward, Vector3 toGoal, float speed, float now)
        {
            if (now - state.LastTickTime > _gapSeconds)
                StartSampling(state, position, now);
            state.LastTickTime = now;

            if (IsHeld(state, hint, position, toGoal, now))
                return Step.Stopped;

            if (TryReachClosedDoor(state, probe, position, forward, toGoal, now))
                return StopAtDoor(state, hint, npc, position, toGoal, now);

            var current = state.IsSliding(now) ? Step.Sliding : Step.Free;
            if (now < state.SettleUntil)
                StartSampling(state, position, now);
            if (now - state.SampleTime < SampleSeconds)
                return current;

            var elapsed = now - state.SampleTime;
            var moved = Flat(position - state.SamplePosition).magnitude;
            StartSampling(state, position, now);
            if (speed < _minSpeed || moved >= speed * elapsed * MinProgress)
                return current;

            return OnBlocked(state, probe, jumpFall, hint, npc, position, Flat(forward), toGoal, now);
        }

        /// <summary>
        /// The NPC gave up here on the same kind of walk and still wants to go the same way: it keeps standing. A stop
        /// on a walk that may not climb doesn't hold a fight's run that may.
        /// </summary>
        public static bool IsHeld(NpcWalkBlock state, NpcGoToHint hint, Vector3 position, Vector3 toGoal, float now)
        {
            if (now >= state.StopUntil || hint != state.StopHint)
                return false;
            // The door it stopped at was opened (by itself, another NPC, the hero).
            if (state.StopDoor != null && !state.StopDoor.IsClosedDoor())
                return false;

            var goal = Flat(toGoal);
            return Flat(position - state.StopPosition).magnitude <= _heldDistance &&
                   (goal.sqrMagnitude < 0.0001f || Vector3.Angle(goal, state.StopDirection) <= _heldAngle);
        }

        /// <summary>
        /// A closed door is right ahead, closer than the goal. The engine's walk collides with the door leaf; ours
        /// passes through it, so it looks for doors a few times a second (one ray) and stops in front of a closed one.
        /// </summary>
        private static bool TryReachClosedDoor(NpcWalkBlock state, INpcWalkProbe probe, Vector3 position,
            Vector3 forward, Vector3 toGoal, float now)
        {
            if (now >= state.NextDoorProbeTime)
            {
                state.NextDoorProbeTime = now + _doorProbeSeconds;
                state.DoorAhead = probe.TryGetDoorAhead(Flat(forward), _doorProbeDistance, out var door, out var point)
                    ? door
                    : null;
                state.DoorAheadPoint = point;
            }

            if (state.DoorAhead == null || !state.DoorAhead.IsClosedDoor())
                return false;

            // A goal before the door (a waypoint in front of it) doesn't need it opened.
            var toDoor = Flat(state.DoorAheadPoint - position);
            var distance = toDoor.magnitude;
            return distance <= _doorReachDistance && distance < Flat(toGoal).magnitude &&
                   (distance < 0.0001f || Vector3.Dot(toDoor / distance, Flat(forward).normalized) >= _doorAheadMinDot);
        }

        /// <summary>
        /// Stands at the closed door like at a wall it can't get past; Door the first time in a while (the caller sends
        /// PERC_MOVEMOB), else Stopped.
        /// </summary>
        private static Step StopAtDoor(NpcWalkBlock state, NpcGoToHint hint, NpcContainer npc, Vector3 position,
            Vector3 toGoal, float now)
        {
            var door = state.DoorAhead;
            var isNewEvent = door != state.StopDoor || now >= state.DoorEventUntil;
            // Logged by the caller (NpcAiService.PerceiveDoorInTheWay), once per door event.
            Stop(state, hint, npc, position, toGoal, now, null);
            state.StopDoor = door;
            if (!isNewEvent)
                return Step.Stopped;

            state.DoorEventUntil = now + _doorEventSeconds;
            return Step.Door;
        }

        /// <summary>
        /// The engine climbs obstacles only on the way to a waypoint, a point or an enemy (onMoveFailed).
        /// </summary>
        public static bool CanClimb(NpcGoToHint hint)
        {
            return hint is NpcGoToHint.Way or NpcGoToHint.Enemy;
        }

        /// <summary>
        /// The engine's glancing hit (onMoveFailed): the obstacle's normal points at least GlancingThreshold sideways
        /// of the move. Its sign says which side: positive turns right (clockwise seen from above).
        /// </summary>
        public static float GetSideways(Vector3 forward, Vector3 normal)
        {
            var side = Vector3.Cross(Vector3.up, Flat(forward).normalized);
            return Vector3.Dot(side, Flat(normal));
        }

        private static Step OnBlocked(NpcWalkBlock state, INpcWalkProbe probe, INpcJumpFall jumpFall,
            NpcGoToHint hint, NpcContainer npc, Vector3 position, Vector3 forward, Vector3 toGoal, float now)
        {
            if (forward.sqrMagnitude < 0.0001f)
                return Step.Free;
            forward.Normalize();

            // Nothing we could get past: walk on like before (the engine turns away from an NPC - we don't see it).
            var hasObstacle = probe.TryGetObstacleAhead(forward, _probeDistance, out var normal);
            if (!hasObstacle)
            {
                if (now >= state.NextUnknownBlockLogTime)
                {
                    state.NextUnknownBlockLogTime = now + _unknownBlockLogSeconds;
                    Logger.Log($"[NpcWalk] {GetName(npc)} blocked -> walks on (nothing in front: an NPC, deep water?)",
                        LogCat.Ai);
                }
                return state.IsSliding(now) ? Step.Sliding : Step.Free;
            }

            if (now >= state.TriesUntil || Flat(position - state.TriesOrigin).magnitude > _sameSpotDistance)
            {
                state.Tries = 0;
                state.TriesOrigin = position;
            }
            state.Tries++;
            state.TriesUntil = now + _triesSeconds;
            if (state.Tries > MaxTries)
                return Stop(state, hint, npc, position, toGoal, now, $"no way past after {MaxTries} tries");

            var sideways = GetSideways(forward, normal);
            var isHeadOn = Mathf.Abs(sideways) < GlancingThreshold;

            if (isHeadOn && CanClimb(hint) && jumpFall.TryStartClimb(forward, out var height))
            {
                state.SlideUntil = float.MinValue;
                Logger.Log($"[NpcWalk] {GetName(npc)} blocked -> climbs {height:F2} m", LogCat.Ai);
                return Step.Climbing;
            }

            if (isHeadOn && hint == NpcGoToHint.NextFp)
                return Stop(state, hint, npc, position, toGoal, now, "the way to the next free point is blocked");

            if (TryFindFreeSide(probe, forward, sideways, out var slideDirection, out var angle))
            {
                state.SlideDirection = slideDirection;
                state.SlideUntil = now + _slideSeconds;
                state.SettleUntil = now + SlideSettleSeconds;
                Logger.Log($"[NpcWalk] {GetName(npc)} blocked -> slides {angle:+0;-0} deg " +
                           $"({(isHeadOn ? "head-on" : "glancing")})", LogCat.Ai);
                return Step.Sliding;
            }

            var reason = !isHeadOn ? "no free side"
                : CanClimb(hint) ? "too high or no climb animation, no free side"
                : "no climbing on this walk, no free side";
            return Stop(state, hint, npc, position, toGoal, now, reason);
        }

        /// <summary>
        /// The engine's bounce: 5..35 degrees to either side, first towards the side the obstacle's normal points to,
        /// the first direction free for a short way wins.
        /// </summary>
        private static bool TryFindFreeSide(INpcWalkProbe probe, Vector3 forward, float sideways,
            out Vector3 direction, out int angle)
        {
            var firstSign = sideways < 0f ? -1 : 1;
            for (var i = _slideMinAngle; i <= _slideMaxAngle; i += _slideAngleStep)
            {
                for (var side = 0; side < 2; side++)
                {
                    angle = side == 0 ? i * firstSign : -i * firstSign;
                    direction = Quaternion.AngleAxis(angle, Vector3.up) * forward;
                    if (!probe.TryGetObstacleAhead(direction, _freeSideDistance, out _))
                        return true;
                }
            }

            direction = forward;
            angle = 0;
            return false;
        }

        private static Step Stop(NpcWalkBlock state, NpcGoToHint hint, NpcContainer npc, Vector3 position,
            Vector3 toGoal, float now, string reason)
        {
            state.StopHint = hint;
            state.SlideUntil = float.MinValue;
            state.Tries = 0;
            state.StopUntil = now + HeldSeconds;
            state.StopPosition = position;
            var goal = Flat(toGoal);
            state.StopDirection = goal.sqrMagnitude > 0.0001f ? goal.normalized : Vector3.forward;
            state.StopDoor = null;
            if (reason != null)
                Logger.Log($"[NpcWalk] {GetName(npc)} blocked -> stops ({reason})", LogCat.Ai);
            return Step.Stopped;
        }

        private static string GetName(NpcContainer npc)
        {
            return npc?.Instance?.GetName(NpcNameSlot.Slot0) ?? "NPC";
        }

        private static void StartSampling(NpcWalkBlock state, Vector3 position, float now)
        {
            state.SampleTime = now;
            state.SamplePosition = position;
        }

        private static Vector3 Flat(Vector3 vector)
        {
            return new Vector3(vector.x, 0f, vector.z);
        }
    }
}
