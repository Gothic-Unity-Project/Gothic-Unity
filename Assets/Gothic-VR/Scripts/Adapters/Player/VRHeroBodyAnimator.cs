using System;
using System.Collections.Generic;
using Gothic.Core.Models.Animations;
using Gothic.Core.Services.Npc;
using UnityEngine;
using ZenKit;

namespace Gothic.VR.Adapters.Player
{
    /// <summary>
    /// The VR hero body's legs and torso play the hero's Gothic animations (idle, walk, run, backwards, strafe,
    /// turn, fall) - sampled from the baked tracks of AnimationService on the main thread. No AnimationSystem: that one
    /// belongs to an NPC (root motion, events, physics capsule). The arms (clavicles down) are left out, they belong to
    /// the IK - except while the body plays a scene (IsAnimatingArms); the head is hidden anyway.
    /// Simple crossfade: the newest track blends in over the older ones.
    /// </summary>
    public class VRHeroBodyAnimator
    {
        private const float _blendTime = 0.2f;
        private static readonly string[] _armBones = { "CLAVICLE", "UPPERARM", "FOREARM", "HAND", "FINGER" };

        private readonly AnimationService _animationService;
        private readonly string _mdsBase;
        // mdh node index -> bone of the body (null = missing).
        private readonly Transform[] _nodeBones;
        private readonly int _rootNodeIndex;
        // The arms' nodes with their rest pose, where the IK starts from.
        private readonly Dictionary<int, ArmRest> _armRests = new();
        private bool _isAnimatingArms;
        private readonly List<Layer> _layers = new();
        private Layer _overlay;
        private float _overlayTargetWeight;
        private const float _overlayBlendTime = 1.5f;

        public bool IsValid => _nodeBones != null;

        /// <summary>
        /// How far the animations hold the whole body above (+) or below (-) its standing height right now, at model
        /// scale 1 (m). The bones don't show it: the body placement decides the height.
        /// </summary>
        public float RootHeight { get; private set; }

        // The sound events (*eventSFX, *eventSFXGrnd) the body's animations pass -
        // its steps on the ground, the swim strokes. Only of the animation that leads (weight >= half): while two
        // animations crossfade (walk -> run) both passed their steps - double footsteps.
        public event Action<IEventSoundEffect> SoundEvent;
        private const float _soundEventMinWeight = 0.5f;
        public string MdsBase => _mdsBase;
        // The hero's overlays (NpcProperties.MdsOverlays: the scripts' and the fight talents') - they can change at any
        // time, the newest one with an animation plays it.
        public MdsOverlayStack Overlays;
        // A timed overlay of the hero (speed potion: HUMANS_SPRINT.MDS) - its animations come first while it's set.
        public string OverlayOverride;

        /// <summary>
        /// The scripts gave the hero an overlay of their own (a walk style), not only the fight talents'.
        /// </summary>
        public bool HasScriptOverlay => Overlays?.NewestScriptOverlay != null;

        /// <summary>
        /// The same for the same animations: OverlayOverride and Overlays.Version, e.g. as a cache key.
        /// </summary>
        public (string Override, int Version) OverlayKey => (OverlayOverride, Overlays?.Version ?? 0);

        private struct ArmRest
        {
            public Transform Bone;
            public Vector3 Position;
            public Quaternion Rotation;
            public Vector3 Scale;
        }

        /// <summary>
        /// The arms play the animation too, at their normal length (cutscenes: the body is seen from outside, or a
        /// script moves it). Otherwise they belong to the IK, which gets them back in their rest pose.
        /// </summary>
        public bool IsAnimatingArms
        {
            get => _isAnimatingArms;
            set
            {
                if (_isAnimatingArms == value)
                    return;

                _isAnimatingArms = value;
                foreach (var rest in _armRests.Values)
                {
                    rest.Bone.SetLocalPositionAndRotation(rest.Position, rest.Rotation);
                    rest.Bone.localScale = rest.Scale;
                }
            }
        }

        private class Layer
        {
            public AnimationTrack Track;
            public float Time;
            public float Speed;
            public float Weight;
            // One-shot steps (t_RunStrafeL, t_RunTurnL) repeated while the movement lasts.
            public bool IsForcedLoop;
        }


        public VRHeroBodyAnimator(AnimationService animationService, string mdsBase, MdsOverlayStack overlays,
            Dictionary<string, Transform> bones)
        {
            _animationService = animationService;
            _mdsBase = mdsBase;
            Overlays = overlays;

            var skeleton = animationService.GetSkeleton(mdsBase);
            if (skeleton == null)
                return;

            _rootNodeIndex = skeleton.RootNodeIndex;
            _nodeBones = new Transform[skeleton.NodeCount];
            for (var node = 0; node < skeleton.NodeCount; node++)
            {
                var path = skeleton.Paths[node];
                var boneName = path.Substring(path.LastIndexOf('/') + 1).ToUpperInvariant();
                if (!bones.TryGetValue(boneName, out var bone))
                    continue;
                _nodeBones[node] = bone;
                if (IsArmBone(boneName))
                    _armRests[node] = new ArmRest
                    {
                        Bone = bone, Position = bone.localPosition, Rotation = bone.localRotation,
                        Scale = bone.localScale
                    };
            }
        }

