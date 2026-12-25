using System;
using System.Collections.Generic;
using Gothic.Core;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Context;
using Gothic.Core.Models.Movement;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services.Context;
using Gothic.Core.Services.Npc;
using Gothic.VR.Interaction.Components;
using Gothic.VR.Interaction.Ports;
using Gothic.VR.Models;
using Gothic.VR.Services;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;
using Object = UnityEngine.Object;

namespace Gothic.VR.Adapters.Player
{
    /// <summary>
    /// Accessibility option heroFallMode "move with the body" (VRPlayerService.HeroFallMode, the default): knocked out
    /// (HeroKnockedOut) or dead (HeroDied) the body falls on its back (T_STAND_2_WOUNDEDB, S_WOUNDEDB / T_DEADB,
    /// S_DEADB) and stands up again (HeroRecovered: T_WOUNDEDB_2_STAND); put to sleep (HeroFellAsleep) it lies down
    /// like ZS_MagicSleep (T_STAND_2_VICTIM_SLE, S_VICTIM_SLE) and gets up on HeroWokeUp (T_VICTIM_SLE_2_STAND).
    /// The camera follows the animated head down and up - only its height (IVrRig.CameraYOffset,
    /// like a transformation); the body lies out from under it, so the view never moves sideways and where you look
    /// stays yours. It only follows the hero's events: FightService decides death and the locks, VRPlayer opens the
    /// death menu. Tells VRPlayerService whether a body that can fall exists (SetHeroFallBody); "blink" leaves the
    /// view to VrKnockoutView.
    /// A fall flat (HeroLanded, IsLying: deeper than 2 m - not tied to the damage) lands him lying in the landing's
    /// FallPose (T_FALL_2_FALLEN, S_FALLEN, T_FALLEN_2_STAND, on his back FALLB/FALLENB) at HeroFallService's times
    /// (HeroLanding.StandUpStart / StandUpEnd, the same as its walking lock) - whatever heroFallMode is; the Immersion
    /// option heroLandingView decides whether the camera goes with the head (VRPlayerService.HeroLandingView, default:
    /// it stays at the player's head). Killed by the fall, he stays lying dead (S_DEAD, on his back S_DEADB). A
    /// teleport (IVrRig.Teleported, also a ledge or ladder exit) ends the lying landing at once, like the walking lock.
    /// A script's animation on the hero that moves the whole body (HeroAnimationRequested, e.g. New Balance's intro:
    /// T_STAND_2_HEROSUMMON, T_HEROSUMMON_2_STAND) plays the same way, the player can't walk meanwhile.
    /// Worker of VRHeroBody (new().Inject(), Initialize, Bind, Dispose).
    /// </summary>
    public class VrHeroDownPose
    {
        [Inject] private readonly VRPlayerService _vrPlayerService;
        [Inject] private readonly NpcService _npcService;
        [Inject] private readonly AnimationService _animationService;
        [Inject] private readonly ContextInteractionService _contextInteractionService;

        /// <summary>
        /// Why the body lies. Asked for together, the stronger one wins: dead, knocked out, asleep, a lying landing, a
        /// script's animation.
        /// </summary>
        private enum DownReason
        {
            None,
            Script,
            Landing,
            Asleep,
            Knockout,
            Dead
        }

        private const float _downFloorMargin = 0.03f;
        private const float _minDownEyeHeight = 0.2f;
        // A script's animation moves the whole body if it lifts or lowers its root by this much (m) - gestures don't.
        private const float _minScriptRootHeight = 0.25f;
        // The eyes are back where they were (m): the last script animation ended standing.
        private const float _standingEyeTolerance = 0.2f;
        // Lying or kneeling at the end: the script's next animation should come, but never holds the player longer.
        private const float _maxScriptHoldSeconds = 10f;
        // The neck sits this far below the eyes (scaled with the body).
        private readonly float _neckBelowEyes;
        private readonly Action _solveArms;

