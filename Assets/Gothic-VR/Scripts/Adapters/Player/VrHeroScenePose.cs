using System;
using System.Collections.Generic;
using Gothic.Core;
using Gothic.Core.Logging;
using Gothic.Core.Services.Vobs;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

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

        // An animation, or the seconds to wait (Animation = null).
        private readonly Queue<(string Animation, float Seconds)> _steps = new();
        private string _animation;
        private float _waitUntil;

        public void Initialize()
        {
            GlobalEventDispatcher.HeroAnimationRequested.AddListener(OnHeroAnimationRequested);
            GlobalEventDispatcher.HeroWaitRequested.AddListener(OnHeroWaitRequested);
            GlobalEventDispatcher.CutsceneCameraEnded.AddListener(OnCutsceneCameraEnded);
        }

        public void Dispose()
        {
            GlobalEventDispatcher.HeroAnimationRequested.RemoveListener(OnHeroAnimationRequested);
            GlobalEventDispatcher.HeroWaitRequested.RemoveListener(OnHeroWaitRequested);
            GlobalEventDispatcher.CutsceneCameraEnded.RemoveListener(OnCutsceneCameraEnded);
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

            animator.Play(_animation ?? _standingAnimation);
            animator.Update(Time.deltaTime);
        }

        private bool IsStepDone(VRHeroBodyAnimator animator)
        {
            return Time.time >= _waitUntil && (_animation == null || animator.IsDone(_animation));
        }
    }
}
