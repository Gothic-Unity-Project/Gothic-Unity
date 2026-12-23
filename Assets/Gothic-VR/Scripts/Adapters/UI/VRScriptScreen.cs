using System.Collections.Generic;
using System.Linq;
using Gothic.Core;
using Gothic.Core.Adapters.UI;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.UI;
using Gothic.Core.Services;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.UI;
using Gothic.Core.Services.Vobs;
using Gothic.VR.Interaction.Models;
using Gothic.VR.Interaction.Ports;
using Reflex.Attributes;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters.UI
{
    /// <summary>
    /// What Ikarus/LeGo scripts draw on Gothic's screen (ScriptScreenService: views, texts, item renders - e.g. The
    /// Chronicles Of Myrtana's crafting panel) as a panel in the world: the part of the screen they draw on, placed
    /// beside the player's view. In a dialog it stays left of the dialog box, facing the head (placed once where the
    /// box isn't shown); outside one (a mod's HUD text) it follows the head. Views are their texture,
    /// texts Gothic's font, an item render the item's mesh turning in front of the panel.
    /// In a dialog the left stick pushed sideways (moving is locked then) and a click on a view are told to the
    /// scripts' side (ScriptScreenNavigated, ScriptScreenElementClicked).
    /// Built from code: one GameObject made by VRContextInteractionService, redrawn only after a change (once per
    /// frame at most); Update only reads the stick and turns the item while the panel is shown.
    /// </summary>
    public class VRScriptScreen : MonoBehaviour
    {
        [Inject] private readonly ScriptScreenService _screenService;
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly FontService _fontService;
        [Inject] private readonly TextureCacheService _textureCacheService;
        [Inject] private readonly VobService _vobService;
        [Inject] private readonly IVrInput _vrInput;
        [Inject] private readonly IVrUiPointers _vrUiPointers;

        // Size and place of the panel: 0.8 mm per pixel of the 1080p script screen (an 800 px panel is 64 cm), 1 m
        // from the eyes, turned 25 degrees to the left of the view and a bit below it - the dialog box stays in front.
        private const float _metersPerPixel = 0.0008f;
        private const float _distance = 1f;
        private const float _sideAngle = -25f;
        private const float _heightBelowEyes = 0.15f;
        // In a dialog: 3 cm left of the dialog box (at 1 m, more for a farther box).
        private const float _gapToDialogBox = 0.03f;
        // An item turns 4 cm in front of the panel, filling 80 % of its view.
        private const float _itemDepth = 0.04f;
        private const float _itemFill = 0.8f;
        private const float _itemDegreesPerSecond = 45f;
        private const float _stickPush = 0.8f;
        private const float _stickRelease = 0.3f;
        // Redrawn this many frames in a row: a script changes the screen every frame - worth knowing on Quest.
        private const int _busyRebuildFrames = 30;

        private readonly Vector3[] _boxCorners = new Vector3[4];
        private VRDialog _dialog;
        private RectTransform _canvasRoot;
        private Transform _itemRoot;
        private Canvas _canvas;
        private readonly Dictionary<int, (GameObject Holder, float Size)> _itemMeshes = new();
        private bool _isDirty;
        private bool _isVisible;
        private bool _isStickPushed;
        private int _lastRebuildFrame = -1;
        private int _rebuildsInARow;
        private bool _isBusyRebuildLogged;

        private void Awake()
        {
            this.Inject();
            CreateCanvas();
            _itemRoot = new GameObject("Items").transform;
            _itemRoot.SetParent(transform, false);
            GlobalEventDispatcher.ScriptScreenChanged.AddListener(OnScreenChanged);
            _canvasRoot.gameObject.SetActive(false);
            _itemRoot.gameObject.SetActive(false);
        }

        private void OnDestroy()
        {
            GlobalEventDispatcher.ScriptScreenChanged.RemoveListener(OnScreenChanged);
            if (_canvas != null)
                _vrUiPointers.UnregisterCanvas(_canvas);
        }

        private void OnScreenChanged()
        {
            _isDirty = true;
        }

        private void Update()
        {
            if (!_isVisible)
                return;

            foreach (var item in _itemMeshes.Values)
                item.Holder.transform.Rotate(0f, _itemDegreesPerSecond * Time.deltaTime, 0f, Space.Self);
            if (_gameStateService.Dialogs.IsInDialog)
            {
                ReadStick();
                // Beside the dialog box, which turns to the head: placed once when there's no box.
                PlaceBesideDialogBox();
            }
            else
                // No dialog pins the player: a HUD text stays in view.
                Place();
        }

        private void LateUpdate()
        {
            if (!_isDirty)
                return;
            _isDirty = false;
            CountRebuild();
            Rebuild();
        }

        private void CountRebuild()
        {
            _rebuildsInARow = Time.frameCount == _lastRebuildFrame + 1 ? _rebuildsInARow + 1 : 1;
            _lastRebuildFrame = Time.frameCount;
            if (_rebuildsInARow < _busyRebuildFrames || _isBusyRebuildLogged)
                return;
            _isBusyRebuildLogged = true;
            Logger.LogWarning($"[VRScriptScreen] Redrawn {_busyRebuildFrames} frames in a row - a script changes " +
                              "the screen every frame (logged once).", LogCat.Ui);
        }

        private void ReadStick()
        {
            var stick = _vrInput.GetThumbstick(VrHandSide.Left);
            var x = Mathf.Abs(stick.x);
            if (_isStickPushed)
            {
                _isStickPushed = x > _stickRelease;
                return;
            }
            if (x < _stickPush || x < Mathf.Abs(stick.y))
                return;

            _isStickPushed = true;
            GlobalEventDispatcher.ScriptScreenNavigated.Invoke(stick.x < 0f ? -1 : 1);
        }

        private void CreateCanvas()
        {
            var canvasGo = new GameObject("Canvas", typeof(RectTransform));
            canvasGo.transform.SetParent(transform, false);
            canvasGo.transform.localScale = Vector3.one * _metersPerPixel;
            _canvasRoot = (RectTransform)canvasGo.transform;
            _canvas = canvasGo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.WorldSpace;
            canvasGo.AddComponent<GraphicRaycaster>();
            _vrUiPointers.RegisterCanvas(_canvas);
        }

        private void Rebuild()
        {
            var elements = _screenService.Elements.Where(i => i.IsOpen && !i.IsScreenTint).OrderBy(i => i.Order)
                .ToList();
            if (elements.Count == 0)
            {
                Clear(new HashSet<int>());
                SetVisible(false);
                return;
            }

            var bounds = GetPixelBounds(elements);
            _canvasRoot.sizeDelta = bounds.size;
            if (!_isVisible && !(_gameStateService.Dialogs.IsInDialog && PlaceBesideDialogBox()))
                Place();
            SetVisible(true);

            foreach (Transform child in _canvasRoot)
                Destroy(child.gameObject);
            var usedItems = new HashSet<int>();
            foreach (var element in elements)
            {
                var rect = ToPixelRect(element);
                // The panel's center is the middle of what is drawn; Gothic's y goes down.
                var center = new Vector2(rect.center.x - bounds.center.x, bounds.center.y - rect.center.y);
                switch (element.Kind)
                {
                    case ScriptScreenElementKind.Text:
                        CreateText(element, center, rect.size);
                        break;
                    case ScriptScreenElementKind.Item:
                        ShowItem(element, center, rect.size);
                        usedItems.Add(element.ItemInstance);
                        break;
                    default:
                        CreateView(element, center, rect.size);
                        break;
                }
            }
            Clear(usedItems);
        }

        private static Rect GetPixelBounds(List<ScriptScreenElement> elements)
        {
            var bounds = ToPixelRect(elements[0]);
            foreach (var element in elements)
            {
                var rect = ToPixelRect(element);
                bounds = Rect.MinMaxRect(Mathf.Min(bounds.xMin, rect.xMin), Mathf.Min(bounds.yMin, rect.yMin),
                    Mathf.Max(bounds.xMax, rect.xMax), Mathf.Max(bounds.yMax, rect.yMax));
            }
            return bounds;
        }

        private static Rect ToPixelRect(ScriptScreenElement element)
        {
            return Rect.MinMaxRect(ScriptScreenService.ToPixelX(Mathf.Min(element.X1, element.X2)),
                ScriptScreenService.ToPixelY(Mathf.Min(element.Y1, element.Y2)),
                ScriptScreenService.ToPixelX(Mathf.Max(element.X1, element.X2)),
                ScriptScreenService.ToPixelY(Mathf.Max(element.Y1, element.Y2)));
        }

        /// <summary>
        /// Beside the player's view, facing him. The player is pinned in a dialog, so it stays readable.
        /// </summary>
        private void Place()
        {
            var head = Camera.main;
            if (head == null)
            {
                Logger.LogWarning("[VRScriptScreen] No main camera - the script screen stays where it was.", LogCat.Ui);
                return;
            }

            var forward = head.transform.forward;
            forward.y = 0f;
            forward = forward.sqrMagnitude > 0.0001f ? forward.normalized : Vector3.forward;
            var direction = Quaternion.Euler(0f, _sideAngle, 0f) * forward;
            transform.SetPositionAndRotation(
                head.transform.position + direction * _distance + Vector3.down * _heightBelowEyes,
                Quaternion.LookRotation(direction));
            transform.localScale = Vector3.one;
        }

        /// <summary>
        /// Left of the shown dialog box, centered on its height, facing the head. Farther boxes make the panel bigger
        /// by their distance, so it reads as at 1 m. False without a shown box.
        /// </summary>
        private bool PlaceBesideDialogBox()
        {
            var head = Camera.main;
            _dialog ??= FindFirstObjectByType<VRDialog>(FindObjectsInactive.Include);
            if (head == null || _dialog == null || !_dialog.TryGetBoxCorners(_boxCorners))
                return false;

            var boxCenter = (_boxCorners[0] + _boxCorners[2]) * 0.5f;
            var boxRight = _boxCorners[3] - _boxCorners[0];
            var boxWidth = boxRight.magnitude;
            if (boxWidth < 0.0001f)
                return false;
            boxRight /= boxWidth;

            var headPosition = head.transform.position;
            var scale = Mathf.Max(1f, Vector3.Distance(headPosition, boxCenter) / _distance);
            var panelWidth = _canvasRoot.sizeDelta.x * _metersPerPixel * scale;
            var center = boxCenter - boxRight * (boxWidth * 0.5f + _gapToDialogBox * scale + panelWidth * 0.5f);
            var toPanel = center - headPosition;
            if (toPanel.sqrMagnitude < 0.0001f)
                return false;

            transform.SetPositionAndRotation(center, Quaternion.LookRotation(toPanel));
            transform.localScale = Vector3.one * scale;
            return true;
        }

        private void SetVisible(bool isVisible)
        {
            if (_isVisible == isVisible)
                return;
            Logger.Log($"[VRScriptScreen] Script screen {(isVisible ? "shown" : "hidden")}", LogCat.Ui);
            _isVisible = isVisible;
            _canvasRoot.gameObject.SetActive(isVisible);
            _itemRoot.gameObject.SetActive(isVisible);
            // Only when it appears or goes: the scripts redraw the panel on every tab switch - a held stick would
            // switch again every frame.
            _isStickPushed = false;
        }

        private RectTransform CreateChild(string goName, Vector2 center, Vector2 size)
        {
            var go = new GameObject(goName, typeof(RectTransform));
            go.transform.SetParent(_canvasRoot, false);
            var rect = (RectTransform)go.transform;
            rect.anchoredPosition = center;
            rect.sizeDelta = size;
            return rect;
        }

        private void CreateView(ScriptScreenElement element, Vector2 center, Vector2 size)
        {
            var rect = CreateChild($"View_{element.Texture}", center, size);
            var image = rect.gameObject.AddComponent<RawImage>();
            var texture = string.IsNullOrEmpty(element.Texture) ? null
                : _textureCacheService.TryGetTexture(element.Texture);
            if (texture != null)
                image.texture = texture;
            else
                // Nothing to draw (LeGo draws no texture either), but still a target for clicks.
                image.color = Color.clear;

            var id = element.Id;
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(() => GlobalEventDispatcher.ScriptScreenElementClicked.Invoke(id));
        }

        private void CreateText(ScriptScreenElement element, Vector2 center, Vector2 size)
        {
            var rect = CreateChild("Text", center, size);
            var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            GothicText.Apply(text, isTinted: true);
            var font = _fontService.TryGetFont(element.Font);
            if (font != null)
                text.spriteAsset = font;
            text.fontSize = Mathf.Max(1, _fontService.GetFontHeight(element.Font));
            text.alignment = TextAlignmentOptions.TopLeft;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Overflow;
            text.raycastTarget = false;
            text.color = ToColor(element.Color);
            text.text = element.Text;
        }

        /// <summary>
        /// The item's mesh in front of the panel, sized to its view. The same item stays (and keeps turning) when
        /// the scripts draw the panel again.
        /// </summary>
        private void ShowItem(ScriptScreenElement element, Vector2 center, Vector2 size)
        {
            if (!_itemMeshes.TryGetValue(element.ItemInstance, out var item))
            {
                if (!TryCreateItemMesh(element.ItemInstance, out item))
                    return;
                _itemMeshes[element.ItemInstance] = item;
            }

            var holder = item.Holder.transform;
            holder.localPosition = new Vector3(center.x * _metersPerPixel, center.y * _metersPerPixel, -_itemDepth);
            var viewSize = Mathf.Min(size.x, size.y) * _metersPerPixel * _itemFill;
            holder.localScale = Vector3.one * (viewSize / Mathf.Max(item.Size, 0.001f));
        }

        /// <summary>
        /// A holder (turns, scaled to the view) with the item's mesh centered on it. Size: the mesh's largest side.
        /// </summary>
        private bool TryCreateItemMesh(int itemInstance, out (GameObject Holder, float Size) item)
        {
            var holder = new GameObject($"Item_{itemInstance}");
            holder.transform.SetParent(_itemRoot, false);
            item = (holder, 1f);

            var mesh = _vobService.CreateItemMesh(itemInstance, holder);
            if (mesh == null)
            {
                Logger.LogWarningOnce($"VRScriptScreen.Item.{itemInstance}",
                    $"[VRScriptScreen] Item {itemInstance} has no mesh - its render stays empty (logged once).",
                    LogCat.Ui);
                Destroy(holder);
                return false;
            }

            // Only to look at: no physics, no grabbing.
            foreach (var collider in mesh.GetComponentsInChildren<Collider>(true))
                Destroy(collider);

            var renderers = mesh.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
                return true;
            var bounds = renderers[0].bounds;
            foreach (var meshRenderer in renderers)
                bounds.Encapsulate(meshRenderer.bounds);
            // Made at scale 1: the bounds are meters, the turning point is the mesh's middle.
            mesh.transform.position -= bounds.center - holder.transform.position;
            item.Size = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
            return true;
        }

        private void Clear(HashSet<int> keptItems)
        {
            foreach (var item in _itemMeshes.Keys.Where(i => !keptItems.Contains(i)).ToList())
            {
                Destroy(_itemMeshes[item].Holder);
                _itemMeshes.Remove(item);
            }
        }

        /// <summary>
        /// Gothic's zColor (alpha << 24 | red << 16 | green << 8 | blue). No alpha means opaque: LeGo's default
        /// color (0 becomes 1) would else be invisible.
        /// </summary>
        private static Color32 ToColor(int color)
        {
            var alpha = (byte)((color >> 24) & 0xFF);
            return new Color32((byte)((color >> 16) & 0xFF), (byte)((color >> 8) & 0xFF), (byte)(color & 0xFF),
                alpha == 0 ? (byte)255 : alpha);
        }
    }
}