        // Why the body lies now (None: it stands) and whether it gets up from it.
        private DownReason _downReason;
        private bool _isRising;
        // The hero's state from the events (HeroKnockedOut, HeroRecovered, HeroDied, HeroFellAsleep, HeroWokeUp,
        // LoadGameStart).
        private bool _isKnockedOut;
        private bool _isDead;
        private bool _isAsleep;
        // A lying landing (HeroLanded) to lie down for or lying now, and when it was raised - its times count from
        // then.
        private HeroLanding? _landing;
        private float _landedTime;
        // The hands' physics before the hero went down.
        private readonly Dictionary<VrPhysicsHand, bool> _physicalBeforeDown = new();
        private readonly Queue<string> _downAnimations = new();
        private string _downAnimation;
        private Vector3 _downForward;
        private float _downBaseCameraOffset;
        private float _downStartEyeHeight = -1f;
        // The script's animations still to play. For the playing one: when it ended and the floor below the body.
        private readonly Queue<string> _scriptAnimations = new();
        private float _scriptHoldTime = -1f;
        private float? _scriptFloorOffset;
        private float _scriptStartRootHeight;
        // The head before the script moved it: its turn since then takes the eyes along.
        private Quaternion _scriptStartHeadRotation = Quaternion.identity;
        private float _eyeHeight;
        private bool _isMenuOpen;
        private bool _isEnabled = true;
        private Transform[] _bodyBones;

        private GameObject _body;
        private VRHeroBodyAnimator _animator;
        private Transform _headBone;
        private VrHeroArmIk _leftArm;
        private VrHeroArmIk _rightArm;
        private IVrRig _rig;

        /// <param name="neckBelowEyes">The neck sits this far below the eyes (scaled with the body).</param>
        /// <param name="solveArms">The arms reach for the VR hands (not while dead).</param>
        public VrHeroDownPose(float neckBelowEyes, Action solveArms)
        {
            _neckBelowEyes = neckBelowEyes;
            _solveArms = solveArms;
        }

        public void Initialize()
        {
            // Built while he's already down (a body created later): once from his state, then by the events.
            var bodyState = _npcService.GetHeroContainer()?.Props?.BodyState;
            _isDead = bodyState == VmGothicEnums.BodyState.BsDead;
            _isKnockedOut = bodyState == VmGothicEnums.BodyState.BsUnconscious;

            GlobalEventDispatcher.HeroKnockedOut.AddListener(OnHeroKnockedOut);
            GlobalEventDispatcher.HeroRecovered.AddListener(OnHeroRecovered);
            GlobalEventDispatcher.HeroDied.AddListener(OnHeroDied);
            GlobalEventDispatcher.HeroFellAsleep.AddListener(OnHeroFellAsleep);
            GlobalEventDispatcher.HeroWokeUp.AddListener(OnHeroWokeUp);
            GlobalEventDispatcher.HeroLanded.AddListener(OnHeroLanded);
            GlobalEventDispatcher.LoadGameStart.AddListener(OnLoadGameStart);
            GlobalEventDispatcher.MenuOpened.AddListener(OnMenuOpened);
            GlobalEventDispatcher.MenuClosed.AddListener(OnMenuClosed);
            UpdateFallCameraOwner();
        }

        public void Dispose()
        {
            GlobalEventDispatcher.HeroKnockedOut.RemoveListener(OnHeroKnockedOut);
            GlobalEventDispatcher.HeroRecovered.RemoveListener(OnHeroRecovered);
            GlobalEventDispatcher.HeroDied.RemoveListener(OnHeroDied);
            GlobalEventDispatcher.HeroFellAsleep.RemoveListener(OnHeroFellAsleep);
            GlobalEventDispatcher.HeroWokeUp.RemoveListener(OnHeroWokeUp);
            GlobalEventDispatcher.HeroLanded.RemoveListener(OnHeroLanded);
            GlobalEventDispatcher.LoadGameStart.RemoveListener(OnLoadGameStart);
            GlobalEventDispatcher.MenuOpened.RemoveListener(OnMenuOpened);
            GlobalEventDispatcher.MenuClosed.RemoveListener(OnMenuClosed);
            EndDown();
            SetRig(null);
            _body = null;
            _vrPlayerService.SetHeroFallBody(false);
        }

