using System;
using Gothic.Core.Adapters.Npc;
using Gothic.Core.Adapters.Vob;
using Gothic.Core.Const;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Meshes;
using Gothic.Core.Services.Player;
using Gothic.Core.Services.Npc;
using Gothic.Core;
using Gothic.Core.Extensions;
using Gothic.Core.Manager;
using Gothic.Core.Models.Container;
using Gothic.Core.Services;
using Gothic.VR.Interaction.Components;
using Gothic.VR.Interaction.Models;
using Gothic.VR.Services;
using Reflex.Attributes;
using TMPro;
using UnityEngine;

namespace Gothic.VR.Adapters
{
    /// <summary>
    /// Handles focus brightness and name visibility for VOBs and NPCs.
    /// We leverage VrInteractable's events to show canvas of object name and alter brightness on all objects'
    /// mesh renderers.
    ///
    /// Order of use is always:
    /// 1. HoverEnter -> We hover from far or near (e.g. grab distance without pulling towards us)
    /// 2. Grabbed -> Object is being Grabbed for movement/rotation
    /// 3. HoverExit -> We might still grab the object, but the Hover from our hand stops
    /// </summary>
    public class VRFocus : MonoBehaviour
    {
        [Inject] private readonly ConfigService _configService;
        [Inject] private readonly DynamicMaterialService _dynamicMaterialService;
        [Inject] private readonly PlayerService _playerService;
        [Inject] private readonly HeroPerceptionService _heroPerceptionService;
        [Inject] private readonly VRPlayerService _vrPlayerService;

        private static Camera _mainCamera;

        private static bool _featureBrightenUp;
        private static bool _featureShowName;

        [SerializeField] private GameObject _nameCanvas;

        /// <summary>
        /// The hover name (with the amount) is shown right now.
        /// </summary>
        public bool IsNameShown => IsHighlighted && _nameCanvas != null && _nameCanvas.activeSelf;

        private bool _isHovered;
        // A thrown spell's target (VRPlayerService.SpellLockTarget): highlighted while locked, even when no hand hovers
        // it. Set on HeroSpellTargetLocked, dropped in LateUpdate once the service's target is another.
        private bool _isLocked;
        // An NPC's own container, cached on the first lock event.
        private NpcContainer _npcContainer;
        private float _hoverBrightness;
        private bool IsHighlighted => _isHovered || _isLocked;
        // Telekinesis preview (VRTelekinesisPreview): only the name, smaller and fainter than a hover, no brightness.
        // A hover or lock on the same object wins.
        private bool _isPreviewed;
        private TMP_Text _nameText;
        private float _nameAlpha;
        private VobContainer _vobContainer;
        private Renderer _cachedObjectRenderer;
        // The objects whose renderers get brighter: this one, or the meshes next to it (FindHighlightTargets).
        private GameObject[] _highlightTargets = Array.Empty<GameObject>();
        // The name's size at a hand's reach - a locked target's name grows with the distance (LateUpdate).
        private Vector3 _nameCanvasScale;
        private RectTransform _nameCanvasRect;
        private bool _isNpc;
        private VrInteractable _interactable;

        /// <summary>
        /// A plain mob with a focus name (signpost, shop sign, grave - VRMobNameService) has no VR prefab: it becomes
        /// hoverable (VrInteractable.AddHoverOnly) and shows its name like the other mobs. nameCanvas: an instance of
        /// the mob prefabs' NameCanvas, made a child of mobGo (destroyed if mobGo can't be hovered: null, logged).
        /// </summary>
        public static VRFocus AddNameOnly(GameObject mobGo, GameObject nameCanvas)
        {
            if (VrInteractable.AddHoverOnly(mobGo) == null)
            {
                Destroy(nameCanvas);
                return null;
            }

            // Hidden until hovered - not even for the frame before Start.
            nameCanvas.SetActive(false);
            nameCanvas.transform.SetParent(mobGo.transform, false);
            var focus = mobGo.AddComponent<VRFocus>().Inject();
            focus._nameCanvas = nameCanvas;
            focus.Init();
            return focus;
        }

        private void Awake()
        {
            // Added at runtime (AddNameOnly): initialized once its name canvas is set.
            if (_nameCanvas != null)
                Init();
        }

        private void Init()
        {
            _isNpc = GetComponent<VRNpc>() != null;
            _nameCanvasScale = _nameCanvas.transform.localScale;
            _nameCanvasRect = _nameCanvas.transform as RectTransform;
            _nameText = _nameCanvas.GetComponentInChildren<TMP_Text>(true);
            _nameAlpha = _nameText != null ? _nameText.alpha : 1f;

            _interactable = VrInteractable.Find(this);
            _interactable.HoverEntered += OnHoverEnter;
            _interactable.HoverExited += OnHoverExit;
            _interactable.Grabbed += OnGrabbed;

            if (_isNpc)
                GlobalEventDispatcher.HeroSpellTargetLocked.AddListener(OnHeroSpellTargetLocked);
        }

        private void Start()
        {
            if (_nameCanvas != null)
                _nameCanvas.SetActive(false);
        }

