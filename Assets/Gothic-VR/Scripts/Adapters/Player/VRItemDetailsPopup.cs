using System.Text;
using Gothic.Core;
using Gothic.Core.Adapters.Properties.Vobs;
using Gothic.Core.Adapters.Vob;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Vm;
using Gothic.VR.Interaction.Components;
using Gothic.VR.Services;
using Reflex.Attributes;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using ZenKit.Daedalus;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters.Player
{
    /// <summary>
    /// V2 (Immersion option itemDetailsPopup, on by default): "backpack mode" - while the backpack is held in one hand
    /// and the other hand holds an item (or is near one inside the backpack), a popup above the item shows what
    /// Gothic's inventory shows: description, amount and the C_Item text[]/count[] rows (damage, protection, required
    /// attributes, value, ...).
    /// On the backpack prefab next to VRBackpack. On the trade counter (VRTradeCounter, no backpack to hold): items
    /// near the hand in its slots and in the trader's goods lying on it, and items in hand while the hero's backpack isn't held.
    /// Any VR backend (IVrRig hands, VrInteractable).
    /// </summary>
    public class VRItemDetailsPopup : MonoBehaviour
    {
        // C_Item has 6 text[]/count[] rows.
        private const int _textRowCount = 6;
        private const float _canvasScale = 0.001f;
        private const float _heightAboveItem = 0.05f;
        private const float _pullTowardsCamera = 0.15f;
        // Max distance between the free hand and an item inside the backpack (or on the counter) to show its popup.
        private const float _hoverDistance = 0.12f;
        private const float _updateInterval = 0.1f;
        // VR-only prefab ("Resources/VR/Prefabs/UI"): background and auto-sized text.
        private const string _popupPrefabPath = "Prefabs/UI/ItemDetailsPopup";

        [Inject] private readonly ConfigService _configService;
        [Inject] private readonly ResourceCacheService _resourceCacheService;
        [Inject] private readonly VRPlayerService _vrPlayerService;
        [Inject] private readonly VmExternalService _vmExternalService;

        private VrInteractable _backpack;
        private bool _isCounter;
        private GameObject _canvasGo;
        private bool _isCanvasMissing;
        private TMP_Text _text;
        private GameObject _shownItem;
        private Renderer[] _shownItemRenderers;
        private float _updateTimer;
        // Immersion option itemDetailsPopup (Gothic.ini, refreshed on PlayerPrefUpdated).
        private bool _isOptionOn = VRConstants.ItemDetailsPopupDefaultValue == 1;


        private void Awake()
        {
            this.Inject();
        }

        private void Start()
        {
            _isCounter = GetComponent<VRBackpack>() == null;
            _backpack = _isCounter ? null : GetComponent<VrInteractable>();
            ReadOption();
            GlobalEventDispatcher.PlayerPrefUpdated.AddListener(OnPlayerPrefUpdated);
        }

        private void OnDestroy()
        {
            GlobalEventDispatcher.PlayerPrefUpdated.RemoveListener(OnPlayerPrefUpdated);
            if (_canvasGo != null)
                Destroy(_canvasGo);
        }

        private void OnPlayerPrefUpdated(string key, object value)
        {
            if (key == VRConstants.IniNames.ItemDetailsPopup)
                ReadOption();
        }

        private void ReadOption()
        {
            var gothicIni = _configService.Gothic;
            if (gothicIni != null)
                _isOptionOn = gothicIni.GetInt(VRConstants.IniNames.ItemDetailsPopup,
                    VRConstants.ItemDetailsPopupDefaultValue) == 1;
        }

        private void LateUpdate()
        {
            _updateTimer += Time.deltaTime;
            if (_updateTimer >= _updateInterval)
            {
                _updateTimer = 0f;
                UpdateShownItem();
            }

            if (_shownItem != null)
                FollowItem();
        }

        /// <summary>
        /// Re-evaluated every tick (not only on change): the text refreshes e.g. the amount after eating from a stack,
        /// and the popup hides as soon as the item isn't held/near anymore (e.g. stored in the backpack).
        /// </summary>
        private void UpdateShownItem()
        {
            var item = FindItemToShow();
            if (item == null || !TryBuildCanvas() || !TrySetText(item))
            {
                _shownItem = null;
                if (_canvasGo != null)
                    _canvasGo.SetActive(false);
                return;
            }

            if (item != _shownItem)
            {
                _shownItem = item;
                var root = item.GetComponentInParent<VobLoader>();
                _shownItemRenderers = (root != null ? root.gameObject : item).GetComponentsInChildren<Renderer>();
            }

            _canvasGo.SetActive(true);
        }

        /// <summary>
        /// Backpack in one hand. The other hand either holds an item or is near one inside the backpack's slots (no
        /// backend reports socketed items as hovered reliably - HVR never did).
        /// </summary>
        private GameObject FindItemToShow()
        {
            var rig = _vrPlayerService.VRContextInteractionService?.Rig;
            if (!_isOptionOn || rig == null ||
                (!_isCounter && (_backpack == null || !IsHeldByHand(rig, _backpack))))
                return null;
            // A held backpack shows the held item with its own popup.
            var isBackpackHeld = _isCounter && IsAnyBackpackHeld(rig);

            foreach (var hand in rig.HandGrabbers)
            {
                if (hand == null || (!_isCounter && hand.Held == _backpack))
                    continue;

                var held = hand.Held;
                if (held != null)
                {
                    if (isBackpackHeld)
                        continue;
                    return IsItem(held) ? held.gameObject : null;
                }

                // The item the hand's laser points at - the laser grabs it,
                // the hand had to be moved to the item only to read it.
                var hovered = rig.GetDistanceHovered(hand.HandSide);
                if (hovered != null && hovered != _backpack && hovered.transform.IsChildOf(transform) &&
                    IsItem(hovered))
                    return hovered.gameObject;

                var handVisual = rig.GetHandVisual(hand.HandSide);
                var handPosition = handVisual != null ? handVisual.position
                    : _vrPlayerService.GetHandModelGo(hand.HandSide)?.transform.position;
                var near = handPosition.HasValue ? FindItemNear(handPosition.Value) : null;
                if (near != null)
                    return near.gameObject;
            }

            return null;
        }

        private static bool IsHeldByHand(Gothic.VR.Interaction.Ports.IVrRig rig, VrInteractable interactable)
        {
            foreach (var hand in rig.HandGrabbers)
            {
                if (hand != null && hand.Held == interactable)
                    return true;
            }
            return false;
        }

        private static bool IsAnyBackpackHeld(Gothic.VR.Interaction.Ports.IVrRig rig)
        {
            foreach (var hand in rig.HandGrabbers)
            {
                if (hand != null && hand.Held != null &&
                    hand.Held.GetComponentInParent<VRBackpack>() != null && !IsItem(hand.Held))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// The closest item inside this backpack (its slots) or on this counter, near the hand.
        /// </summary>
        private VrInteractable FindItemNear(Vector3 position)
        {
            VrInteractable closest = null;
            var closestDistance = _hoverDistance;

            foreach (var item in GetComponentsInChildren<VrInteractable>())
            {
                if (item == _backpack || !IsItem(item))
                    continue;

                var distance = Vector3.Distance(item.transform.position, position);
                if (distance >= closestDistance)
                    continue;

                closestDistance = distance;
                closest = item;
            }

            return closest;
        }

        private static bool IsItem(Component interactable)
        {
            var container = interactable.GetComponentInParent<VobLoader>()?.Container;
            return container != null && container.Vob.Type == VirtualObjectType.oCItem;
        }

        private bool TrySetText(GameObject itemGo)
        {
            var container = itemGo.GetComponentInParent<VobLoader>()?.Container;
            if (container == null || container.Vob.Type != VirtualObjectType.oCItem)
                return false;

            var item = container.PropsAs<VobItemProperties2>()?.Instance;
            if (item == null)
                return false;

            // A mod's description function may change it (The Chronicles Of Myrtana: " (Niespróbowane)" dishes).
            _vmExternalService.RefreshItemDescription(item);
            var title = string.IsNullOrEmpty(item.Description) ? item.Name : item.Description;
            var amount = container.Vob is IItem vobItem ? vobItem.Amount : 1;

            var sb = new StringBuilder();
            sb.Append("<b>").Append(title).Append("</b>");
            if (amount > 1)
                sb.Append("  x").Append(amount);
            sb.Append('\n');

            AppendTextRows(sb, item);

            _text.text = sb.ToString();
            return true;
        }

        /// <summary>
        /// Like Gothic's inventory: a row is shown when its text is set, the count only when it's not 0.
        /// </summary>
        private static void AppendTextRows(StringBuilder sb, ItemInstance item)
        {
            for (var i = 0; i < _textRowCount; i++)
            {
                var slot = (ItemTextSlot)i;
                var text = item.GetText(slot);
                if (string.IsNullOrWhiteSpace(text))
                    continue;

                var count = item.GetCount(slot);
                sb.Append('\n').Append(text.Trim());
                if (count != 0)
                    sb.Append("<pos=75%>").Append(count);
            }
        }

        /// <summary>
        /// Placed above the item's rendered bounds (not its pivot) - big items like armor would cover it otherwise -
        /// and pulled a bit towards the camera so it doesn't end up inside the item.
        /// </summary>
        private Camera _camera;

        private void FollowItem()
        {
            if (_camera == null)
                _camera = Camera.main;
            var cam = _camera;
            var anchor = _shownItem.transform.position;

            if (_shownItemRenderers is { Length: > 0 })
            {
                var bounds = new Bounds();
                var hasBounds = false;
                foreach (var r in _shownItemRenderers)
                {
                    if (r == null || !r.enabled)
                        continue;
                    if (!hasBounds) { bounds = r.bounds; hasBounds = true; }
                    else bounds.Encapsulate(r.bounds);
                }

                if (hasBounds)
                    anchor = new Vector3(bounds.center.x, bounds.max.y, bounds.center.z);
            }

            var position = anchor + Vector3.up * _heightAboveItem;
            if (cam != null)
                position += (cam.transform.position - position).normalized * _pullTowardsCamera;

            _canvasGo.transform.position = position;
            if (cam != null)
                _canvasGo.transform.rotation = Quaternion.LookRotation(_canvasGo.transform.position - cam.transform.position);
        }

        /// <summary>
        /// Built for the first item to show, from the prefab cache instead of a serialized reference: the trade
        /// counter adds this component in code (no prefab to hold a reference), and the backpack's Start runs before
        /// the cache is ready. A missing prefab is logged once instead of every tick.
        /// </summary>
        private bool TryBuildCanvas()
        {
            if (_canvasGo != null)
                return true;
            if (_isCanvasMissing)
                return false;
            _isCanvasMissing = true;

            // Not parented to the backpack: it follows the item in world space and must not inherit the backpack's scale.
            var canvasGo = _resourceCacheService.TryGetPrefabObject(_popupPrefabPath, "_ItemDetailsPopup");
            _text = canvasGo != null ? canvasGo.GetComponentInChildren<TMP_Text>(true) : null;
            if (_text == null)
            {
                Logger.LogError("[VRItemDetailsPopup] Popup prefab or its text is missing - no item details.",
                    LogCat.VR);
                if (canvasGo != null)
                    Destroy(canvasGo);
                return false;
            }

            // Lives as long as its owner: the world scene it would be created in is unloaded on a level change.
            if (gameObject.scene.IsValid() && canvasGo.scene != gameObject.scene)
                SceneManager.MoveGameObjectToScene(canvasGo, gameObject.scene);

            _isCanvasMissing = false;
            _canvasGo = canvasGo;
            _canvasGo.transform.localScale = Vector3.one * _canvasScale;
            return true;
        }
    }
}