        /// <summary>
        /// The (re)built body - or none (null: it couldn't be built).
        /// </summary>
        public void Bind(GameObject body, VRHeroBodyAnimator animator, Transform headBone, VrHeroArmIk leftArm,
            VrHeroArmIk rightArm)
        {
            _body = body;
            _animator = animator;
            _headBone = headBone;
            _leftArm = leftArm;
            _rightArm = rightArm;
            _bodyBones = null;
            // Rebuilt during a script's animation (New Balance's intro changes the armor): the new body goes on.
            if (_downReason == DownReason.Script && _downAnimation != null)
                _animator?.Play(_downAnimation);
            UpdateFallCameraOwner();
        }

        /// <summary>
        /// The body is disabled: up at once, the knockout view lowers the camera itself meanwhile.
        /// </summary>
        public void SetEnabled(bool isEnabled)
        {
            _isEnabled = isEnabled;
            if (!isEnabled)
                EndDown();
            UpdateFallCameraOwner();
        }

        private void UpdateFallCameraOwner()
        {
            _vrPlayerService.SetHeroFallBody(_isEnabled && _body != null && _animator != null && _animator.IsValid &&
                                             _headBone != null);
        }

        private void OnHeroKnockedOut(NpcContainer hero)
        {
            _isKnockedOut = true;
        }

        private void OnHeroRecovered()
        {
            _isKnockedOut = false;
        }

        private void OnHeroDied(NpcContainer killer)
        {
            _isDead = true;
        }

        private void OnHeroFellAsleep(NpcContainer hero)
        {
            _isAsleep = true;
        }

        private void OnHeroWokeUp()
        {
            _isAsleep = false;
        }

        /// <summary>
        /// Raised before the fall's damage: a deadly fall's HeroDied comes in the same frame, before UpdateDown.
        /// </summary>
        private void OnHeroLanded(HeroLanding landing)
        {
            if (!landing.IsLying)
                return;
            _landing = landing;
            _landedTime = Time.time;
        }

        /// <summary>
        /// Plays a script's animation on the hero (VRHeroBody routes AI_PlayAni here first)?
        /// </summary>
        public bool IsPlayingScript => _downReason == DownReason.Script || _scriptAnimations.Count > 0;

        /// <summary>
        /// AI_PlayAni on the hero: true if this pose plays it. Only animations that move the whole body - and what
        /// follows them - take him over.
        /// </summary>
        public bool TryTakeScriptAnimation(string animation)
        {
            if (_animator == null || !_animator.IsValid || !_animator.HasAnimation(animation))
            {
                Logger.Log($"[VRHeroBody] Script animation {animation}: no body or not in its model", LogCat.VR);
                return false;
            }

            if (!IsPlayingScript && !IsWholeBodyAnimation(animation))
                return false;

            _scriptAnimations.Enqueue(animation);
            return true;
        }

        private bool IsWholeBodyAnimation(string animation)
        {
            return _animationService.TryGetRootHeightOffsets(animation, _animator.MdsBase, _animator.MdsOverlay,
                       out var first, out var last) &&
                   Mathf.Max(Mathf.Abs(first), Mathf.Abs(last)) >= _minScriptRootHeight;
        }

        private void OnLoadGameStart()
        {
            // A loaded game: up at once, the loading screen covers it.
            _isKnockedOut = false;
            _isDead = false;
            _isAsleep = false;
            EndDown();
        }

        /// <summary>
        /// The rig whose teleports end a lying landing (UpdateDown gives it every frame, Dispose none).
        /// </summary>
        private void SetRig(IVrRig rig)
        {
            if (ReferenceEquals(rig, _rig))
                return;
            if (_rig != null)
                _rig.Teleported -= OnTeleported;
            _rig = rig;
            if (_rig != null)
                _rig.Teleported += OnTeleported;
        }

        /// <summary>
        /// Teleported (thumbstick, Marvin, scripts, a ledge or ladder exit): a lying landing ends at once - he arrives
        /// standing, HeroFallService ends the walking lock too. Dead, knocked out or asleep he stays down.
        /// </summary>
        private void OnTeleported(Vector3 feetPosition)
        {
            if (_downReason == DownReason.Landing)
            {
                Logger.Log("[VRHeroBody] Teleported - the lying landing ends", LogCat.VR);
                EndDown();
            }
            else if (_downReason == DownReason.None)
                _landing = null;
        }