        private void OnDestroy()
        {
            if (_isNpc)
                GlobalEventDispatcher.HeroSpellTargetLocked.RemoveListener(OnHeroSpellTargetLocked);

            if (_interactable == null)
                return;

            _interactable.HoverEntered -= OnHoverEnter;
            _interactable.HoverExited -= OnHoverExit;
            _interactable.Grabbed -= OnGrabbed;
        }

        /// <summary>
        /// Like the engine using a mob: grabbing it (chest lid, door, bed, wheel, ...) tells the NPCs around
        /// (PERC_ASSESSUSEMOB - owners react). VRFocus sits on every grabbable mob, VRMobInteraction not on
        /// lidded chests/doors.
        /// </summary>
        private void OnGrabbed(VrGrabArgs args)
        {
            if (!args.IsHandOrDistance)
                return;

            var vobLoader = GetComponentInParent<VobLoader>();
            if (vobLoader?.Container?.Vob is not ZenKit.Vobs.IInteractiveObject mob)
                return;

            // Using the mob itself (wheels, levers, lidless containers, ...) is VRMobInteraction's.
            _heroPerceptionService.OnHeroUsesMob(mob);
        }

        private void OnHoverEnter(VrGrabArgs _)
        {
            // The hero's focus (PlayerService.FocusNpc) - e.g. Marvin's "kill" hits the NPC the hand pointed at.
            // A thrown spell's lock (VrSpellLockDomain) owns the focus while it lasts: hovering others doesn't take it.
            if (_isNpc && !_vrPlayerService.IsSpellLockActive)
            {
                var loader = GetComponentInParent<NpcLoader>();
                if (loader != null && loader.Container != null)
                    _playerService.FocusNpc = loader.Container;
            }

            OnHoverEnter(GetDefaultBrightness());
        }

        public void OnHoverEnter(float shaderPropertyFocusBrightnessValue)
        {
            _hoverBrightness = shaderPropertyFocusBrightnessValue;
            _isHovered = true;
            ApplyHighlight();
        }

        private void OnHoverExit(VrGrabArgs _)
        {
            _isHovered = false;
            ApplyHighlight();
        }

        /// <summary>
        /// A thrown spell got locked (VrSpellLockDomain): highlight this NPC if it is the target.
        /// </summary>
        private void OnHeroSpellTargetLocked(int _)
        {
            if (!isActiveAndEnabled)
                return;

            if (_npcContainer == null)
            {
                var loader = GetComponentInParent<NpcLoader>();
                _npcContainer = loader != null ? loader.Container : null;
            }

            if (_npcContainer != null && _npcContainer == _vrPlayerService.SpellLockTarget)
                SetLocked(true);
        }

        /// <summary>
        /// The NPC is (no longer) a thrown spell's locked target: brightness and name stay while locked,
        /// whether a hand hovers it or not - brighter than a hover, the name readable at the spell's range.
        /// </summary>
        private void SetLocked(bool isLocked)
        {
            _isLocked = isLocked;
            if (!isLocked)
                _nameCanvas.transform.localScale = _nameCanvasScale;
            ApplyHighlight();
        }

        /// <summary>
        /// The VOB this focus belongs to, null for NPCs (or before the VOB is loaded). Looked up once it is found.
        /// </summary>
        public VobContainer VobContainer
        {
            get
            {
                if (_vobContainer == null && !_isNpc)
                    _vobContainer = GetComponentInParent<VobLoader>()?.Container;
                return _vobContainer;
            }
        }

        /// <summary>
        /// Telekinesis preview on/off (VRTelekinesisPreview): the name only, smaller and fainter than a hover, so the
        /// player tells "seen from afar" from "the hand points at it". A hover or lock shows the full highlight.
        /// </summary>
        public void SetPreviewed(bool isPreviewed)
        {
            if (_isPreviewed == isPreviewed)
                return;
            _isPreviewed = isPreviewed;
            ApplyHighlight();
        }

        /// <summary>
        /// The one place deciding brightness and name: highlighted while hovered or locked, the faint name only while
        /// previewed by telekinesis.
        /// </summary>
        private void ApplyHighlight()
        {
            EnsureInitialized();

            if (IsHighlighted)
            {
                if (_featureBrightenUp)
                {
                    foreach (var target in _highlightTargets)
                        _dynamicMaterialService.SetDynamicValue(target, Constants.ShaderPropertyFocusBrightness,
                            _isLocked ? VRConstants.Magic.LockFocusBrightness : _hoverBrightness);
                }

                SetNameFaint(false);
                // A preview's smaller size goes; a lock sets its own in LateUpdate.
                if (!_isLocked)
                    _nameCanvas.transform.localScale = _nameCanvasScale;
                if (_featureShowName)
                    SetFocusName();
                return;
            }

            if (_featureBrightenUp)
            {
                foreach (var target in _highlightTargets)
                    _dynamicMaterialService.ResetDynamicValue(target, Constants.ShaderPropertyFocusBrightness,
                        Constants.ShaderPropertyFocusBrightnessDefault);
            }

            _nameCanvas.transform.localScale = _nameCanvasScale;
            if (_isPreviewed && _featureShowName)
            {
                SetNameFaint(true);
                SetFocusName();
                return;
            }

            SetNameFaint(false);
            _nameCanvas.SetActive(false);
        }

