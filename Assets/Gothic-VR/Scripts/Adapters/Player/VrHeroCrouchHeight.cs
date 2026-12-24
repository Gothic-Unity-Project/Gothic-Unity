using System.Collections.Generic;
using Gothic.Core;
using Gothic.Core.Const;
using Gothic.Core.Logging;
using Gothic.VR.Interaction.Ports;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters.Player
{
    /// <summary>
    /// The crouch button takes the camera to the eyes of the VR hero body's pose (IVrRig.CrouchHeightOverride): the
    /// sneak pose (S_SNEAK), or kneeling at a chest its kneel pose (S_CHESTSMALL_S0, ...) - lower, the neck under the
    /// goggles pushed the body's feet into the floor. The rig keeps that as an offset to the real head, it doesn't
    /// hold the camera there: a head moved up or down takes the body with it (the neck stays under the goggles), so its
    /// feet float or sink by that much. Each measured from the body's own root once the pose is fully
    /// blended in - whatever the camera does meanwhile. The first crouch of a body starts at the rig's own height, the
    /// first kneel in a pose at the sneak pose's. Raises VrHeroKneelChanged when the camera's target changes to or
    /// from a kneel pose's height (the comfort vignette counts the camera's movement from then on).
    /// Worker of VRHeroBody (Bind per built body, Clear before a rebuild).
    /// </summary>
    public class VrHeroCrouchHeight
    {
        private const float _minHeightChange = 0.01f;

        private readonly float _neckBelowEyes;
        // The eye height per crouch pose at scale 1 (S_SNEAK 1.40 m, S_CHESTSMALL_S0 1.08 m in G1/G2), measured once
        // per pose and built body.
        private readonly Dictionary<string, float> _poseEyeHeights = new();
        // Feet and toes - the floor under the sneak pose (the arms can reach lower).
        private readonly List<Transform> _footBones = new();
        private Transform _body;
        private Transform _headBone;
        private VRHeroBodyAnimator _animator;
        // The kneel pose whose height the rig's crouch camera aims at, null = the sneak pose's (or the rig's own).
        private string _appliedKneelPose;

        /// <summary>
        /// neckBelowEyes: the neck sits this far below the eyes (scale 1), like VRHeroBody places it.
        /// </summary>
        public VrHeroCrouchHeight(float neckBelowEyes)
        {
            _neckBelowEyes = neckBelowEyes;
        }

        /// <summary>
        /// A newly built body: its root, head bone, animator and bones (by upper-case name, the feet are taken).
        /// </summary>
        public void Bind(Transform body, Transform headBone, VRHeroBodyAnimator animator,
            Dictionary<string, Transform> bones)
        {
            _body = body;
            _headBone = headBone;
            _animator = animator;
            foreach (var (boneName, bone) in bones)
            {
                if (boneName.Contains(" FOOT") || boneName.Contains(" TOE"))
                    _footBones.Add(bone);
            }
        }

        /// <summary>
        /// The body is rebuilt: its measured heights and bones are gone.
        /// </summary>
        public void Clear()
        {
            _poseEyeHeights.Clear();
            _footBones.Clear();
            _body = null;
            _headBone = null;
            _animator = null;
        }

        /// <summary>
        /// Sets the rig's crouch camera height for the body's pose. scale: the body's scale, kneelPose: the hero
        /// kneels in this pose (VrHeroKneel), null = the sneak pose.
        /// </summary>
        public void UpdateCrouchHeight(IVrRig rig, float scale, string kneelPose)
        {
            if (_headBone == null || _animator == null || !_animator.IsValid)
                return;

            var pose = kneelPose ?? Constants.Animations.SneakAnimName;
            if (!_poseEyeHeights.TryGetValue(pose, out var eyeHeight))
            {
                eyeHeight = MeasureEyeHeight(pose);
                if (eyeHeight > 0f)
                {
                    _poseEyeHeights[pose] = eyeHeight;
                }
                else
                {
                    // Not measured yet (the pose blends in): the sneak pose's height meanwhile.
                    kneelPose = null;
                    if (!_poseEyeHeights.TryGetValue(Constants.Animations.SneakAnimName, out eyeHeight))
                        return;
                }
            }

            var height = eyeHeight * scale;
            if (!rig.CrouchHeightOverride.HasValue ||
                Mathf.Abs(rig.CrouchHeightOverride.Value - height) > _minHeightChange)
                rig.CrouchHeightOverride = height;

            if (kneelPose == _appliedKneelPose)
                return;
            _appliedKneelPose = kneelPose;
            GlobalEventDispatcher.VrHeroKneelChanged.Invoke(kneelPose != null);
        }

        /// <summary>
        /// The eyes above the lowest foot bone while the pose is fully blended in, in the body's own units (scale 1) -
        /// the body's origin isn't at its feet. -1 while the pose doesn't play.
        /// </summary>
        private float MeasureEyeHeight(string animation)
        {
            if (!_animator.IsPlaying(animation) || _footBones.Count == 0 || _body == null)
                return -1f;

            var lowestFoot = float.MaxValue;
            foreach (var foot in _footBones)
                lowestFoot = Mathf.Min(lowestFoot, _body.InverseTransformPoint(foot.position).y);
            var eyeHeight = _body.InverseTransformPoint(_headBone.position).y - lowestFoot + _neckBelowEyes;
            Logger.Log($"[VrHeroCrouchHeight] Pose {animation}: eyes {eyeHeight:F2} m above the feet (scale 1) - the " +
                       "crouch button's camera height.", LogCat.VR);
            return eyeHeight;
        }
    }
}