        private void OnMenuOpened(GameObject menu)
        {
            _isMenuOpen = true;
        }

        private void OnMenuClosed()
        {
            _isMenuOpen = false;
        }

        /// <summary>
        /// The body lies, falls or stands up (per frame, it's an animation). True while it drives the body.
        /// </summary>
        public bool UpdateDown(Transform head, float feetY, float standingScale, IVrRig rig)
        {
            SetRig(rig);
            var isDown = _isDead || _isKnockedOut || _isAsleep;
            if (!isDown && _downReason == DownReason.Dead)
            {
                EndDown();
                return false;
            }
            // A landing whose lying is over before the body could lie down (no body update meanwhile) is forgotten.
            if (_landing.HasValue && _downReason == DownReason.None &&
                Time.time - _landedTime >= _landing.Value.StandUpStart)
                _landing = null;
            // A lying landing lies down in either heroFallMode - "blink" is for knocked out, dead, asleep.
            // A script's animation neither: it's what the script shows.
            var isInAnyMode = !isDown && (_landing.HasValue || _scriptAnimations.Count > 0 ||
                                          _downReason is DownReason.Landing or DownReason.Script);
            if ((_vrPlayerService.HeroFallMode != VrHeroFallMode.MoveWithBody && !isInAnyMode) || _body == null ||
                _animator == null || !_animator.IsValid || _headBone == null || standingScale <= 0f)
            {
                EndDown();
                return false;
            }

            if (_downReason == DownReason.None)
            {
                if (!isDown && !_landing.HasValue && _scriptAnimations.Count == 0)
                    return false;
                StartDown(head, standingScale, feetY);
            }

            if (_isDead && _downReason != DownReason.Dead)
            {
                // Lying dies in its own pose, getting up falls dead from standing.
                var dying = _isRising ? VrHeroDownAnimations.Dead : GetAnimations(_downReason);
                SetDownAnimations(dying.ToDead, dying.LyingDead);
                SetDownReason(DownReason.Dead);
            }
            // Knocked out while asleep (the hit woke him), while getting up or lying after a fall.
            else if (!_isDead && _isKnockedOut &&
                     (_isRising || _downReason is DownReason.Asleep or DownReason.Landing or DownReason.Script))
                LieDown(DownReason.Knockout);
            else if (!isDown && _downReason == DownReason.Landing && !_isRising)
                UpdateLanding();
            else if (!_isDead && !_isKnockedOut && _isAsleep && (_isRising || _downReason == DownReason.Script))
                LieDown(DownReason.Asleep);
            else if (!isDown && !_isRising && _downReason is DownReason.Knockout or DownReason.Asleep)
                GetUp();
            else if (_downReason == DownReason.Script && UpdateScriptAnimations())
            {
                EndDown();
                return false;
            }

            if (_downAnimation != null && _animator.IsDone(_downAnimation) && _downAnimations.Count > 0)
            {
                _downAnimation = _downAnimations.Dequeue();
                _animator.Play(_downAnimation);
            }
            if (_isRising && IsUp())
            {
                EndDown();
                return false;
            }

            // The pose: the body keeps its size and direction, lies on the floor (lowest bone), the head under the
            // eyes.
            var scale = standingScale;
            var bodyTransform = _body.transform;
            bodyTransform.localScale = Vector3.one * scale;
            bodyTransform.SetPositionAndRotation(new Vector3(head.position.x, feetY, head.position.z),
                Quaternion.LookRotation(_downForward));
            // What a script shows is his whole body, the player's hands don't belong to it.
            _animator.IsAnimatingArms = _downReason == DownReason.Script;
            _animator.Update(Time.deltaTime);

            if (_bodyBones == null || _bodyBones.Length == 0 || _bodyBones[0] == null)
                _bodyBones = GetFloorBones();
            var lowestY = float.MaxValue;
            for (var i = 0; i < _bodyBones.Length; i++)
            {
                var bone = _bodyBones[i];
                if (bone != null && bone != bodyTransform)
                    lowestY = Mathf.Min(lowestY, bone.position.y);
            }
            var floorOffset = lowestY < float.MaxValue ? feetY + _downFloorMargin * scale - lowestY : 0f;
            // From the neck to the eyes.
            var toEyes = Vector3.up * (_neckBelowEyes * scale);
            if (_downReason == DownReason.Script)
            {
                // A script's animation can lift him off the floor: the floor below his first, standing pose counts,
                // from there he goes up and down like the animation.
                if (_scriptFloorOffset == null)
                {
                    _scriptFloorOffset = floorOffset;
                    _scriptStartRootHeight = _animator.RootHeight;
                }
                floorOffset = _scriptFloorOffset.Value + (_animator.RootHeight - _scriptStartRootHeight) * scale;

                // Bent back or lying, the eyes aren't above the neck - the view was inside the chest.
                var headTurn = _headBone.rotation * Quaternion.Inverse(_scriptStartHeadRotation);
                toEyes = headTurn * toEyes;
                _vrPlayerService.HeroScriptLookPitch =
                    Mathf.Asin(Mathf.Clamp((headTurn * _downForward).y, -1f, 1f)) * Mathf.Rad2Deg;
            }
            var eyes = _headBone.position + toEyes;
            bodyTransform.position += new Vector3(head.position.x - eyes.x, floorOffset, head.position.z - eyes.z);

            // The eyes go with the animated head, relative to where they were when he fell (StartDown).
            var eyeHeight = _headBone.position.y + toEyes.y - feetY;
            _eyeHeight = eyeHeight;
            if (_downStartEyeHeight < 0f)
                _downStartEyeHeight = eyeHeight;
            if (IsRigAlive() && IsCameraOnBody())
                _rig.CameraYOffset = _downBaseCameraOffset +
                                     Mathf.Max(eyeHeight, _minDownEyeHeight) - _downStartEyeHeight;

            // Dead, the arms stay in the death pose - reaching for the controllers, the player moved his own corpse.
            if (_downReason is not (DownReason.Dead or DownReason.Script))
                _solveArms();
            // ...and the corpse goes while the menu is open: lying in front of the low camera, it was in the way.
            SetBodyShown(_downReason != DownReason.Dead || !_isMenuOpen);
            return true;
        }

