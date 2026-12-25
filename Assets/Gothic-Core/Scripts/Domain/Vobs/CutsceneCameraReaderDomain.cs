using System;
using System.Collections.Generic;
using System.Linq;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Vob;
using UnityEngine;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Vobs
{
    /// <summary>
    /// Reads a cutscene camera VOB (zCCSCamera) into a CutsceneCameraShot.
    /// </summary>
    public static class CutsceneCameraReaderDomain
    {
        // Key frames of the path and their VOBs below the camera are at the same place (m).
        private const float _sameKeyDistance = 0.01f;

        /// <param name="worldVobs">The world's root VOBs, to find the camera's focus VOB.</param>
        /// <returns>null if the camera has no path.</returns>
        public static CutsceneCameraShot Read(ICutsceneCamera camera, List<IVirtualObject> worldVobs)
        {
            var positionKeys = camera.Frames
                .Select(i => new CutsceneCameraKey(i.Time, i.Position.ToUnityVector(), i.Rotation.ToUnityQuaternion()))
                .ToArray();
            if (positionKeys.Length == 0)
                return null;

            CutsceneCameraPathDomain.FixTimes(positionKeys, camera.TotalDuration);
            return new CutsceneCameraShot
            {
                Name = camera.Name,
                Duration = camera.TotalDuration,
                IsEndingItself = camera.AutoUntriggerLast,
                EndDelay = camera.AutoUntriggerLastDelay,
                PositionKeys = positionKeys,
                TargetKeys = ReadTargetKeys(camera, positionKeys),
                FocusPosition = FindFocus(camera.AutoFocusVob, positionKeys[0].Position, worldVobs)
            };
        }

        /// <summary>
        /// ZenKit reads the target keys, but its C API gives out the path's keys only (Frames). The Spacer also keeps
        /// every key as a VOB below the camera: those which aren't on the path are the targets. Their times can't be
        /// read there - several targets are spread over the duration by their distance, in the order they are stored.
        /// One target (all of G2's cameras) needs no time.
        /// </summary>
        private static CutsceneCameraKey[] ReadTargetKeys(ICutsceneCamera camera, CutsceneCameraKey[] positionKeys)
        {
            if (camera.TargetCount == 0)
                return Array.Empty<CutsceneCameraKey>();

            var pathPositions = positionKeys.Select(i => i.Position).ToList();
            var targetKeys = new List<CutsceneCameraKey>();
            foreach (var child in camera.Children)
            {
                if (child.Type != VirtualObjectType.zCCamTrj_KeyFrame)
                    continue;

                var position = child.Position.ToUnityVector();
                var pathIndex = pathPositions.FindIndex(i => Vector3.Distance(i, position) < _sameKeyDistance);
                if (pathIndex >= 0)
                    pathPositions.RemoveAt(pathIndex);
                else
                    targetKeys.Add(new CutsceneCameraKey(-1f, position, Quaternion.identity));
            }

            if (targetKeys.Count != camera.TargetCount)
                Logger.LogWarning($"[CutsceneCamera] '{camera.Name}': {targetKeys.Count} of {camera.TargetCount} " +
                                  "target keys found - it may look elsewhere.", LogCat.Vob);

            var keys = targetKeys.ToArray();
            CutsceneCameraPathDomain.FixTimes(keys, camera.TotalDuration);
            return keys;
        }

        /// <summary>
        /// Mods reuse names (New Balance: three BIGBATTLE_STONE_ORCCHIEF) - the one nearest to the camera's start.
        /// </summary>
        private static Vector3? FindFocus(string name, Vector3 cameraPosition, List<IVirtualObject> vobs)
        {
            if (string.IsNullOrEmpty(name))
                return null;

            Vector3? nearest = null;
            FindNearest(name, cameraPosition, vobs, ref nearest);
            if (nearest == null)
                Logger.LogWarning($"[CutsceneCamera] Focus VOB '{name}' isn't in this world.", LogCat.Vob);
            return nearest;
        }

        private static void FindNearest(string name, Vector3 cameraPosition, List<IVirtualObject> vobs,
            ref Vector3? nearest)
        {
            foreach (var vob in vobs)
            {
                if (name.EqualsIgnoreCase(vob.Name))
                {
                    var position = vob.Position.ToUnityVector();
                    if (nearest == null || Vector3.Distance(position, cameraPosition) <
                        Vector3.Distance(nearest.Value, cameraPosition))
                        nearest = position;
                }

                FindNearest(name, cameraPosition, vob.Children, ref nearest);
            }
        }
    }
}
