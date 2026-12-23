using System;
using System.Collections.Generic;
using Gothic.Core;
using Gothic.Core.Const;
using Gothic.Core.Domain.Npc;
using Gothic.Core.Logging;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services.Vobs;
using Gothic.VR.Services;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;
using Random = UnityEngine.Random;

namespace Gothic.VR.Adapters.Player
{
    /// <summary>
    /// The hero's body while a cutscene camera shows it from outside: it plays what the scripts tell the hero meanwhile
    /// (AI_PlayAni, AI_PlayAniBS, AI_UseItemToState's transitions, AI_Wait in turn, e.g. New Balance:
    /// T_MAGRUN_2_HEASHOOT, 1 s, T_HEASHOOT_2_STAND when Xardas heals him), otherwise it stands at ease. Animations
    /// that lift or lower the whole body are VrHeroDownPose's.
    /// Weapons (AI_DrawWeapon, AI_ReadyMeleeWeapon, AI_ReadyRangedWeapon, AI_ReadySpell, AI_RemoveWeapon) in the same
    /// order: Gothic's whole standing draw (WeaponDrawRules: t_Run_2_1H, t_1H_2_1HRun), the weapon goes from the belt
    /// or back into the body's hand at the animation's DEF_FIGHTMODE frame (VrHeroBodyWeapons, with its sound), then he
    /// stands in s_1HRun until it's sheathed the same way backwards. When the camera ends, the weapon goes back to the
    /// body slot - VrHeroScriptWeaponService puts the real one into the VR hand.
    /// </summary>
    public class VrHeroScenePose : IDisposable
    {
        [Inject] private readonly CutsceneCameraService _cutsceneCameraService;
        [Inject] private readonly VRWeaponService _vrWeaponService;
        [Inject] private readonly VRPlayerService _vrPlayerService;

        private const string _standingAnimation = "S_RUN";
        // The people around him stand with it (their routines). Without it he stood ready to fight, arms away from the body.
        private const string _relaxedOverlay = "HUMANS_RELAXED.MDS";
        private static readonly string[] _idleAnimations =
        {
            "R_SCRATCHHEAD", "R_SCRATCHLSHOULDER", "R_SCRATCHRSHOULDER", "R_LEGSHAKE", "T_BORINGKICK"
        };
        private const float _minIdlePause = 5f;
        private const float _maxIdlePause = 12f;

        private readonly VrHeroBodyWeapons _weapons;
        private readonly Queue<VrHeroSceneStep> _steps = new();
        private string _animation;
        private float _waitUntil;
        private float _nextIdleTime;

        // How he stands between the steps: S_RUN, with a drawn weapon its s_1HRun.
        private string _stance = _standingAnimation;
        // The fight mode of the body's draws (NoWeapon: nothing drawn) and the weapon drawn (its sounds).
        private VmGothicEnums.WeaponState _drawnState = VmGothicEnums.WeaponState.NoWeapon;
        private ItemInstance _drawnItem;
        // The running step moves the weapon at this time (Time.time), null: none pending.
        private VrHeroSceneStep _weaponMoveStep;
        private float _weaponMoveTime;

        public VrHeroScenePose(VrHeroBodyWeapons weapons)
        {
            _weapons = weapons;
        }

        public void Initialize()
        {
            GlobalEventDispatcher.HeroAnimationRequested.AddListener(OnHeroAnimationRequested);
            GlobalEventDispatcher.HeroWaitRequested.AddListener(OnHeroWaitRequested);
            GlobalEventDispatcher.HeroWeaponDrawRequested.AddListener(OnHeroWeaponDrawRequested);
            GlobalEventDispatcher.HeroWeaponRemoveRequested.AddListener(OnHeroWeaponRemoveRequested);
            GlobalEventDispatcher.CutsceneCameraEnded.AddListener(OnCutsceneCameraEnded);
            GlobalEventDispatcher.HeroLineEnded.AddListener(OnHeroLineEnded);
        }