        private static bool IsArmBone(string boneName)
        {
            foreach (var arm in _armBones)
            {
                if (boneName.Contains(arm))
                    return true;
            }
            return false;
        }

        public bool HasAnimation(string animationName) => GetTrack(animationName) != null;

        /// <summary>
        /// The animation is the current one and played to its end (a one-shot like T_STAND_2_WOUNDEDB holds its last
        /// frame then).
        /// </summary>
        public bool IsDone(string animationName)
        {
            var track = GetTrack(animationName);
            return track != null && _layers.Count > 0 && _layers[^1].Track == track && !track.IsLooping &&
                   _layers[^1].Time >= track.Duration;
        }

        /// <summary>
        /// The animation is the current one and fully blended in.
        /// </summary>
        public bool IsPlaying(string animationName)
        {
            var track = GetTrack(animationName);
            return track != null && _layers.Count > 0 && _layers[^1].Track == track && _layers[^1].Weight >= 1f;
        }

        /// <summary>
        /// The hero's animation: OverlayOverride's first, then his overlays', then his model's.
        /// </summary>
        public AnimationTrack GetTrack(string animationName) =>
            animationName == null ? null : _animationService.GetTrack(animationName, ResolveMds(animationName));

        /// <summary>
        /// When the animation's DEF_FIGHTMODE event comes (seconds from its start, at speed 1) - the drawn weapon
        /// changes place from the body slot to the hand or back then. -1 without one.
        /// </summary>
        public float GetFightModeEventTime(string animationName)
        {
            var track = GetTrack(animationName);
            if (track?.EventTags == null)
                return -1f;
            foreach (var eventTag in track.EventTags)
            {
                if (eventTag.Type == ZenKit.EventType.SetFightMode)
                    return track.GetEventTime(eventTag.Frame);
            }
            return -1f;
        }

        /// <summary>
        /// The animation played back to front (AnimationService.GetReversedAnimationName), null without it.
        /// </summary>
        public string GetReversedAnimationName(string animationName) =>
            animationName == null
                ? null
                : _animationService.GetReversedAnimationName(animationName, ResolveMds(animationName));

        private string ResolveMds(string animationName)
        {
            if (OverlayOverride != null && _animationService.GetTrack(animationName, OverlayOverride) != null)
                return OverlayOverride;
            return _animationService.ResolveMds(animationName, _mdsBase, Overlays);
        }

        /// <summary>
        /// Crossfades to the animation (if not already the current one). Speed scales the playback, e.g. to the real
        /// walking speed so the feet don't slide.
        /// </summary>
        /// <summary>
        /// The last animation Play() started (or keeps), with its speed - co-op shows the same on the other side.
        /// </summary>
        public string CurrentAnimation { get; private set; }
        public float CurrentSpeed { get; private set; } = 1f;

        public bool Play(string animationName, float speed = 1f, bool isForcedLoop = false)
        {
            var track = GetTrack(animationName);
            if (track == null)
                return false;

            CurrentAnimation = animationName;
            CurrentSpeed = speed;

            if (_layers.Count > 0 && _layers[^1].Track == track)
            {
                _layers[^1].Speed = speed;
                _layers[^1].IsForcedLoop = isForcedLoop;
                return true;
            }

            _layers.Add(new Layer
            {
                Track = track, Speed = speed, Weight = _layers.Count == 0 ? 1f : 0f, IsForcedLoop = isForcedLoop
            });
            return true;
        }

        /// <summary>
        /// Movement speed of the animation at model scale 1 (root motion of walk/run loops), 0 for poses.
        /// </summary>
        public float GetMovementSpeed(string animationName)
        {
            var track = GetTrack(animationName);
            return track != null && track.IsMoving ? track.MovementSpeed.magnitude : 0f;
        }

        /// <summary>
        /// The animation comes from the timed overlay (OverlayOverride, e.g. the speed potion's s_RunL), not from the
        /// hero's own MDS.
        /// </summary>
        public bool IsFromOverlayOverride(string animationName)
        {
            return OverlayOverride != null && animationName != null &&
                   _animationService.GetTrack(animationName, OverlayOverride) != null;
        }

        public void Update(float deltaTime)
        {
            if (!IsValid || _layers.Count == 0)
                return;

            var newest = _layers[^1];
            newest.Weight = Mathf.MoveTowards(newest.Weight, 1f, deltaTime / _blendTime);
            for (var i = _layers.Count - 2; i >= 0; i--)
            {
                // Blending out with the newest one blending in - gone once it's fully covered.
                if (newest.Weight >= 1f)
                    _layers.RemoveAt(i);
            }

            foreach (var layer in _layers)
            {
                var track = layer.Track;
                var previousTime = layer.Time;
                layer.Time += deltaTime * layer.Speed;
                layer.Time = track.IsLooping || layer.IsForcedLoop
                    ? Mathf.Repeat(layer.Time, track.Duration)
                    : Mathf.Min(layer.Time, track.Duration);
                if (layer == newest && (newest.Weight >= _soundEventMinWeight || _layers.Count == 1))
                    FireSoundEvents(track, previousTime, layer.Time);
            }

            for (var i = 0; i < _layers.Count; i++)
                ApplyLayer(_layers[i], i == 0 ? 1f : _layers[i].Weight);

            UpdateOverlay(deltaTime);
        }