        /// <summary>
        /// Lying after a fall flat until HeroFallService's stand-up time (HeroLanding.StandUpStart) - the landing and
        /// lying play in the queue meanwhile - then standing up.
        /// </summary>
        private void UpdateLanding()
        {
            if (Time.time - _landedTime < _landing.Value.StandUpStart)
                return;
            GetUp();
            Logger.Log($"[VRHeroBody] Lying landing - getting up ({_landing.Value.Pose.StandUp})", LogCat.VR);
        }

        /// <summary>
        /// Plays the script's animations in turn. True once the last one is over: it ended standing, or nothing
        /// followed for _maxScriptHoldSeconds.
        /// </summary>
        private bool UpdateScriptAnimations()
        {
            var isLooping = _downAnimation != null && _animationService
                .GetTrack(_downAnimation, _animator.MdsBase, _animator.MdsOverlay)?.IsLooping == true;
            if (_downAnimation != null && !isLooping && !_animator.IsDone(_downAnimation))
                return false;

            if (_scriptAnimations.Count > 0)
            {
                PlayNextScriptAnimation();
                return false;
            }

            if (_scriptHoldTime < 0f)
                _scriptHoldTime = Time.time;
            return Mathf.Abs(_eyeHeight - _downStartEyeHeight) < _standingEyeTolerance ||
                   Time.time - _scriptHoldTime >= _maxScriptHoldSeconds;
        }

        private void PlayNextScriptAnimation()
        {
            _scriptHoldTime = -1f;
            SetDownAnimations(_scriptAnimations.Dequeue());
            Logger.Log($"[VRHeroBody] Script animation {_downAnimation} - the view goes with the head", LogCat.VR);
        }