        private void SetNameFaint(bool isFaint)
        {
            if (_nameText != null)
                _nameText.alpha = isFaint ? _nameAlpha * VRConstants.Magic.TelekinesisPreviewNameAlpha : _nameAlpha;
        }

        private float GetDefaultBrightness()
        {
            return _isNpc
                ? Constants.ShaderPropertyFocusBrightnessNpcValue
                : Constants.ShaderPropertyFocusBrightnessValue;
        }

        private void EnsureInitialized()
        {
            // GameObjects are loaded while Loading.scene is active (different Camera), but not the General.scene.
            // We therefore need to set the camera at this time earliest.
            if (_mainCamera == null)
            {
                _mainCamera = Camera.main;

                // Features also need to be fetched once only.
                _featureBrightenUp = _configService.Dev.BrightenUpHoveredVOBs;
                _featureShowName = _configService.Dev.ShowNamesOnHoveredVOBs;
            }

            if (_cachedObjectRenderer == null)
                FindHighlightTargets();
        }

        /// <summary>
        /// Normally the meshes are on or below this object. A skinned mob (barrels) has its meshes next to the bone this
        /// sits on, under the VOB's root - those of another VOB nested there aren't its own.
        /// </summary>
        private void FindHighlightTargets()
        {
            _cachedObjectRenderer = GetComponentInChildren<Renderer>();
            if (_cachedObjectRenderer != null)
            {
                _highlightTargets = new[] { gameObject };
                return;
            }

            var vobLoader = GetComponentInParent<VobLoader>();
            if (vobLoader == null)
                return;

            var renderers = Array.FindAll(vobLoader.GetComponentsInChildren<Renderer>(),
                i => i.GetComponentInParent<VobLoader>() == vobLoader);
            if (renderers.Length == 0)
                return;

            _cachedObjectRenderer = renderers[0];
            _highlightTargets = Array.ConvertAll(renderers, i => i.gameObject);
        }

        private void LateUpdate()
        {
            // The lock ended (VRPlayerService owns it): a reference check, only on the one locked NPC.
            if (_isLocked && _vrPlayerService.SpellLockTarget != _npcContainer)
                SetLocked(false);

            if (!IsHighlighted && !_isPreviewed)
                return;

            var cameraPosition = _mainCamera.transform.position;
            var canvasTransform = _nameCanvas.transform;

            // Position canvas at the top of bounds
            var namePosition = transform.position;
            if (_cachedObjectRenderer != null)
            {
                var bounds = _cachedObjectRenderer.bounds;
                namePosition = new Vector3(bounds.center.x, bounds.max.y, bounds.center.z);
            }

            // Locked or previewed from afar: the name keeps the size it has at LockNameFullSizeDistance and stays
            // above the object - a preview a bit smaller (TelekinesisPreviewNameScale).
            var isPreviewOnly = _isPreviewed && !IsHighlighted;
            if (_isLocked || isPreviewOnly)
            {
                var sizeFactor = Mathf.Max(1f,
                    Vector3.Distance(cameraPosition, namePosition) / VRConstants.Magic.LockNameFullSizeDistance);
                if (isPreviewOnly)
                    sizeFactor *= VRConstants.Magic.TelekinesisPreviewNameScale;
                canvasTransform.localScale = _nameCanvasScale * sizeFactor;
                if (_nameCanvasRect != null)
                    namePosition.y += _nameCanvasRect.rect.height * canvasTransform.lossyScale.y * 0.5f *
                                      (1f - 1f / sizeFactor);
            }

            canvasTransform.position = namePosition;

            // Rotate to face camera (direction from parent object to camera)
            canvasTransform.rotation = Quaternion.LookRotation(-(cameraPosition - transform.position).normalized);
        }

        /// <summary>
        /// Reset everything (e.g. when GO is culled out.)
        /// </summary>
        private void OnDisable()
        {
            if (_nameCanvas == null)
                return;

            foreach (var target in _highlightTargets)
                _dynamicMaterialService.ResetAllDynamicValues(target);

            _isHovered = false;
            _isLocked = false;
            _isPreviewed = false;
            SetNameFaint(false);
            _nameCanvas.transform.localScale = _nameCanvasScale;
            // A culled object's name doesn't hang in the air when it comes back.
            _nameCanvas.SetActive(false);
        }

        private void SetFocusName()
        {
            _nameCanvas.SetActive(true);

            var vobContainer = VobContainer;
            if (vobContainer != null)
            {
                _nameText.text = vobContainer.Props.GetFocusName();
                return;
            }

            var npcLoader = GetComponentInParent<NpcLoader>();
            if (npcLoader != null)
            {
                _nameText.text = npcLoader.Npc.GetUserData().PrefabProps.GetFocusName();
                return;
            }
        }
    }
}
