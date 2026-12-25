using System.Collections.Generic;
using Gothic.Core;
using Gothic.Core.Const;
using Gothic.Core.Domain.Audio;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services.Audio;
using Gothic.Core.Services.Context;
using Gothic.Core.Services.Meshes;
using Gothic.Core.Services.Npc;
using Gothic.VR.Interaction.Models;
using Gothic.VR.Interaction.Ports;
using Gothic.VR.Services;
using Reflex.Attributes;
using UnityEngine;
using UnityEngine.Rendering;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters.Player
{
    /// <summary>
    /// DeveloperConfig.EnableVrHeroBody: the hero's own body (current armor) under the VR head - torso, legs and
    /// arms. The hands stay the VR hands: the model's hands and head are hidden (bones scaled to ~0), its arms reach
    /// for the VR hands with a two-bone IK (elbows down and out, VrHeroArmIk), the forearms roll with the hands. Legs
    /// and torso play the hero's Gothic animations (VRHeroBodyAnimator). Rebuilt when the armor changes
    /// (NpcVisualBodyChanged). No colliders. Not saved (rebuilt from the hero's visual).
    /// Backpack in a hand (BackpackInHandChanged): the sleeves are "rolled up" - the armor's forearms are cut off
    /// (VrHeroBodyMeshCutter) and the bare forearms of the hero's naked body mesh are skinned to the same skeleton
    /// instead, so the backpack's slots aren't hidden.
    /// Workers: VrHeroHands (the hero's fists as the VR hands, held items, arms on top), VrHeroDownPose (knocked out /
    /// dead / asleep body and camera, Accessibility option heroFallMode), VrHeroLocomotion (legs/torso animation, with
    /// VrHeroSwimPose for the water), VrHeroSleeves (rolled-up sleeves, arm meshes), VrHeroBodyMeshCutter (mesh
    /// cuts), VrHeroArmIk (arms), VrHeroKneel (kneeling at a chest), VrHeroCrouchHeight (the crouch button's camera
    /// height: the eyes of the sneak or kneel pose), VrHeroFace (lips and eyes in a cutscene), VrHeroScenePose and
    /// VrHeroOutsidePose (his animations and his place while a cutscene camera shows him), VrHeroBodyWeapons (the
    /// equipped weapons at the belt and on the back while not in a hand).
    /// VRHeroBody places the body and orchestrates them.
    /// </summary>
    public class VRHeroBody : MonoBehaviour
    {
        [Inject] private readonly NpcService _npcService;
        [Inject] private readonly MeshService _meshService;
        [Inject] private readonly AnimationService _animationService;
        [Inject] private readonly VRPlayerService _vrPlayerService;
        [Inject] private readonly VRSpellTransformService _vrSpellTransformService;
        [Inject] private readonly ContextInteractionService _contextInteractionService;
        [Inject] private readonly VRUiOnTopService _uiOnTopService;
        [Inject] private readonly AudioService _audioService;
        [Inject] private readonly GroundSoundService _groundSoundService;

        // The body's animations sound like an NPC's - steps by the ground below (*eventSFXGrnd). VRHeroMovement's
        // stride steps are off then (they stay the fallback for a body without animations), VRSwimDive sounds the
        // swimming.
        public static bool IsBodySounding { get; private set; }
        private const float _bodySoundVolume = 1f;
        private AudioSource _bodySoundSource;

        private const float _torsoBackOffset = 0.15f;
        private const float _hiddenBoneScale = 0.001f;
        // A copy of the head (and what sits on it - helmet, hood) that only casts the shadow: the head bone is scaled
        // away so the camera never sees inside it, the shadow had no head. Follows the head bone every frame.
        private Transform _shadowHead;
        private const float _minScale = 0.5f;
        private const float _maxScale = 1.3f;

        private GameObject _body;
        private string _builtVisual;
        // The hero's visual changed (and at the start): LateUpdate (re)builds the body once his props are set.
        private bool _isVisualDirty = true;
        // Rest pose: head bone above the lowest foot bone (the root isn't at the feet without an animation system).
        private float _modelHeadHeight = 1.6f;
        private Transform _headBone;
        // The neck sits this far below the eyes (scaled with the body).
        private const float _neckBelowEyes = 0.12f;

        // The body turns with the head only beyond this angle (looking around/down doesn't twist the arms), smoothly.
        private const float _bodyTurnDeadzone = 35f;
        private const float _bodyTurnSpeed = 540f;
        private Vector3 _bodyForward = Vector3.forward;
        private bool _hasBodyForward;
        private IVrRig _rig;
        private readonly List<Renderer> _renderers = new();

        // Rolled-up sleeves (backpack in a hand), the arm meshes with/without the model's hands.
        private VrHeroSleeves _sleeves;
        // The last BackpackInHandChanged - a rebuilt body rolls its sleeves up too.
        private bool _isBackpackInHand;
        private readonly VrHeroBodyMeshCutter _meshCutter = new();

        private readonly VrHeroArmIk _leftArm = new("L");
        private readonly VrHeroArmIk _rightArm = new("R");

        // DeveloperConfig.EnableHeroHands + Immersion option "Hero's hands": the model's own hands (fists, with the
        // armor's gloves) are the VR hands - the backend's hand visuals are hidden meanwhile (VrHeroHands).
        private readonly List<(SkinnedMeshRenderer renderer, Mesh withHands, Mesh withoutHands)> _handMeshes = new();
        // The arms drawn on top of the UI with the fists: the hand meshes' renderers and the bare forearms.
        private readonly List<SkinnedMeshRenderer> _armRenderers = new();
        private VrHeroHands _hands;

        // Legs/torso animation: the animator per built body, which animation it plays (VrHeroLocomotion).
        private VRHeroBodyAnimator _animator;
        private VrHeroLocomotion _locomotion;
        private float _standingScale;

        // Knocked out / dead / asleep body and camera (Accessibility option heroFallMode).
        private VrHeroDownPose _downPose;
        // ...and while a cutscene camera shows him from outside.
        private VrHeroScenePose _scenePose;
        private VrHeroFace _face;

        // Crouched at a chest: the hero kneels in its pose (VrHeroKneel).
        private VrHeroKneel _kneel;
        // The crouch button's camera height: the eyes of the sneak or kneel pose (VrHeroCrouchHeight).
        private VrHeroCrouchHeight _crouchHeight;

        // The equipped weapons on the body's slots (belt, back) while they aren't in a hand or holster.
        private VrHeroBodyWeapons _weapons;

        // The head, seen by the camera only in a cutscene.
        private readonly List<MeshRenderer> _shadowHeadRenderers = new();
        private bool _isSeenFromOutside;
        // Where the body stands while a cutscene camera shows him (VrHeroOutsidePose).
        private readonly VrHeroOutsidePose _outsidePose = new();

        private SkinnedMeshRenderer _bodyRenderer;

        /// <summary>
        /// The body's skinned mesh while it's shown - spell effects with shpType MESH emit from it (teleport
        /// silhouette). Found once when the body is built.
        /// </summary>
        public SkinnedMeshRenderer BodyRenderer =>
            _bodyRenderer != null && _bodyRenderer.enabled ? _bodyRenderer : null;

        private void Awake()
        {
            gameObject.Inject();
            _hands = new VrHeroHands().Inject();
            _hands.Initialize();
            _downPose = new VrHeroDownPose(_neckBelowEyes, SolveArms).Inject();
            _downPose.Initialize();
            _face = new VrHeroFace();
            _face.Initialize();
            _locomotion = new VrHeroLocomotion().Inject();
            _kneel = new VrHeroKneel().Inject();
            _crouchHeight = new VrHeroCrouchHeight(_neckBelowEyes);
            _sleeves = new VrHeroSleeves(_meshCutter, _handMeshes).Inject();
            _weapons = new VrHeroBodyWeapons().Inject();
            _weapons.Initialize();
            _scenePose = new VrHeroScenePose(_weapons).Inject();
            _scenePose.Initialize();
            GlobalEventDispatcher.NpcVisualBodyChanged.AddListener(OnNpcVisualBodyChanged);
            GlobalEventDispatcher.BackpackInHandChanged.AddListener(OnBackpackInHandChanged);
            GlobalEventDispatcher.HeroAnimationRequested.AddListener(OnHeroAnimationRequested);
            GlobalEventDispatcher.HeroWaitRequested.AddListener(OnHeroWaitRequested);
        }

        private void OnEnable()
        {
            _downPose?.SetEnabled(true);
        }

        /// <summary>
        /// The one rule who plays a script's animation on the hero (AI_PlayAni): one that moves the whole body - and
        /// what follows it - is VrHeroDownPose's, with or without a camera; else VrHeroScenePose's while a cutscene
        /// camera shows him (its own body in the player's view doesn't gesture).
        /// </summary>
        private void OnHeroAnimationRequested(string animation)
        {
            if (!_downPose.TryTakeScriptAnimation(animation))
                _scenePose.Enqueue(animation);
        }

        /// <summary>
        /// AI_Wait on the hero: a pause between the scene pose's steps. The down pose plays its animations back to
        /// back.
        /// </summary>
        private void OnHeroWaitRequested(float seconds)
        {
            if (!_downPose.IsPlayingScript)
                _scenePose.EnqueueWait(seconds);
        }

        private void OnDestroy()
        {
            IsBodySounding = false;
            GlobalEventDispatcher.NpcVisualBodyChanged.RemoveListener(OnNpcVisualBodyChanged);
            GlobalEventDispatcher.BackpackInHandChanged.RemoveListener(OnBackpackInHandChanged);
            GlobalEventDispatcher.HeroAnimationRequested.RemoveListener(OnHeroAnimationRequested);
            GlobalEventDispatcher.HeroWaitRequested.RemoveListener(OnHeroWaitRequested);
            SetHeroHandsShown(false);
            _downPose.Dispose();
            _scenePose.Dispose();
            _face.Dispose();
            _hands.RestoreHeldItemAttachPoints();
            _meshCutter.DestroyCreatedMeshes();
            _hands.Dispose();
            _weapons.Dispose();
            _locomotion.Unbind();
            if (_rig != null)
                _rig.CrouchHeightOverride = null;
        }

        private void OnDisable()
        {
            SetHeroHandsShown(false);
            _downPose.SetEnabled(false);
            _hands.RestoreHeldItemAttachPoints();
            // The rig moves at its own speeds without the body.
            _locomotion.ForgetSpeeds();
        }

        private void OnNpcVisualBodyChanged(NpcContainer npc)
        {
            if (npc != null && npc == _npcService.GetHeroContainer())
                _isVisualDirty = true;
        }

        private void OnBackpackInHandChanged(bool isInHand)
        {
            _isBackpackInHand = isInHand;
            _sleeves.SetRolledUp(isInHand, _hands.AreShown);
        }

        /// <summary>
        /// The model's hands in the body mesh or cut out, the backend's hand visuals hidden or shown.
        /// </summary>
        private void SetHeroHandsShown(bool isShown)
        {
            if (!_hands.SetShown(isShown, _rig))
                return;

            _sleeves.ApplyArmMeshes(_hands.AreShown);
            _leftArm.IsFist = isShown;
            _rightArm.IsFist = isShown;
        }

        /// <summary>
        /// The player's rig, again after it was destroyed (the cached one is a dead Unity object then).
        /// </summary>
        private IVrRig ResolveRig()
        {
            if (_rig is Object rigObject && rigObject == null)
                _rig = null;
            _rig ??= _contextInteractionService.GetCurrentPlayerController()?.GetComponent<IVrRig>();
            return _rig;
        }

        /// <summary>
        /// Co-op: where the body stands, its size and its animation right now. False without a shown body.
        /// </summary>
        public bool TryGetCoopPose(out Vector3 position, out float yaw, out float scale, out string animation,
            out float speed)
        {
            position = default;
            yaw = 0f;
            scale = 1f;
            animation = null;
            speed = 1f;
            if (_body == null || _animator == null || _vrSpellTransformService.IsTransformed)
                return false;

            var bodyTransform = _body.transform;
            position = bodyTransform.position;
            yaw = bodyTransform.eulerAngles.y;
            scale = bodyTransform.localScale.x;
            animation = _animator.CurrentAnimation;
            speed = _animator.CurrentSpeed;
            return true;
        }

        private void LateUpdate()
        {
            var hero = _npcService.GetHeroContainer();
            if (hero?.Props == null)
                return;
            var rig = ResolveRig();
            var camera = rig?.Camera;
            if (camera == null)
                return;

            if (_isVisualDirty)
                EnsureBody(hero);
            if (_body == null)
                return;
            if (_animator != null)
                _animator.Overlays = hero.Props.MdsOverlays;

            // Hidden while the hero is transformed (VRSpellTransformService) - the transformation's puppet is the body then.
            var isVisible = !_vrSpellTransformService.IsTransformed;
            foreach (var bodyRenderer in _renderers)
            {
                if (bodyRenderer != null && bodyRenderer.enabled != isVisible)
                    bodyRenderer.enabled = isVisible;
            }
            var isSeenFromOutside = isVisible && _vrPlayerService.IsViewAtCutsceneCamera;
            SetHeroHandsShown(isVisible && (_hands.IsOptionOn || isSeenFromOutside) && _handMeshes.Count > 0);
            // Seen from a cutscene camera the arms are part of the shot: on top they'd cover the subtitles (and walls).
            _hands.SetArmsOnTop(isVisible && !isSeenFromOutside && _hands.AreShown && _uiOnTopService != null &&
                                _uiOnTopService.AreHandsOnTop, _armRenderers);
            if (!isVisible)
            {
                _kneel.Reset();
                _hands.UpdateHeldItemAttachPoints(false);
                _weapons.Update(false, camera.transform.position);
                return;
            }

            // Under the head, a bit behind it - looking down shows the chest, not the inside of the neck. Scaled to the
            // player's eye height above the floor, so the feet stay on the ground (sitting/standing mode, any height).
            var head = camera.transform;
            // In a cutscene the head only looks around in the shot - the body keeps its direction.
            var forward = isSeenFromOutside ? _bodyForward : GetBodyForward(head);

            var feetY = rig.Root.position.y;
            if (_downPose.UpdateDown(head, feetY, _standingScale, rig))
            {
                SetSeenFromOutside(false);
                UpdateShadowHead();
                _kneel.Reset();
                _weapons.Update(true, head.position);
                return;
            }

            SetSeenFromOutside(isSeenFromOutside);
            _animator.IsAnimatingArms = isSeenFromOutside;
            if (isSeenFromOutside)
            {
                // Where he stood: the player's head, hands and turning only move the view meanwhile.
                if (_outsidePose.IsTeleported(rig.Root.position))
                {
                    _hasBodyForward = false;
                    _outsidePose.MoveTo(head.position, GetBodyForward(head), _torsoBackOffset * _standingScale);
                }
                _outsidePose.Apply(_body.transform);
                _scenePose.Update(_animator);
                UpdateShadowHead();
                _kneel.Reset();
                _weapons.Update(true, head.position);
                return;
            }
            // Crouching (sneaking) lowers the head, not the body size - keep the standing scale then. The crouch
            // button's camera offset doesn't count: standing up the camera rises slowly, the body shrank and grew
            // with it.
            var isCrouching = rig.IsCrouching;
            if (!isCrouching || _standingScale <= _minScale)
            {
                var headHeight = head.position.y - feetY + Mathf.Max(0f, rig.StandingCameraHeight - rig.CameraHeight);
                _standingScale = Mathf.Clamp(headHeight / _modelHeadHeight, _minScale, _maxScale);
            }
            var scale = _standingScale;
            _body.transform.localScale = Vector3.one * scale;
            _body.transform.SetPositionAndRotation(
                new Vector3(head.position.x, feetY, head.position.z) - forward * (_torsoBackOffset * scale),
                Quaternion.LookRotation(forward));

            // The body's movement of the last frame: the kneel pose holds through a short push of the capsule.
            _kneel.Update(isCrouching, _locomotion.IsMoving, head.position, forward, _animator);
            _locomotion.Update(hero, _body.transform, rig, scale, isCrouching, _kneel.KneelPose);
            _crouchHeight.UpdateCrouchHeight(rig, scale, _kneel.KneelPose);

            // The neck right under the goggles (and a bit behind them), whatever the model's root/bone layout or
            // animation pose is - sneaking leans the torso forward, it must not come into the view.
            if (_headBone != null)
            {
                var neck = head.position - Vector3.up * (_neckBelowEyes * scale) - forward * (_torsoBackOffset * scale);
                _body.transform.position += neck - _headBone.position;
            }

            SolveArms();
            UpdateShadowHead();
            _weapons.Update(true, head.position);
        }

        /// <summary>
        /// Shadow-only copies of the renderers on the head bone (before it's scaled away), under an anchor that follows
        /// the bone (UpdateShadowHead). The camera never draws them, the lights do.
        /// </summary>
        private void CreateShadowHead(string headName)
        {
            var headRenderers = _headBone.GetComponentsInChildren<MeshRenderer>(true);
            if (headRenderers.Length == 0)
                return;

            _shadowHead = new GameObject("_ShadowHead").transform;
            _shadowHead.SetParent(_body.transform, false);
            _shadowHead.SetPositionAndRotation(_headBone.position, _headBone.rotation);
            foreach (var headRenderer in headRenderers)
            {
                var meshFilter = headRenderer.GetComponent<MeshFilter>();
                if (meshFilter == null || meshFilter.sharedMesh == null)
                    continue;

                var copy = new GameObject(headRenderer.name);
                copy.transform.SetParent(_shadowHead, false);
                copy.transform.SetPositionAndRotation(headRenderer.transform.position, headRenderer.transform.rotation);
                copy.transform.localScale = headRenderer.transform.lossyScale;
                copy.AddComponent<MeshFilter>().sharedMesh = meshFilter.sharedMesh;
                var copyRenderer = copy.AddComponent<MeshRenderer>();
                copyRenderer.sharedMaterials = headRenderer.sharedMaterials;
                copyRenderer.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
                copyRenderer.allowOcclusionWhenDynamic = false;
                // The original sits on the scaled-away bone: off, also when the body's visibility switches back.
                headRenderer.enabled = false;
                _renderers.Remove(headRenderer);
                _renderers.Add(copyRenderer);
                _shadowHeadRenderers.Add(copyRenderer);
                // The head itself is on the bone, the rest (helmet, hood) below it.
                if (headRenderer.transform == _headBone)
                    _face.Bind(copy, headName);
            }
        }

        /// <summary>
        /// Seen by a cutscene camera he needs his head, through his own eyes it would be in the way.
        /// </summary>
        private void SetSeenFromOutside(bool isSeen)
        {
            if (_isSeenFromOutside == isSeen)
                return;

            _isSeenFromOutside = isSeen;
            if (isSeen)
            {
                _outsidePose.Begin(_body.transform, _rig.Root.position);
                _animator?.ClearOverlay();
            }
            foreach (var headRenderer in _shadowHeadRenderers)
            {
                if (headRenderer != null)
                    headRenderer.shadowCastingMode = isSeen ? ShadowCastingMode.On : ShadowCastingMode.ShadowsOnly;
            }
            _face.SetSeen(isSeen);
            if (_headBone != null)
                _headBone.localScale = Vector3.one * (isSeen ? 1f : _hiddenBoneScale);
        }

        private void UpdateShadowHead()
        {
            if (_shadowHead != null && _headBone != null)
                _shadowHead.SetPositionAndRotation(_headBone.position, _headBone.rotation);
        }

        private void SolveArms()
        {
            GetShownGripPoses(out var leftGrip, out var rightGrip);
            _leftArm.Solve(_vrPlayerService.GetHandModelGo(VrHandSide.Left), _body.transform, _rig?.LeftHand,
                leftGrip);
            _rightArm.Solve(_vrPlayerService.GetHandModelGo(VrHandSide.Right), _body.transform, _rig?.RightHand,
                rightGrip);
            _hands.UpdateHeldItemAttachPoints(_hands.AreShown);
        }

        /// <summary>
        /// The second hand on an item held with both hands is shown on its grip right before rendering (XRI physical
        /// hands) - after this body is skinned. The fist goes there now, not where the controller is. Both sides in
        /// one pass (the first hand of a side with a grip pose). The same for a hand a heavy weapon turns.
        /// </summary>
        private void GetShownGripPoses(out Pose? left, out Pose? right)
        {
            left = null;
            right = null;
            var hands = _vrPlayerService.VRContextInteractionService?.PhysicsHands;
            if (hands == null)
                return;

            for (var i = 0; i < hands.Count; i++)
            {
                var hand = hands[i];
                if (hand == null)
                    continue;
                var isLeft = hand.Side == VrHandSide.Left;
                if ((isLeft ? left : right).HasValue ||
                    !hand.TryGetShownGripPose(out var position, out var rotation))
                    continue;
                if (isLeft)
                    left = new Pose(position, rotation);
                else
                    right = new Pose(position, rotation);
            }
        }

        /// <summary>
        /// Yaw of the head, but stable: looking (almost) straight down/up, the head's forward has no horizontal part -
        /// its up vector points where the body faces then. The body only follows beyond a deadzone.
        /// </summary>
        private Vector3 GetBodyForward(Transform head)
        {
            var lookForward = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            var upForward = Vector3.ProjectOnPlane(head.forward.y < 0f ? head.up : -head.up, Vector3.up);
            var headForward = Vector3.Lerp(upForward, lookForward, Mathf.Clamp01(lookForward.magnitude * 2f));
            if (headForward.sqrMagnitude < 0.0001f)
                return _bodyForward;
            headForward.Normalize();

            if (!_hasBodyForward)
            {
                _bodyForward = headForward;
                _hasBodyForward = true;
            }

            var angle = Vector3.SignedAngle(_bodyForward, headForward, Vector3.up);
            if (Mathf.Abs(angle) > _bodyTurnDeadzone)
            {
                var step = Mathf.Min(Mathf.Abs(angle) - _bodyTurnDeadzone + 1f, _bodyTurnSpeed * Time.deltaTime);
                _bodyForward = Quaternion.AngleAxis(Mathf.Sign(angle) * step, Vector3.up) * _bodyForward;
            }
            return _bodyForward;
        }

        /// <summary>
        /// (Re)builds the body when the hero's visual (armor) changed (_isVisualDirty: NpcVisualBodyChanged).
        /// </summary>
        private void EnsureBody(NpcContainer hero)
        {
            var props = hero.Props;
            if (string.IsNullOrEmpty(props.MdmName) || string.IsNullOrEmpty(props.BodyData.Body))
                return; // not set yet - stays dirty
            _isVisualDirty = false;

            var visualKey = $"{props.MdmName}|{props.BodyData.Body}|{props.BodyData.BodyTexNr}|" +
                            $"{props.BodyData.BodyTexColor}|{props.BodyData.Armor}";
            if (visualKey == _builtVisual && _body != null)
                return;

            SetHeroHandsShown(false);
            _hands.SetArmsOnTop(false, _armRenderers);
            if (_body != null)
                Destroy(_body);
            _meshCutter.DestroyCreatedMeshes();
            _handMeshes.Clear();
            _armRenderers.Clear();
            _renderers.Clear();
            _shadowHeadRenderers.Clear();
            _face.Clear();
            // The new body starts without its head (SetSeenFromOutside shows it again).
            _isSeenFromOutside = false;
            _bodyRenderer = null;
            _crouchHeight.Clear();
            _kneel.Reset();
            _sleeves.Clear();

            var mdhName = string.IsNullOrEmpty(props.MdhNameOverlay) ? props.MdhNameBase : props.MdhNameOverlay;
            var root = new GameObject("_VRHeroBody");
            try
            {
                _body = _meshService.CreateNpc(root.name, props.MdmName, mdhName, props.BodyData, root: root);
            }
            catch (System.Exception e)
            {
                Logger.LogWarning($"[VRHeroBody] Can't build the hero body ({props.MdmName}): {e.Message}", LogCat.VR);
                Destroy(root);
                _body = null;
                _builtVisual = visualKey; // don't retry (only on the next visual change)
                _downPose.Bind(null, null, null, null, null);
                _locomotion.ForgetSpeeds();
                _weapons.Bind(null);
                return;
            }

            _builtVisual = visualKey;
            _body ??= root;
            _body.transform.SetParent(transform, false);

            foreach (var collider in _body.GetComponentsInChildren<Collider>(true))
                Destroy(collider);
            _renderers.AddRange(_body.GetComponentsInChildren<Renderer>(true));
            foreach (var r in _renderers)
            {
                // The hero's own shadow (sun, lamps, torch) - immersion; the body is lit, its shadow was missing.
                r.shadowCastingMode = ShadowCastingMode.On;
                if (_bodyRenderer == null && r is SkinnedMeshRenderer skinnedRenderer)
                    _bodyRenderer = skinnedRenderer;
            }

            var bones = new Dictionary<string, Transform>();
            foreach (var bone in _body.GetComponentsInChildren<Transform>(true))
                bones.TryAdd(bone.name.ToUpperInvariant(), bone);

            // The VR hands replace the model's hands: cut out of the mesh. Collapsing the hand bone pulled the wrist
            // ring into one point - the forearm became a spike.
            foreach (var skinned in _body.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var withHands = skinned.sharedMesh;
                var withoutHands = _meshCutter.CutArms(withHands, skinned.bones, VrHeroArmCut.WithoutHands);
                if (withoutHands == null)
                    continue;
                skinned.sharedMesh = withoutHands;
                // DeveloperConfig.EnableHeroHands: the full mesh shows the model's hands as the VR hands.
                if (withoutHands.triangles.Length != withHands.triangles.Length)
                    _handMeshes.Add((skinned, withHands, withoutHands));
            }

            // Height of the model in its rest pose: head bone above its lowest foot bone.
            if (bones.TryGetValue(Constants.Animations.HeadBoneName, out _headBone))
            {
                var lowestY = _headBone.position.y;
                foreach (var bone in bones.Values)
                    lowestY = Mathf.Min(lowestY, bone.position.y);
                _modelHeadHeight = Mathf.Max(0.5f, _headBone.position.y - lowestY + _neckBelowEyes);
                CreateShadowHead(props.BodyData.Head);
                _headBone.localScale = Vector3.one * _hiddenBoneScale;
            }

            _leftArm.Bind(bones, _handMeshes);
            _rightArm.Bind(bones, _handMeshes);
            _hands.SetPalmSlots(bones);
            _sleeves.Build(_body, props, mdhName, bones);
            foreach (var (renderer, _, _) in _handMeshes)
                _armRenderers.Add(renderer);
            _armRenderers.AddRange(_sleeves.BareForearms);

            _animator = new VRHeroBodyAnimator(_animationService, props.MdsNameBase, props.MdsOverlays, bones);
            // Set on every build: a rebuilt body without animations (another armor) gives the stride steps back.
            IsBodySounding = _animator.IsValid;
            if (IsBodySounding)
                _animator.SoundEvent += OnBodySoundEvent;
            _locomotion.Bind(_animator);
            _downPose.Bind(_body, _animator, _headBone, _leftArm, _rightArm);
            _crouchHeight.Bind(_body.transform, _headBone, _animator, bones);
            _sleeves.SetRolledUp(_isBackpackInHand, _hands.AreShown);
            _weapons.Bind(_body);
            Logger.Log($"[VRHeroBody] Built {props.MdmName} (head height {_modelHeadHeight:F2} m, " +
                       $"animated: {_animator.IsValid}, bare forearms: {_sleeves.BareForearms.Count}).", LogCat.VR);
        }

        /// <summary>
        /// A sound event of the body's animation (a step: *eventSFXGrnd with the
        /// ground's suffix, like an NPC's). Skipped if the player turned footsteps off (Gothic.ini footstepSounds).
        /// </summary>
        private void OnBodySoundEvent(ZenKit.IEventSoundEffect sfx)
        {
            var name = sfx.Name;
            if (string.IsNullOrEmpty(name) || !_groundSoundService.IsEnabled)
                return;
            // VRSwimDive sounds the swimming - no steps of the swim animations on top.
            var bodyState = _npcService.GetHeroContainer()?.Props?.BodyState;
            if (bodyState is VmGothicEnums.BodyState.BsSwim or VmGothicEnums.BodyState.BsDive)
                return;

            var feet = _rig != null ? _rig.Root.position : transform.position;
            if (name.StartsWith(GroundSoundDomain.GroundEventPrefix))
                name = _groundSoundService.GetSoundName(name.Substring(GroundSoundDomain.GroundEventPrefix.Length),
                    feet);

            var clip = _audioService.GetRandomSoundClip(name);
            if (clip == null)
                return;
            if (_bodySoundSource == null)
            {
                _bodySoundSource = _audioService.AddSfxSource(gameObject);
                _bodySoundSource.playOnAwake = false;
                // The player's own body: right with him, no distance falloff.
                _bodySoundSource.spatialBlend = 0f;
            }
            _bodySoundSource.PlayOneShot(clip, _bodySoundVolume);
        }
    }
}