        /// <summary>
        /// The hero stays where he is while a script moves his body, and cutscene cameras leave him the view.
        /// </summary>
        private void SetScriptPose(bool isScriptPose)
        {
            if (_vrPlayerService.IsHeroScriptPose == isScriptPose)
                return;

            _vrPlayerService.IsHeroScriptPose = isScriptPose;
            _vrPlayerService.HeroScriptLookPitch = 0f;
            if (isScriptPose)
                _contextInteractionService.LockPlayer(PlayerLocks.ScriptAnimation, PlayerControls.InPlace);
            else
                _contextInteractionService.UnlockPlayer(PlayerLocks.ScriptAnimation);
        }

        /// <summary>
        /// Getting up is over: a landing at HeroFallService's time (HeroLanding.StandUpEnd, its walking lock ends
        /// then), the others when their animation is done.
        /// </summary>
        private bool IsUp()
        {
            if (_downReason == DownReason.Landing && _landing.HasValue)
                return Time.time - _landedTime >= _landing.Value.StandUpEnd;
            return _downAnimation == null || _animator.IsDone(_downAnimation);
        }

        /// <summary>
        /// A lying landing's camera stays at the player's head unless heroLandingView "move with the body" - the
        /// others always follow the animated head.
        /// </summary>
        private bool IsCameraOnBody()
        {
            return _downReason != DownReason.Landing ||
                   _vrPlayerService.HeroLandingView == VrHeroLandingView.MoveWithBody;
        }

        /// <summary>
        /// Lying on the floor (knocked out, dead, asleep), the hands follow
        /// the controllers without physics - the physical hands bounced on the floor and shook the lying body.
        /// </summary>
        private void SetHandsThroughFloor(bool isDown)
        {
            var hands = _vrPlayerService.VRContextInteractionService?.PhysicsHands;
            if (hands == null)
                return;

            if (isDown)
            {
                for (var i = 0; i < hands.Count; i++)
                {
                    var hand = hands[i];
                    if (hand == null || _physicalBeforeDown.ContainsKey(hand))
                        continue;
                    _physicalBeforeDown[hand] = hand.IsPhysical;
                    hand.IsPhysical = false;
                }
                return;
            }

            foreach (var (hand, wasPhysical) in _physicalBeforeDown)
            {
                if (hand != null)
                    hand.IsPhysical = wasPhysical;
            }
            _physicalBeforeDown.Clear();
        }

        /// <summary>
        /// The bones that put the lying body on the floor (its lowest one).
        /// Not the arms - they follow the controllers, a hand moved down to the floor lifted the whole body and the
        /// camera with it (the floor "pushed" the player up, the view shook).
        /// </summary>
        private Transform[] GetFloorBones()
        {
            var bones = _body.GetComponentsInChildren<Transform>();

            var leftUpper = _leftArm?.Upper;
            var rightUpper = _rightArm?.Upper;
            return Array.FindAll(bones, bone =>
                (leftUpper == null || !bone.IsChildOf(leftUpper)) &&
                (rightUpper == null || !bone.IsChildOf(rightUpper)));
        }

