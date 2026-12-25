using Gothic.Core.Adapters.Animations;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Animations;
using Gothic.Core.Services.Vobs;
using UnityEngine;
using AnimationDirection = ZenKit.AnimationDirection;
using UnityEngine.Audio;
using AnimationState = Gothic.Core.Models.Animations.AnimationState;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Adapters.Vob
{
    /// <summary>
    /// Plays a mob's own animations while it is used (MobAnimationService decides what): a transition, then the
    /// state's loop, with the tracks' sounds and particles. Created on first use by MobAnimatorFactory.
    ///
    /// A light player instead of AnimationSystem: a mob's nodes are rigid (an anvil's hammer spot, a grindstone's
    /// wheel), a few per mob, so they're sampled on the CPU (AnimationSampling) and written to the node transforms -
    /// no PlayableGraph, no blending. Like NPC tracks, the baked root node has X/Z pinned to zero, which matches mobs:
    /// the mesh builder rests their root node at zero.
    ///
    /// Update runs only while a transition or loop plays, else the component is disabled. A mob culled with its VOB
    /// pauses and goes on when it's visible again. It doesn't know its users: a loop runs until MobAnimationService
    /// stops it (the last user's NpcService.ReleaseMob, the hero's dialog closed).
    /// A transition culled halfway jumps to its end when it is visible again (a pillar lies as a bridge, no sound).
    /// </summary>
    public class MobAnimator : MonoBehaviour, IMobAnimator
    {
        // The mob's node transforms, index == mdh node index (AnimationTrack.BoneToNode). Null if not found.
        private Transform[] _nodes;
        private AnimationEffectPlayer _effectPlayer;
        private AudioSource _sound;

        private AnimationTrackInstance _current;
        private bool _isCurrentLoop;
        // Played once the current transition ended (null: the mob rests in its last pose).
        private AnimationTrack _nextLoop;
        // Stopping: after the current transition (and the transition back, if any) the mob rests.
        private bool _isStopPending;
        private AnimationTrack _pendingBack;
        // Culled in the middle of a transition: it jumps to the end of it when the mob is on again (OnDisable).
        private bool _isSnapPending;

        public int State { get; private set; }

        public bool IsInTransition => _current != null && !_isCurrentLoop;


        /// <summary>
        /// Called once by MobAnimatorFactory: maps the skeleton's nodes to the mob's node GameObjects and creates the
        /// sound source for its *eventSFX (3D, linear fall-off to the event's range like an NPC's sound), played through
        /// soundGroup (the sound effects slider).
        /// </summary>
        public void Init(AnimationSkeleton skeleton, AudioMixerGroup soundGroup)
        {
            MapNodes(skeleton);

            _sound = gameObject.AddComponent<AudioSource>();
            _sound.outputAudioMixerGroup = soundGroup;
            _sound.playOnAwake = false;
            _sound.spatialBlend = 1f;
            _sound.rolloffMode = AudioRolloffMode.Linear;
            _sound.minDistance = 0f;
            _effectPlayer = new AnimationEffectPlayer(transform, transform, _sound, _sound, npcInstanceIndex: -1,
                isReusingPfx: true).Inject();

            Rest(isSoundStopped: true);
        }

        /// <summary>
        /// The node GameObjects carry the names of the model's nodes (Gothic-defined, architecture.md rule C): the root
        /// node is searched once below the mob, the others by their path below the root's parent.
        /// </summary>
        private void MapNodes(AnimationSkeleton skeleton)
        {
            _nodes = new Transform[skeleton.NodeCount];
            if (skeleton.RootNodeIndex < 0)
            {
                Logger.LogWarning($"[MobAnimation] {name}: its skeleton has no root node - the mob won't move.",
                    LogCat.Vob);
                return;
            }

            var rootName = skeleton.Paths[skeleton.RootNodeIndex];
            var root = transform.FindChildRecursively(rootName);
            if (root == null)
            {
                Logger.LogWarning($"[MobAnimation] {name}: node {rootName} not found - the mob won't move.",
                    LogCat.Vob);
                return;
            }

            var missingCount = 0;
            for (var node = 0; node < skeleton.NodeCount; node++)
            {
                _nodes[node] = root.parent.Find(skeleton.Paths[node]);
                if (_nodes[node] == null)
                    missingCount++;
            }

            if (missingCount > 0)
                Logger.LogWarning($"[MobAnimation] {name}: {missingCount} of {skeleton.NodeCount} nodes not found.",
                    LogCat.Vob);
        }

        public void Play(int state, AnimationTrack transition, AnimationTrack loop)
        {
            State = state;
            _nextLoop = loop;
            _isStopPending = false;
            _pendingBack = null;
            _isSnapPending = false;

            if (transition != null)
                StartTrack(transition, isLoop: false);
            else if (loop != null)
                StartTrack(loop, isLoop: true);
            else
                Rest(isSoundStopped: true);
        }

        public void PlayBackAndStop(AnimationTrack backTransition)
        {
            State = Mathf.Max(0, State - 1);
            _nextLoop = null;
            _isStopPending = true;

            // A transition still runs (T_S0_2_S1 of a user who left at once): the way back starts after it.
            if (_current != null && !_isCurrentLoop)
            {
                _pendingBack = backTransition;
                return;
            }

            if (backTransition != null)
                StartTrack(backTransition, isLoop: false);
            else
                Rest(isSoundStopped: true);
        }

        /// <summary>
        /// The pose of a state at once (after a load): no sound, no particles, Update stays off.
        /// </summary>
        public void ShowPose(int state, AnimationTrack poseTrack)
        {
            Rest(isSoundStopped: true);
            _isSnapPending = false;
            State = state;
            if (poseTrack != null)
                ApplyFrame(poseTrack, GetEndFrame(poseTrack));
        }

        private void StartTrack(AnimationTrack track, bool isLoop)
        {
            _current = new AnimationTrackInstance(track);
            _isCurrentLoop = isLoop;
            enabled = true;
        }

        /// <summary>
        /// Nothing plays any more: the nodes keep their last pose, the particles fade out, Update is off.
        /// isSoundStopped: the last user left, so a long clip (FORGE_FIRE) ends with the mob. A transition without
        /// a user (a lever pull) lets its sound play out.
        /// </summary>
        private void Rest(bool isSoundStopped)
        {
            _current = null;
            _isCurrentLoop = false;
            _nextLoop = null;
            _isStopPending = false;
            _pendingBack = null;
            _effectPlayer?.StopAllPfx();
            if (isSoundStopped && _sound != null)
                _sound.Stop();
            enabled = false;
        }

        /// <summary>
        /// The GameObject turns off (VOB culling) in the middle of a transition. It isn't played on unseen: it jumps to
        /// the transition's end once the mob is on again, so a pillar culled while falling lies as a bridge and its
        /// collision with it. A loop just pauses. Not when only this component turns itself off (Rest).
        /// </summary>
        private void OnDisable()
        {
            if (!gameObject.activeInHierarchy && IsInTransition)
                _isSnapPending = true;
        }

        private void Update()
        {
            if (_isSnapPending)
            {
                _isSnapPending = false;
                FinishTransitionsNow();
            }

            if (_current == null)
            {
                enabled = false;
                return;
            }

            var stateChange = _current.Update(Time.deltaTime);
            ApplyPose(_current);

            if (_current.Track.HasEvents)
            {
                _effectPlayer.ApplySfxEvents(_current);
                _effectPlayer.ApplyPfxEvents(_current);
            }

            // A track without a loop of its own reached its last frame (it starts blending out).
            if (stateChange is not (AnimationState.BlendOut or AnimationState.Stop))
                return;

            if (_isCurrentLoop)
                StartTrack(_current.Track, isLoop: true);
            else
                OnTransitionEnded();
        }

        private void OnTransitionEnded()
        {
            if (_pendingBack != null)
            {
                var back = _pendingBack;
                _pendingBack = null;
                StartTrack(back, isLoop: false);
                return;
            }

            if (_isStopPending || _nextLoop == null)
            {
                Rest(isSoundStopped: _isStopPending);
                return;
            }

            StartTrack(_nextLoop, isLoop: true);
        }

        /// <summary>
        /// The running transition (and a way back after it) ends at once: their last poses, no sounds or particles.
        /// The state's loop, if any, starts.
        /// </summary>
        private void FinishTransitionsNow()
        {
            while (IsInTransition)
            {
                ApplyFrame(_current.Track, GetEndFrame(_current.Track));
                OnTransitionEnded();
            }

            Logger.Log($"[MobAnimation] {name}: was culled during a transition - shown in the pose of " +
                       $"S{State}.", LogCat.Vob);
        }

        /// <summary>
        /// The frame a track ends on: its last sample, the first for a reversed one (t_S1_2_S0 ... R).
        /// </summary>
        private static float GetEndFrame(AnimationTrack track)
        {
            return track.Direction == AnimationDirection.Backward ? 0f : track.BakedFrameCount - 1;
        }

        private void ApplyPose(AnimationTrackInstance instance)
        {
            ApplyFrame(instance.Track, instance.CurrentFrame);
        }

        private void ApplyFrame(AnimationTrack track, float frame)
        {
            if (track.BoneCount == 0 || track.BakedFrameCount == 0)
                return;

            AnimationSampling.GetFrames(frame, track.BakedFrameCount, out var frame0, out var frame1,
                out var frameBlend);

            for (var bone = 0; bone < track.BoneCount; bone++)
            {
                var nodeIndex = track.BoneToNode[bone];
                if (nodeIndex < 0 || nodeIndex >= _nodes.Length)
                    continue;

                var node = _nodes[nodeIndex];
                if (node == null)
                    continue;

                AnimationSampling.SampleBone(track.Positions, track.Rotations, track.BoneCount, frame0, frame1,
                    frameBlend, bone, out var position, out var rotation);
                node.SetLocalPositionAndRotation(position, rotation);
            }
        }
    }
}