        public void Dispose()
        {
            GlobalEventDispatcher.HeroAnimationRequested.RemoveListener(OnHeroAnimationRequested);
            GlobalEventDispatcher.HeroWaitRequested.RemoveListener(OnHeroWaitRequested);
            GlobalEventDispatcher.HeroWeaponDrawRequested.RemoveListener(OnHeroWeaponDrawRequested);
            GlobalEventDispatcher.HeroWeaponRemoveRequested.RemoveListener(OnHeroWeaponRemoveRequested);
            GlobalEventDispatcher.CutsceneCameraEnded.RemoveListener(OnCutsceneCameraEnded);
            GlobalEventDispatcher.HeroLineEnded.RemoveListener(OnHeroLineEnded);
        }

        /// <summary>
        /// His line is over or skipped: he stops talking with his hands, too.
        /// </summary>
        private void OnHeroLineEnded()
        {
            if (_animation != null && IsGesture(_animation))
                _animation = null;

            var count = _steps.Count;
            for (var i = 0; i < count; i++)
            {
                var step = _steps.Dequeue();
                if (step.Animation == null || !IsGesture(step.Animation))
                    _steps.Enqueue(step);
            }
        }

        private static bool IsGesture(string animation)
        {
            return animation.StartsWith(DaedalusConst.DialogGesturePrefix, StringComparison.OrdinalIgnoreCase);
        }

        private void OnHeroAnimationRequested(string animation)
        {
            // Nobody watches: gestures of the hero aren't shown to the player in his own body.
            if (_cutsceneCameraService.IsPlaying)
                _steps.Enqueue(new VrHeroSceneStep { Animation = animation });
        }

        private void OnHeroWaitRequested(float seconds)
        {
            if (_cutsceneCameraService.IsPlaying)
                _steps.Enqueue(new VrHeroSceneStep { Seconds = seconds });
        }

        /// <summary>
        /// A script draws his weapon while the camera shows him: Gothic's standing draw for its fight mode. Fists and
        /// magic have their own (t_Run_2_FIST, t_Run_2_MAG), only without a weapon to move.
        /// </summary>
        private void OnHeroWeaponDrawRequested(ItemInstance item, VmGothicEnums.WeaponState weaponState)
        {
            if (!_cutsceneCameraService.IsPlaying || weaponState == _drawnState)
                return;
            // Another one drawn: that one goes first, like the engine.
            if (_drawnState != VmGothicEnums.WeaponState.NoWeapon)
                EnqueueWeaponSteps(_drawnState, isDrawing: false);

            _drawnState = weaponState;
            EnqueueWeaponSteps(weaponState, isDrawing: true, item);
            Logger.Log($"[VRHeroBody] Scene draw {weaponState} ({item?.Name ?? "no item"})", LogCat.VR);
        }

        private void OnHeroWeaponRemoveRequested()
        {
            if (!_cutsceneCameraService.IsPlaying || _drawnState == VmGothicEnums.WeaponState.NoWeapon)
                return;

            Logger.Log($"[VRHeroBody] Scene sheathe {_drawnState}", LogCat.VR);
            EnqueueWeaponSteps(_drawnState, isDrawing: false);
            _drawnState = VmGothicEnums.WeaponState.NoWeapon;
        }

        private void EnqueueWeaponSteps(VmGothicEnums.WeaponState weaponState, bool isDrawing,
            ItemInstance item = null)
        {
            var animations = isDrawing
                ? WeaponDrawRules.GetStandingDrawAnimations(weaponState)
                : WeaponDrawRules.GetStandingSheatheAnimations(weaponState);
            var moveStep = WeaponDrawRules.GetWeaponMoveStep(isDrawing);
            var isWeapon = WeaponDrawRules.IsWeapon(weaponState);
            for (var i = 0; i < animations.Length; i++)
            {
                _steps.Enqueue(new VrHeroSceneStep
                {
                    Animation = animations[i],
                    WeaponState = weaponState,
                    IsDrawing = isDrawing,
                    Item = item,
                    IsWeaponMove = isWeapon && i == moveStep,
                    Stance = i == animations.Length - 1
                        ? WeaponDrawRules.GetStance(isDrawing ? weaponState : VmGothicEnums.WeaponState.NoWeapon)
                        : null
                });
            }
        }

