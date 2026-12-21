using System;
using System.Collections.Generic;
using Gothic.Core;
using Gothic.Core.Logging;
using Gothic.Core.Services.Vobs;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;
using Random = UnityEngine.Random;

namespace Gothic.VR.Adapters.Player
{
    /// <summary>
    /// The hero's body while a cutscene camera shows it from outside: it plays what the scripts tell the hero meanwhile
    /// (AI_PlayAni, AI_Wait in turn, e.g. New Balance: T_MAGRUN_2_HEASHOOT, 1 s, T_HEASHOOT_2_STAND when Xardas heals
    /// him), otherwise it stands at ease. Animations that lift or lower the whole body are VrHeroDownPose's.
    /// </summary>
    public class VrHeroScenePose : IDisposable
    {
        [Inject] private readonly CutsceneCameraService _cutsceneCameraService;

        private const string _standingAnimation = "S_RUN";
        // The people around him stand with it (their routines). Without it he stood ready to fight, arms away from the body.
        private const string _relaxedOverlay = "HUMANS_RELAXED.MDS";
        private static readonly string[] _idleAnimations =
        {
            "R_SCRATCHHEAD", "R_SCRATCHLSHOULDER", "R_SCRATCHRSHOULDER", "R_LEGSHAKE", "T_BORINGKICK"
        };
        private const float _minIdlePause = 5f;
        private const float _maxIdlePause = 12f;
        // Output's gestures while the hero talks (T_DIALOGGESTURE_01..).
        private const string _dialogGesturePrefix = "T_DIALOGGESTURE_";

        // An animation, or the seconds to wait (Animation = null).
        private readonly Queue<(string Animation, float Seconds)> _steps = new();
        private string _animation;
        private float _waitUntil;
        private float _nextIdleTime;

        public void Initialize()
        {
            GlobalEventDispatcher.HeroAnimationRequested.AddListener(OnHeroAnimationRequested);
            GlobalEventDispatcher.HeroWaitRequested.AddListener(OnHeroWaitRequested);
            GlobalEventDispatcher.CutsceneCameraEnded.AddListener(OnCutsceneCameraEnded);
            GlobalEventDispatcher.HeroLineEnded.AddListener(OnHeroLineEnded);
        }

        public void Dispose()
        {
            GlobalEventDispatcher.HeroAnimationRequested.RemoveListener(OnHeroAnimationRequested);
            GlobalEventDispatcher.HeroWaitRequested.RemoveListener(OnHeroWaitRequested);
            GlobalEventDispatcher.CutsceneCameraEnded.RemoveListener(OnCutsceneCameraEnded);
            GlobalEventDispatcher.HeroLineEnded.RemoveListener(OnHeroLineEnded);
        }

        /// <summary>
        /// His line is over or skipped: he stops talking with his hands, too.
        /// </summary>
        private void OnHeroLineEnded()
        {
            if (_animation != null && _animation.StartsWith(_dialogGesturePrefix, StringComparison.OrdinalIgnoreCase))
                _animation = null;

            var count = _steps.Count;
            for (var i = 0; i < count; i++)
            {
                var step = _steps.Dequeue();
                if (step.Animation == null ||
                    !step.Animation.StartsWith(_dialogGesturePrefix, StringComparison.OrdinalIgnoreCase))
                    _steps.Enqueue(step);
            }
        }

        private void OnHeroAnimationRequested(string animation)
        {
            // Nobody watches: gestures of the hero aren't shown to the player in his own body.
            if (_cutsceneCameraService.IsPlaying)
                _steps.Enqueue((animation, 0f));
        }

        private void OnHeroWaitRequested(float seconds)
        {
            if (_cutsceneCameraService.IsPlaying)
                _steps.Enqueue((null, seconds));
        }

        private void OnCutsceneCameraEnded(string cameraName)
        {
            _steps.Clear();
            _animation = null;
            _waitUntil = 0f;
        }

        /// <summary>
        /// An animation holds its last frame until the next one. After the last one he stands like his overlay tells him
        /// (New Balance's PRE_START.MDS: holding his belly).
        /// </summary>
        public void Update(VRHeroBodyAnimator animator)
        {
            while (_steps.Count > 0 && IsStepDone(animator))
            {
                var (animation, seconds) = _steps.Dequeue();
                if (animation == null)
                {
                    _waitUntil = Time.time + seconds;
                    continue;
                }
                if (!animator.HasAnimation(animation))
                    continue;

                _animation = animation;
                Logger.Log($"[VRHeroBody] Scene animation {animation}", LogCat.VR);
            }

            if (_steps.Count == 0 && IsStepDone(animator))
                _animation = null;

            // An overlay of the scripts knows better how he stands. VrHeroLocomotion sets it anew after the shot.
            var isRelaxed = string.IsNullOrEmpty(animator.ScriptOverlay);
            animator.OverlayOverride = isRelaxed ? _relaxedOverlay : null;
            if (isRelaxed)
                MoveNowAndThen(animator);

            animator.Play(_animation ?? _standingAnimation);
            animator.Update(Time.deltaTime);
        }

        /// <summary>
        /// Standing around he scratches himself or shifts his weight, like the NPCs. Never instead of a script's step.
        /// </summary>
        private void MoveNowAndThen(VRHeroBodyAnimator animator)
        {
            if (_animation != null || Time.time < _waitUntil)
            {
                _nextIdleTime = Time.time + Random.Range(_minIdlePause, _maxIdlePause);
                return;
            }
            if (Time.time < _nextIdleTime)
                return;

            var idle = _idleAnimations[Random.Range(0, _idleAnimations.Length)];
            if (animator.HasAnimation(idle))
                _animation = idle;
            _nextIdleTime = Time.time + Random.Range(_minIdlePause, _maxIdlePause);
        }

        private bool IsStepDone(VRHeroBodyAnimator animator)
        {
            return Time.time >= _waitUntil && (_animation == null || animator.IsDone(_animation));
        }
    }
}
