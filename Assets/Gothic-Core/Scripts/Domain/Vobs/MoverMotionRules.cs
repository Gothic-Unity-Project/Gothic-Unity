using System;
using Gothic.Core.Const;
using Gothic.Core.Models.Vm;
using UnityEngine;
using ZenKit.Vobs;

namespace Gothic.Core.Domain.Vobs
{
    /// <summary>
    /// How a zCMover moves, like the engine (OpenGothic common/world/triggers/movetrigger.cpp): the time of a segment,
    /// its speed curve, the moverState the scripts read, and which move a save game continues. Pure: the MoverAdapter
    /// runs the moves (coroutines, culling, sounds).
    /// </summary>
    public static class MoverMotionRules
    {
        // Below this distance (in cm, like Gothic) a segment counts as rotation-only (OpenGothic threshold).
        private const float _rotationOnlyThresholdCm = 0.01f;

        // OpenGothic: rotation speeds of slow movers are scaled up, otherwise e.g. temple doors take minutes.
        private const float _lowRotationSpeed = 0.006f;
        private const float _lowRotationSpeedFactor = 300f;

        // OpenGothic: G2's rocking harbour boats keep their slow speed (factor 7, measured) - with 300 they shook.
        private const float _boatRotationSpeedFactor = 7f;

        /// <summary>
        /// A rocking boat (ZenGineConst boat mover prefixes): its loop rotates slower than other slow movers.
        /// </summary>
        public static bool IsBoat(string moverName)
        {
            var name = moverName ?? string.Empty;
            return StartsWithAny(name, ZenGineConst.BoatMoverPrefixes) ||
                   StartsWithAny(name, ZenGineConst.ChroniclesOfMyrtanaBoatMoverPrefixes);
        }

        /// <summary>
        /// Rotation-only segments treat the mover speed as rotations per second, slow ones scaled up (OpenGothic
        /// scaleRotSpeed) - boats less.
        /// </summary>
        public static float GetRotationSpeed(float speed, bool isBoat)
        {
            if (isBoat)
                return speed * _boatRotationSpeedFactor;
            return speed < _lowRotationSpeed ? speed * _lowRotationSpeedFactor : speed;
        }

        /// <summary>
        /// Seconds from one keyframe to the next. Gothic's mover speed is cm per millisecond for moving segments
        /// (OpenGothic: ticks = length / speed), rotation-only segments use GetRotationSpeed(). 0 without speed.
        /// </summary>
        public static float GetSegmentSeconds(Vector3 fromPos, Quaternion fromRot, Vector3 toPos, Quaternion toRot,
            float speed, bool isBoat)
        {
            if (speed <= 0f)
                return 0f;

            var lengthCm = Vector3.Distance(fromPos, toPos) * 100f;
            float milliseconds;
            if (lengthCm > _rotationOnlyThresholdCm)
            {
                milliseconds = lengthCm / speed;
            }
            else
            {
                var angle = Quaternion.Angle(fromRot, toRot);
                milliseconds = angle / 360f * 1000f / GetRotationSpeed(speed, isBoat);
            }

            return Mathf.Max(1f, milliseconds) / 1000f;
        }

        /// <summary>
        /// What the scripts read (Ikarus' zCMover.moverState): opening/closing while moving (towards a key other than
        /// the first / the first), open/closed once there. Loop movers keep theirs ("opening" means their loop runs),
        /// hence null for them.
        /// </summary>
        public static VmGothicEnums.MoverState? GetMoverState(MoverBehavior behavior, bool isMoving, bool isOpen)
        {
            if (behavior == MoverBehavior.Loop)
                return null;

            return isMoving
                ? isOpen ? VmGothicEnums.MoverState.Opening : VmGothicEnums.MoverState.Closing
                : isOpen ? VmGothicEnums.MoverState.Open : VmGothicEnums.MoverState.Closed;
        }

        /// <summary>
        /// A save game stores a running move as moverState opening/closing plus its segment (actKeyframe ->
        /// nextKeyframe, one step in advanceDir). True if that segment is a valid one of keyCount keyframes.
        /// </summary>
        public static bool IsRunningMove(VmGothicEnums.MoverState state, int step, int from, int next, int keyCount)
        {
            return state is VmGothicEnums.MoverState.Opening or VmGothicEnums.MoverState.Closing &&
                   Mathf.Abs(step) == 1 && keyCount >= 2 && from >= 0 && from < keyCount &&
                   next == (from + step + keyCount) % keyCount;
        }

        /// <summary>
        /// Where a continued move ends: like the original move, opening at the last key, closing at the first.
        /// SingleKeys movers (goto messages) stop at the segment's end key.
        /// </summary>
        public static int GetResumeDestination(MoverBehavior behavior, bool isOpening, int next, int keyCount)
        {
            if (behavior == MoverBehavior.SingleKeys)
                return next;
            return isOpening ? keyCount - 1 : 0;
        }

        /// <summary>
        /// A segment's time changed (the scripts wrote a new speed): elapsed so that it is as far into the segment as
        /// before.
        /// </summary>
        public static (float elapsed, float duration) KeepProgress(float elapsed, float oldDuration,
            float newDuration)
        {
            var progress = oldDuration > 0f ? Mathf.Clamp01(elapsed / oldDuration) : 1f;
            return (progress * newDuration, newDuration);
        }

        /// <summary>
        /// OpenGothic calcProgress: "slow" types ease only the first/last segment of a move, the Segment* types
        /// ease every segment. A loop has no first or last segment.
        /// </summary>
        public static float ApplySpeedCurve(MoverSpeedType speedType, float t, bool isFirstSegment,
            bool isLastSegment)
        {
            var slowStart = (2 - t) * t * t;
            var slowEnd = ((1 - t) * t + 1) * t;
            var slowStartEnd = (3 - 2 * t) * t * t;

            switch (speedType)
            {
                case MoverSpeedType.SlowStartEnd:
                    if (isFirstSegment && isLastSegment)
                        return slowStartEnd;
                    if (isFirstSegment)
                        return slowStart;
                    return isLastSegment ? slowEnd : t;
                case MoverSpeedType.SegmentSlowStartEnd:
                    return slowStartEnd;
                case MoverSpeedType.SlowStart:
                    return isFirstSegment ? slowStart : t;
                case MoverSpeedType.SegmentSlowStart:
                    return slowStart;
                case MoverSpeedType.SlowEnd:
                    return isLastSegment ? slowEnd : t;
                case MoverSpeedType.SegmentSlowEnd:
                    return slowEnd;
                default:
                    return t;
            }
        }

        private static bool StartsWithAny(string name, string[] prefixes)
        {
            foreach (var prefix in prefixes)
            {
                if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }
    }
}