        /// <summary>
        /// Knocked out he falls wounded (T_STAND_2_WOUNDEDB), dead straight from standing (T_DEADB), asleep like
        /// ZS_MagicSleep (T_STAND_2_VICTIM_SLE), after a fall flat in its pose. The camera's
        /// start height is the standing pose of the frame before: the first frame of a fall can already be low
        /// (T_DEADB), then the camera never went down.
        /// </summary>
        private void StartDown(Transform head, float standingScale, float feetY)
        {
            _downForward = Vector3.ProjectOnPlane(_body.transform.forward, Vector3.up);
            if (_downForward.sqrMagnitude < 0.0001f)
                _downForward = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            _downForward = _downForward.sqrMagnitude < 0.0001f ? Vector3.forward : _downForward.normalized;

            _downBaseCameraOffset = IsRigAlive() ? _rig.CameraYOffset : 0f;
            _downStartEyeHeight = _headBone.position.y + _neckBelowEyes * standingScale - feetY;
            _scriptStartHeadRotation = _headBone.rotation;
            _bodyBones = null;
            _animator.ClearOverlay();
            SetHandsThroughFloor(true);
            _vrPlayerService.IsHeroBodyDown = true;

            var reason = _isDead ? DownReason.Dead
                : _isKnockedOut ? DownReason.Knockout
                : _isAsleep ? DownReason.Asleep
                : _landing.HasValue ? DownReason.Landing
                : DownReason.Script;
            if (reason == DownReason.Script)
            {
                SetDownReason(reason);
                PlayNextScriptAnimation();
                return;
            }

            if (reason == DownReason.Dead && _landing.HasValue)
            {
                // Killed by the fall: he lands on his face or back and stays there.
                var fall = GetAnimations(DownReason.Landing);
                SetDownAnimations(fall.Down, fall.LyingDead);
                SetDownReason(DownReason.Dead);
            }
            else
                LieDown(reason);

            if (reason == DownReason.Landing)
                Logger.Log($"[VRHeroBody] Lying landing ({_landing.Value.Pose.Landing}) - body lies down, camera " +
                           (IsCameraOnBody() ? "follows its head" : "stays at the player's head"), LogCat.VR);
            else
                Logger.Log("[VRHeroBody] Hero down - body falls, camera follows its head", LogCat.VR);
        }

        /// <summary>
        /// Goes down for this reason and lies (its down and lying animations). Only a landing keeps the landing.
        /// </summary>
        private void LieDown(DownReason reason)
        {
            var animations = GetAnimations(reason);
            SetDownReason(reason);
            SetDownAnimations(animations.Down, animations.Lying);
        }

        /// <summary>
        /// Gets up from the reason he lies for (its up animation).
        /// </summary>
        private void GetUp()
        {
            SetDownAnimations(GetAnimations(_downReason).Up);
            _isRising = true;
        }

        private void SetDownReason(DownReason reason)
        {
            _downReason = reason;
            _isRising = false;
            if (reason != DownReason.Landing)
                _landing = null;
            if (reason != DownReason.Script)
                _scriptAnimations.Clear();
            _scriptFloorOffset = null;
            SetScriptPose(reason == DownReason.Script);
        }

        private VrHeroDownAnimations GetAnimations(DownReason reason)
        {
            return reason switch
            {
                DownReason.Knockout => VrHeroDownAnimations.Knockout,
                DownReason.Asleep => VrHeroDownAnimations.Asleep,
                DownReason.Landing => VrHeroDownAnimations.Of(_landing?.Pose ?? FallPose.Front),
                _ => VrHeroDownAnimations.Dead
            };
        }

        /// <summary>
        /// Plays these in turn - missing ones (null, or not in the hero's model) are left out.
        /// </summary>
        private void SetDownAnimations(string first, string second = null)
        {
            _downAnimations.Clear();
            if (first != null && _animator.HasAnimation(first))
                _downAnimations.Enqueue(first);
            if (second != null && _animator.HasAnimation(second))
                _downAnimations.Enqueue(second);
            _downAnimation = _downAnimations.Count > 0 ? _downAnimations.Dequeue() : null;
            if (_downAnimation != null)
                _animator.Play(_downAnimation);
        }

        /// <summary>
        /// Back to the normal body; the camera height as before the fall.
        /// </summary>
        private void EndDown()
        {
            _landing = null;
            _scriptAnimations.Clear();
            if (_downReason == DownReason.None)
                return;

            SetDownReason(DownReason.None);
            SetBodyShown(true);
            SetHandsThroughFloor(false);
            _vrPlayerService.IsHeroBodyDown = false;
            _downAnimation = null;
            _downAnimations.Clear();
            if (IsRigAlive())
                _rig.CameraYOffset = _downBaseCameraOffset;
            Logger.Log("[VRHeroBody] Hero up again - camera height restored", LogCat.VR);
        }

        private void SetBodyShown(bool isShown)
        {
            if (_body != null && _body.activeSelf != isShown)
                _body.SetActive(isShown);
        }

        private bool IsRigAlive()
        {
            return _rig != null && !(_rig is Object rigObject && rigObject == null);
        }
    }
}
