using System.Collections.Generic;
using Gothic.Core.Adapters.Animations.Morph;
using Gothic.Core.Adapters.Properties;
using Gothic.Core.Adapters.Vob;
using Gothic.Core.Const;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Coop;
using Gothic.Core.Models.Vob;
using Gothic.Core.Services.Meshes;
using Gothic.Core.Services.Npc;
using Gothic.Core.Services.Vobs;
using Gothic.VR.Adapters.Player;
using Reflex.Attributes;
using UnityEngine;
using UnityEngine.Rendering;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters.Coop
{
    /// <summary>
    /// The other co-op player (Prefabs/Coop/CoopAvatar, one per player): his hero body under his head - legs walking
    /// with his speed, arms reaching for his hands (VrHeroArmIk), the head turning with his - plus the items and
    /// spell effects in his hands and his voice. The body is built from the hero's visual (the same hero on both
    /// machines); until then the placeholder spheres show the head and hands. No colliders.
    /// </summary>
    public class CoopAvatarView : MonoBehaviour
    {
        [SerializeField] private Transform _head;
        [SerializeField] private Transform _leftHand;
        [SerializeField] private Transform _rightHand;
        [SerializeField] private GameObject _leftItemAnchor;
        [SerializeField] private GameObject _rightItemAnchor;
        [SerializeField] private AudioSource _voice;
        [Tooltip("Head and hand spheres, shown until the body is built (or if it can't be).")]
        [SerializeField] private GameObject[] _placeholders;

        [Inject] private readonly MeshService _meshService;
        [Inject] private readonly AnimationService _animationService;
        [Inject] private readonly VobService _vobService;
        [Inject] private readonly FireService _fireService;

        private const string _idleAnimation = "S_RUN";
        private const string _walkAnimation = "S_WALKL";
        private const string _runAnimation = "S_RUNL";
        private const float _idleSpeed = 0.2f;
        private const float _runSpeed = 2.5f;
        // The speed is smoothed: 30 Hz poses arrive unevenly.
        private const float _speedSmoothing = 8f;
        private const float _neckBelowEyes = 0.12f;
        private const float _torsoBackOffset = 0.15f;
        private const float _minScale = 0.5f;
        private const float _maxScale = 1.3f;
        private const float _floorProbe = 3f;

        private GameObject _body;
        private Transform _headBone;
        // Blinks by itself (HeadMorph), talks while his voice plays.
        private HeadMorph _headMorph;
        private VRHeroBodyAnimator _animator;
        private readonly VrHeroArmIk _leftArm = new("L");
        private readonly VrHeroArmIk _rightArm = new("R");
        private float _modelHeadHeight = 1.6f;
        private bool _isBodyTried;
        private Vector3 _lastHeadPosition;
        private float _speed;
        private string _playingAnimation;

        private GameObject _leftItemGo;
        private GameObject _rightItemGo;
        private GameObject _leftSpellGo;
        private GameObject _rightSpellGo;
        private string _leftItem;
        private string _rightItem;
        private string _leftSpell;
        private string _rightSpell;

        // The pose as sent: with HasBody the body stands and moves exactly like the other player's own body.
        private CoopAvatarPose _pose;
        private bool _hasPose;

        // A burning torch per hand, his Light spell (glow above his head) - each with a world light of its own.
        private RemoteLight _leftTorch;
        private RemoteLight _rightTorch;
        private RemoteLight _lightSpell;
        private const string _lightSpellPfx = "MFX_LIGHT_INIT";
        private const float _lightSpellRange = 6f;
        private const float _lightSpellHeightAboveHead = 0.1f;
        private static readonly Color _lightSpellColor = new(1f, 0.85f, 0.6f);

        private class RemoteLight
        {
            public GameObject Go;
            public StationaryLight Light;
            public BurningTorchVisual Torch;
        }

        private void Awake()
        {
            this.Inject();
        }

        public void SetPose(CoopAvatarPose pose)
        {
            _pose = pose;
            _hasPose = true;
            _head.SetPositionAndRotation(pose.HeadPosition, pose.HeadRotation);
            _leftHand.SetPositionAndRotation(pose.LeftHandPosition, pose.LeftHandRotation);
            _rightHand.SetPositionAndRotation(pose.RightHandPosition, pose.RightHandRotation);
        }

        /// <summary>
        /// Once: the hero body from his visual (body, head, armor). heroProps null or not set yet: tried again later.
        /// </summary>
        public void EnsureBody(NpcProperties heroProps)
        {
            if (_isBodyTried || heroProps == null || string.IsNullOrEmpty(heroProps.MdmName) ||
                string.IsNullOrEmpty(heroProps.BodyData.Body))
                return;

            _isBodyTried = true;
            var mdhName = string.IsNullOrEmpty(heroProps.MdhNameOverlay)
                ? heroProps.MdhNameBase
                : heroProps.MdhNameOverlay;
            var root = new GameObject("_CoopBody");
            try
            {
                _body = _meshService.CreateNpc(root.name, heroProps.MdmName, mdhName, heroProps.BodyData, root: root);
            }
            catch (System.Exception e)
            {
                Logger.LogWarning($"[Coop] Can't build the other player's body ({heroProps.MdmName}): {e.Message}",
                    LogCat.Coop);
                Destroy(root);
                return;
            }

            _body ??= root;
            _body.transform.SetParent(transform, false);
            foreach (var bodyCollider in _body.GetComponentsInChildren<Collider>(true))
                Destroy(bodyCollider);
            foreach (var bodyRenderer in _body.GetComponentsInChildren<Renderer>(true))
                bodyRenderer.shadowCastingMode = ShadowCastingMode.Off;

            var bones = new Dictionary<string, Transform>();
            foreach (var bone in _body.GetComponentsInChildren<Transform>(true))
                bones.TryAdd(bone.name.ToUpperInvariant(), bone);

            if (bones.TryGetValue(Constants.Animations.HeadBoneName, out _headBone))
            {
                var lowestY = _headBone.position.y;
                foreach (var bone in bones.Values)
                    lowestY = Mathf.Min(lowestY, bone.position.y);
                _modelHeadHeight = Mathf.Max(0.5f, _headBone.position.y - lowestY + _neckBelowEyes);
                AddFace(_headBone.gameObject, heroProps.BodyData.Head);
            }

            var noHandMeshes = new List<(SkinnedMeshRenderer renderer, Mesh withHands, Mesh withoutHands)>();
            _leftArm.Bind(bones, noHandMeshes);
            _rightArm.Bind(bones, noHandMeshes);
            // The model's fists turn like the other player's controllers.
            _leftArm.IsFist = true;
            _rightArm.IsFist = true;
            _animator = new VRHeroBodyAnimator(_animationService, heroProps.MdsNameBase, heroProps.MdsNameOverlay,
                bones);

            foreach (var placeholder in _placeholders)
            {
                if (placeholder != null)
                    placeholder.SetActive(false);
            }
            _lastHeadPosition = _head.position;
            Logger.Log($"[Coop] The other player's body is built ({heroProps.MdmName}).", LogCat.Coop);
        }

        public void SetHands(CoopHands hands)
        {
            ReplaceItem(ref _leftItem, ref _leftItemGo, hands.LeftItem, _leftItemAnchor);
            ReplaceItem(ref _rightItem, ref _rightItemGo, hands.RightItem, _rightItemAnchor);
            ReplaceSpell(ref _leftSpell, ref _leftSpellGo, hands.LeftSpell, _leftItemAnchor);
            ReplaceSpell(ref _rightSpell, ref _rightSpellGo, hands.RightSpell, _rightItemAnchor);
            SetTorch(ref _leftTorch, hands.IsLeftTorchBurning ? _leftItemGo : null);
            SetTorch(ref _rightTorch, hands.IsRightTorchBurning ? _rightItemGo : null);
            SetLightSpell(hands.IsLightSpellOn);
        }

        private void SetTorch(ref RemoteLight torch, GameObject torchItemGo)
        {
            if (torch != null && (torchItemGo == null || torch.Go == null || torch.Go.transform.parent !=
                    torchItemGo.transform))
            {
                if (torch.Go != null)
                    Destroy(torch.Go);
                torch = null;
            }
            if (torchItemGo == null || torch != null)
                return;

            var visual = _fireService.TryGetBurningTorch();
            if (visual == null)
                return;

            var tip = new GameObject("_CoopTorchFire");
            tip.transform.SetParent(torchItemGo.transform, false);
            var meshFilter = torchItemGo.GetComponentInChildren<MeshFilter>();
            var meshTransform = meshFilter != null ? meshFilter.transform : torchItemGo.transform;
            tip.transform.position = meshTransform.TransformPoint(visual.FireLocalPosition);
            _meshService.CreateVobPfx(visual.FirePfxName, parent: tip);
            torch = new RemoteLight { Go = tip, Light = CreateLight(tip, visual.LightColor, visual.LightRange),
                Torch = visual };
        }

        private void SetLightSpell(bool isOn)
        {
            if (!isOn)
            {
                if (_lightSpell?.Go != null)
                    Destroy(_lightSpell.Go);
                _lightSpell = null;
                return;
            }
            if (_lightSpell != null)
                return;

            var glow = new GameObject("_CoopLightSpell");
            glow.transform.SetParent(transform, false);
            _meshService.CreateVobPfx(_lightSpellPfx, parent: glow, isFollowingEmitter: true);
            _lightSpell = new RemoteLight { Go = glow, Light = CreateLight(glow, _lightSpellColor, _lightSpellRange) };
        }

        /// <summary>
        /// A pooled world light (the shader's own lights - the hero's single slot is the local player's).
        /// </summary>
        private StationaryLight CreateLight(GameObject parent, Color color, float range)
        {
            var lightGo = new GameObject("_CoopLight");
            lightGo.transform.SetParent(parent.transform, false);
            var stationaryLight = lightGo.AddComponent<StationaryLight>();
            stationaryLight.Inject();
            stationaryLight.Type = LightType.Point;
            stationaryLight.Color = color;
            stationaryLight.Range = range;
            stationaryLight.Intensity = 1f;
            stationaryLight.Init();
            return stationaryLight;
        }

        private void UpdateLights()
        {
            if (_leftTorch?.Light != null)
                _leftTorch.Light.UpdateRuntime(_leftTorch.Torch.GetLightColor(Time.time), _leftTorch.Torch.LightRange);
            if (_rightTorch?.Light != null)
                _rightTorch.Light.UpdateRuntime(_rightTorch.Torch.GetLightColor(Time.time),
                    _rightTorch.Torch.LightRange);
            if (_lightSpell?.Go != null)
            {
                _lightSpell.Go.transform.position = _head.position + Vector3.up * _lightSpellHeightAboveHead;
                _lightSpell.Light.UpdateRuntime(_lightSpellColor, _lightSpellRange);
            }
        }

        public void PlayVoice(AudioClip clip)
        {
            if (clip == null)
                return;

            _voice.Stop();
            _voice.clip = clip;
            _voice.Play();
            // His lips move as long as he speaks, like an NPC's (Output).
            if (_headMorph != null)
                _headMorph.StartFaceAnimation(_headMorph.GetAnimationNameByType(HeadMorph.HeadMorphType.Viseme), 1f,
                    clip.length);
        }

        public void StopVoice()
        {
            _voice.Stop();
            if (_headMorph != null)
                _headMorph.StopAnimation(_headMorph.GetAnimationNameByType(HeadMorph.HeadMorphType.Viseme));
        }

        /// <summary>
        /// The head's morph mesh: blinking and talking. The mesh builder only adds it to NPCs with a container.
        /// </summary>
        private void AddFace(GameObject headGo, string headName)
        {
            _headMorph = headGo.GetComponent<HeadMorph>();
            if (_headMorph != null)
                return;

            if (!headGo.TryGetComponent<MeshFilter>(out _))
            {
                Logger.LogWarning($"[Coop] The other player's head ({headName}) has no mesh - no blinking, no lips.",
                    LogCat.Coop);
                return;
            }

            _headMorph = headGo.AddComponent<HeadMorph>().Inject();
            _headMorph.HeadName = headName;
        }

        private void LateUpdate()
        {
            UpdateLights();
            if (_body == null || !_hasPose)
                return;

            if (_pose.HasBody)
            {
                PlaceLikeSender();
                return;
            }

            var headPosition = _head.position;
            var forward = Vector3.ProjectOnPlane(_head.forward, Vector3.up);
            if (forward.sqrMagnitude < 1e-4f)
                forward = Vector3.ProjectOnPlane(_head.up, Vector3.up);
            forward.Normalize();

            // The floor under him: the body stands on it, scaled to his eye height.
            var feetY = headPosition.y - _modelHeadHeight;
            if (Physics.Raycast(headPosition, Vector3.down, out var hit, _floorProbe, 1 << Constants.DefaultLayer,
                    QueryTriggerInteraction.Ignore))
                feetY = hit.point.y;
            var scale = Mathf.Clamp((headPosition.y - feetY) / _modelHeadHeight, _minScale, _maxScale);

            _body.transform.localScale = Vector3.one * scale;
            _body.transform.SetPositionAndRotation(
                new Vector3(headPosition.x, feetY, headPosition.z) - forward * (_torsoBackOffset * scale),
                Quaternion.LookRotation(forward));

            UpdateLegs(headPosition);
            _animator.Update(Time.deltaTime);

            // The neck right under his eyes, whatever the animation does with the torso.
            if (_headBone != null)
            {
                var neck = headPosition - Vector3.up * (_neckBelowEyes * scale) - forward * (_torsoBackOffset * scale);
                _body.transform.position += neck - _headBone.position;

                // His look on top of the animated head: straight ahead it's the animation's pose. The model's bone axes
                // aren't the camera's - setting the camera's rotation twisted the neck.
                var bodyRotation = _body.transform.rotation;
                var look = Quaternion.Inverse(bodyRotation) * _head.rotation;
                _headBone.rotation = bodyRotation * look * Quaternion.Inverse(bodyRotation) * _headBone.rotation;
            }

            _leftArm.Solve(_leftHand.gameObject, _body.transform, _leftHand);
            _rightArm.Solve(_rightHand.gameObject, _body.transform, _rightHand);
        }

        /// <summary>
        /// The other player's own body is the truth: where it stands, its size, its animation (crouching, jumping,
        /// dodging, swimming). Only the head's look and the arms are added here.
        /// </summary>
        private void PlaceLikeSender()
        {
            var bodyRotation = Quaternion.Euler(0f, _pose.BodyYaw, 0f);
            _body.transform.localScale = Vector3.one * Mathf.Clamp(_pose.BodyScale, _minScale, _maxScale);
            _body.transform.SetPositionAndRotation(_pose.BodyPosition, bodyRotation);

            if (!string.IsNullOrEmpty(_pose.BodyAnimation))
                _animator.Play(_pose.BodyAnimation, _pose.BodyAnimationSpeed);
            _animator.Update(Time.deltaTime);

            if (_headBone != null)
            {
                var look = Quaternion.Inverse(bodyRotation) * _head.rotation;
                _headBone.rotation = bodyRotation * look * Quaternion.Inverse(bodyRotation) * _headBone.rotation;
            }

            _leftArm.Solve(_leftHand.gameObject, _body.transform, _leftHand);
            _rightArm.Solve(_rightHand.gameObject, _body.transform, _rightHand);
            _lastHeadPosition = _head.position;
        }

        private void UpdateLegs(Vector3 headPosition)
        {
            var deltaTime = Mathf.Max(Time.deltaTime, 1e-4f);
            var moved = headPosition - _lastHeadPosition;
            moved.y = 0f;
            _lastHeadPosition = headPosition;
            var speed = moved.magnitude / deltaTime;
            _speed = Mathf.Lerp(_speed, speed, 1f - Mathf.Exp(-_speedSmoothing * deltaTime));

            var animationName = _speed < _idleSpeed ? _idleAnimation : _speed < _runSpeed ? _walkAnimation : _runAnimation;
            var animationSpeed = 1f;
            if (animationName != _idleAnimation)
            {
                var movementSpeed = _animator.GetMovementSpeed(animationName);
                if (movementSpeed > 0.01f)
                    animationSpeed = _speed / movementSpeed;
            }

            if (animationName != _playingAnimation || animationName != _idleAnimation)
                _animator.Play(animationName, animationSpeed);
            _playingAnimation = animationName;
        }

        private void ReplaceItem(ref string current, ref GameObject currentGo, string itemName, GameObject anchor)
        {
            if (current == itemName)
                return;

            current = itemName;
            if (currentGo != null)
                Destroy(currentGo);
            currentGo = string.IsNullOrEmpty(itemName) ? null : _vobService.CreateItemMesh(itemName, anchor);
        }

        private void ReplaceSpell(ref string current, ref GameObject currentGo, string pfxName, GameObject anchor)
        {
            if (current == pfxName)
                return;

            current = pfxName;
            if (currentGo != null)
                Destroy(currentGo);
            currentGo = null;
            if (string.IsNullOrEmpty(pfxName))
                return;

            currentGo = _meshService.CreateVobPfx(pfxName, parent: anchor, isFollowingEmitter: true);
            if (currentGo != null)
                VRSpellEffect.PrepareHeldEffect(currentGo, isGothicMotion: true);
        }
    }
}