        /// <summary>
        /// The sound events between two times of the track - frames like AnimationTrackInstance (relative to the first
        /// frame, at the source's fps, mirrored when played backwards); a wrap fires the tail and the start.
        /// </summary>
        private void FireSoundEvents(AnimationTrack track, float previousTime, float time)
        {
            if (SoundEvent == null || track.SoundEffects == null || track.SoundEffects.Count == 0 ||
                track.FrameTime <= 0f)
                return;

            var previousFrame = previousTime / track.FrameTime;
            var frame = time / track.FrameTime;
            var isWrapped = time < previousTime;
            foreach (var sfx in track.SoundEffects)
            {
                var eventFrame = track.GetEventFrame(sfx.Frame);
                var isCrossed = isWrapped
                    ? eventFrame > previousFrame || eventFrame <= frame
                    : eventFrame > previousFrame && eventFrame <= frame;
                if (isCrossed)
                    SoundEvent.Invoke(sfx);
            }
        }

        /// <summary>
        /// A second animation blended over the main one at a slowly changing weight (swimming: the crawl over the
        /// floating pose - the legs rise towards the surface the faster you swim, instead of snapping behind you).
        /// </summary>
        public void SetOverlay(string animationName, float weight)
        {
            var track = GetTrack(animationName);
            if (track != null && _overlay?.Track != track)
            {
                if (_overlay == null || _overlay.Weight <= 0f)
                    _overlay = new Layer { Track = track, Speed = 1f };
                else
                    _overlay.Track = track;
            }
            _overlayTargetWeight = track != null ? Mathf.Clamp01(weight) : 0f;
        }

        /// <summary>
        /// Off at once: somebody else poses the body now. The crawl went on over the hero getting up on a beach.
        /// </summary>
        public void ClearOverlay()
        {
            _overlay = null;
            _overlayTargetWeight = 0f;
        }

        private void UpdateOverlay(float deltaTime)
        {
            if (_overlay == null)
                return;

            _overlay.Weight = Mathf.MoveTowards(_overlay.Weight, _overlayTargetWeight, deltaTime / _overlayBlendTime);
            if (_overlay.Weight <= 0f && _overlayTargetWeight <= 0f)
            {
                _overlay = null;
                return;
            }

            var previousTime = _overlay.Time;
            _overlay.Time = Mathf.Repeat(_overlay.Time + deltaTime, _overlay.Track.Duration);
            if (_overlay.Weight >= _soundEventMinWeight)
                FireSoundEvents(_overlay.Track, previousTime, _overlay.Time);
            ApplyLayer(_overlay, _overlay.Weight);
        }

        /// <summary>
        /// Pose of one track blended over the current pose (like AnimationPoseJob: only the bones it drives).
        /// </summary>
        private void ApplyLayer(Layer layer, float weight)
        {
            var track = layer.Track;
            if (track.BakedFrameCount <= 0 || track.BoneCount <= 0 || !track.Rotations.IsCreated)
                return;

            var frame = layer.Time / track.FrameTime;
            if (track.Direction == AnimationDirection.Backward)
                frame = track.BakedFrameCount - 1 - frame;
            frame = Mathf.Clamp(frame, 0f, track.BakedFrameCount - 1);
            var frameA = Mathf.FloorToInt(frame);
            var frameB = track.IsLooping
                ? (frameA + 1) % track.BakedFrameCount
                : Mathf.Min(frameA + 1, track.BakedFrameCount - 1);
            var t = frame - frameA;

            for (var bone = 0; bone < track.BoneCount; bone++)
            {
                var node = track.BoneToNode[bone];
                if (node < 0 || node >= _nodeBones.Length)
                    continue;
                var boneTransform = _nodeBones[node];
                if (boneTransform == null || (!_isAnimatingArms && _armRests.ContainsKey(node)))
                    continue;

                var rotation = Quaternion.Slerp(track.Rotations[frameA * track.BoneCount + bone],
                    track.Rotations[frameB * track.BoneCount + bone], t);
                boneTransform.localRotation = weight >= 1f
                    ? rotation
                    : Quaternion.Slerp(boneTransform.localRotation, rotation, weight);

                var position = Vector3.Lerp(track.Positions[frameA * track.BoneCount + bone],
                    track.Positions[frameB * track.BoneCount + bone], t);

                // The root's height is taken over by the body placement (neck under the goggles).
                if (node == _rootNodeIndex)
                {
                    RootHeight = Mathf.Lerp(RootHeight, position.y, weight);
                    continue;
                }

                boneTransform.localPosition = weight >= 1f
                    ? position
                    : Vector3.Lerp(boneTransform.localPosition, position, weight);
            }
        }
    }
}
