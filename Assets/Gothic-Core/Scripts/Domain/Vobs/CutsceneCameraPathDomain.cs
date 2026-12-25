using Gothic.Core.Models.Vob;
using UnityEngine;

namespace Gothic.Core.Domain.Vobs
{
    /// <summary>
    /// The path of a cutscene camera: a cubic curve through its keys like OpenGothic's CsCamera::KbSpline (Catmull-Rom
    /// tangents weighted by the keys' times). Pure rules, no state. The keys checked in G1, G2 and New Balance have
    /// tension, bias and continuity 0, so those are left out.
    /// </summary>
    public static class CutsceneCameraPathDomain
    {
        private const float _minKeyStep = 0.001f;
        private const float _turnedKeyAngle = 0.5f;
        private const float _pathLookAheadSeconds = 0.1f;

        /// <summary>
        /// The Spacer can leave unusable times (-1, 0, the same twice): then the keys are spread over the duration by
        /// the length of the path between them.
        /// </summary>
        public static void FixTimes(CutsceneCameraKey[] keys, float duration)
        {
            if (keys.Length < 2 || HasRisingTimes(keys))
                return;

            var lengths = new float[keys.Length];
            for (var i = 1; i < keys.Length; i++)
                lengths[i] = lengths[i - 1] + Vector3.Distance(keys[i - 1].Position, keys[i].Position);

            var pathLength = lengths[^1];
            for (var i = 0; i < keys.Length; i++)
            {
                var share = pathLength > _minKeyStep ? lengths[i] / pathLength : i / (keys.Length - 1f);
                keys[i].Time = duration * share;
                if (i > 0 && keys[i].Time <= keys[i - 1].Time)
                    keys[i].Time = keys[i - 1].Time + _minKeyStep;
            }
        }

        /// <summary>
        /// Position on the path at this second. Before the first and after the last key it stays there.
        /// </summary>
        public static Vector3 GetPosition(CutsceneCameraKey[] keys, float time)
        {
            if (keys.Length == 1 || time <= keys[0].Time)
                return keys[0].Position;
            if (time >= keys[^1].Time)
                return keys[^1].Position;

            var index = GetKeyIndex(keys, time);
            var from = keys[index];
            var to = keys[index + 1];
            var before = index > 0 ? keys[index - 1] : from;
            var after = index + 2 < keys.Length ? keys[index + 2] : to;

            var seconds = to.Time - from.Time;
            var startTangent = (to.Position - before.Position) * (seconds / (to.Time - before.Time));
            var endTangent = (after.Position - from.Position) * (seconds / (after.Time - from.Time));

            var t = (time - from.Time) / seconds;
            var a = 2f * from.Position - 2f * to.Position + startTangent + endTangent;
            var b = -3f * from.Position + 3f * to.Position - 2f * startTangent - endTangent;
            return ((a * t + b) * t + startTangent) * t + from.Position;
        }

        /// <summary>
        /// Where the camera looks: at its target keys, else at its focus VOB, else as its keys are turned, else at
        /// the hero, else along its path. Vector3.zero if there's no direction (camera and target at one place).
        /// </summary>
        public static Vector3 GetLookDirection(CutsceneCameraShot shot, float time, Vector3? heroPosition)
        {
            var position = GetPosition(shot.PositionKeys, time);

            if (shot.TargetKeys.Length > 0)
                return (GetPosition(shot.TargetKeys, time) - position).normalized;
            if (shot.FocusPosition.HasValue)
                return (shot.FocusPosition.Value - position).normalized;
            if (AreKeysTurned(shot.PositionKeys))
                return GetRotation(shot.PositionKeys, time) * Vector3.forward;
            if (heroPosition.HasValue)
                return (heroPosition.Value - position).normalized;

            var ahead = GetPosition(shot.PositionKeys, time + _pathLookAheadSeconds);
            return (ahead - position).normalized;
        }

        private static Quaternion GetRotation(CutsceneCameraKey[] keys, float time)
        {
            if (keys.Length == 1 || time <= keys[0].Time)
                return keys[0].Rotation;
            if (time >= keys[^1].Time)
                return keys[^1].Rotation;

            var index = GetKeyIndex(keys, time);
            var t = Mathf.InverseLerp(keys[index].Time, keys[index + 1].Time, time);
            return Quaternion.Slerp(keys[index].Rotation, keys[index + 1].Rotation, Mathf.SmoothStep(0f, 1f, t));
        }

        private static bool AreKeysTurned(CutsceneCameraKey[] keys)
        {
            foreach (var key in keys)
            {
                if (Quaternion.Angle(key.Rotation, Quaternion.identity) > _turnedKeyAngle)
                    return true;
            }

            return false;
        }

        private static int GetKeyIndex(CutsceneCameraKey[] keys, float time)
        {
            var index = 0;
            while (index + 2 < keys.Length && time >= keys[index + 1].Time)
                index++;
            return index;
        }

        private static bool HasRisingTimes(CutsceneCameraKey[] keys)
        {
            if (keys[0].Time < 0f)
                return false;

            for (var i = 1; i < keys.Length; i++)
            {
                if (!(keys[i].Time > keys[i - 1].Time))
                    return false;
            }

            return true;
        }
    }
}