        private void OnCutsceneCameraEnded(string cameraName)
        {
            _steps.Clear();
            _animation = null;
            _waitUntil = 0f;
            _weaponMoveStep = null;
            _stance = _standingAnimation;
            _drawnState = VmGothicEnums.WeaponState.NoWeapon;
            _drawnItem = null;
            _weapons.MoveToHolsters();
        }

        /// <summary>
        /// An animation holds its last frame until the next one. After the last one he stands like his overlay tells him
        /// (New Balance's PRE_START.MDS: holding his belly), or in his drawn weapon's stance.
        /// </summary>
        public void Update(VRHeroBodyAnimator animator)
        {
            while (_steps.Count > 0 && IsStepDone(animator))
            {
                // The last step's weapon move if its frame didn't come (cut short): before the next step.
                MoveWeaponIfDue(isForced: true);

                var step = _steps.Dequeue();
                if (step.Stance != null)
                    _stance = step.Stance;
                if (step.Animation == null)
                {
                    _waitUntil = Time.time + step.Seconds;
                    continue;
                }
                if (!animator.HasAnimation(step.Animation))
                {
                    if (step.IsWeaponMove)
                        MoveWeapon(step);
                    continue;
                }

                _animation = step.Animation;
                if (step.IsWeaponMove)
                    StartWeaponMove(animator, step);
                Logger.Log($"[VRHeroBody] Scene animation {step.Animation}", LogCat.VR);
            }

            MoveWeaponIfDue(isForced: false);
            if (_steps.Count == 0 && IsStepDone(animator))
            {
                MoveWeaponIfDue(isForced: true);
                _animation = null;
            }

            // An overlay of the scripts knows better how he stands. VrHeroLocomotion sets it anew after the shot.
            var isRelaxed = string.IsNullOrEmpty(animator.ScriptOverlay);
            animator.OverlayOverride = isRelaxed ? _relaxedOverlay : null;
            if (isRelaxed)
                MoveNowAndThen(animator);

            if (!animator.Play(_animation ?? _stance))
                animator.Play(_standingAnimation);
            animator.Update(Time.deltaTime);
        }

        /// <summary>
        /// The weapon changes place at the animation's DEF_FIGHTMODE frame - without one, drawing at its start,
        /// sheathing at its end.
        /// </summary>
        private void StartWeaponMove(VRHeroBodyAnimator animator, VrHeroSceneStep step)
        {
            var eventTime = animator.GetFightModeEventTime(step.Animation);
            if (eventTime < 0f)
                eventTime = step.IsDrawing ? 0f : animator.GetTrack(step.Animation)?.Duration ?? 0f;
            _weaponMoveStep = step;
            _weaponMoveTime = Time.time + eventTime;
        }

        private void MoveWeaponIfDue(bool isForced)
        {
            if (_weaponMoveStep == null || (!isForced && Time.time < _weaponMoveTime))
                return;
            var step = _weaponMoveStep;
            _weaponMoveStep = null;
            MoveWeapon(step);
        }

        private void MoveWeapon(VrHeroSceneStep step)
        {
            if (step.IsDrawing)
                _drawnItem = step.Item;
            var isMoved = step.IsDrawing ? _weapons.MoveToHand(step.WeaponState) : _weapons.MoveToHolsters();
            var item = _drawnItem;
            if (!step.IsDrawing)
                _drawnItem = null;
            var rig = _vrPlayerService.Rig;
            if (isMoved && item != null && rig != null)
                _vrWeaponService.PlayDrawSound(item, rig.Root.position, step.IsDrawing);
        }

        /// <summary>
        /// Standing around he scratches himself or shifts his weight, like the NPCs. Never instead of a script's step,
        /// not with a weapon drawn.
        /// </summary>
        private void MoveNowAndThen(VRHeroBodyAnimator animator)
        {
            if (_animation != null || Time.time < _waitUntil ||
                !_stance.Equals(_standingAnimation, StringComparison.OrdinalIgnoreCase))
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
