using System;
using System.Collections.Generic;
using System.Linq;
using Gothic.Core.Const;
using Gothic.Core.Logging;
using Gothic.Core.Model.UI.Menu;
using Gothic.Core.Model.UI.MenuItem;
using Gothic.Core.Extensions;
using Gothic.Core.Models.Caches;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Meshes;
using Gothic.Core.Services.UI;
using Gothic.Core.Services.Vm;
using MyBox;
using Reflex.Attributes;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Adapters.UI.Menus
{
    public abstract class AbstractMenu : MonoBehaviour
    {
        [Inject] protected readonly ConfigService ConfigService;
        [Inject] protected readonly UIEventsService UIEventsService;
        [Inject] protected readonly FontService FontService;
        [Inject] protected readonly TextureService TextureService;
        [Inject] private readonly VmService _vmService;
        [Inject] private readonly ResourceCacheService _resourceCacheService;

        protected MenuHandler MenuHandler;
        protected AbstractMenuInstance MenuInstance;
        [SerializeField] protected GameObject Canvas;
        [SerializeField] protected GameObject Background;
        [SerializeField] protected TMP_Text Comment;

        protected Dictionary<string, (AbstractMenuItemInstance item, GameObject go)> MenuItemCache = new();

        // Ini value of each slider the player is dragging that applies on release (IsAppliedOnRelease).
        private readonly Dictionary<AbstractMenuItemInstance, float> _pendingSliderValues = new();

        // Items with a Page (AbstractMenuItemInstance.Page). Only the current page's items are visible.
        private readonly List<(AbstractMenuItemInstance item, GameObject go)> _pagedItems = new();
        private GameObject _pageUpArrow;
        private GameObject _pageDownArrow;
        private int _currentPage;
        private int _pageCount;
        // Items this menu disabled, with their text color to give back when they get enabled again. Without text,
        // they are hidden instead (others may be hidden by their menu for other reasons).
        private readonly Dictionary<GameObject, Color> _disabledItemColors = new();
        private readonly HashSet<GameObject> _hiddenItems = new();
        // Pictures scripts put on items while the menu runs (SetItemBackPic): one child per item, one material per
        // texture.
        private readonly Dictionary<GameObject, GameObject> _scriptBackPics = new();
        private readonly Dictionary<string, Material> _scriptBackPicMaterials = new();

        // Pixel ratio of whole menu (Canvas) is based on background picture pixel and virtual pixels named inside Daedalus.
        protected float PixelRatioX;
        protected float PixelRatioY;

        // The board behind every menu is this large in canvas units, whatever its picture's resolution: mods bring
        // larger ones (The Chronicles Of Myrtana: 1024 instead of 512), the texts ended up next to the board.
        private const float _canvasSize = 512f;
        private const float _smallFontSize = 16f;
        private const float _bigFontSize = 36f;
        private float _bigMenuFontSize;

        public virtual void InitializeMenu(AbstractMenuInstance menuInstance)
        {
            MenuHandler = transform.parent.GetComponent<MenuHandler>();
            
            MenuInstance = menuInstance;
            
            CreateRootElements();
        }
        
        protected abstract void Undefined(string itemName, string commandName);

        protected virtual void Back(string itemName, string commandName)
        {
            MenuHandler.BackMenu();
        }

        protected abstract void StartMenu(string itemName, string commandName);

        protected abstract void StartItem(string itemName, string commandName);

        protected abstract void Close(string itemName, string commandName);

        protected abstract void ConsoleCommand(string itemName, string commandName);
        protected abstract void PlaySound(string itemName, string commandName);
        protected abstract void ExecuteCommand(string itemName, string commandName);

        protected virtual bool IsMenuItemActive(string menuItemName)
        {
            if ( _vmService.DisabledGothicMenuSettings.Contains(menuItemName))
                return false;
            else
                return true;
        }
        
        /// <summary>
        /// Whether an item can be used depends on the game (e.g. saving only while the hero is alive in a world), so it
        /// is checked each time the menu shows, not only when it is built.
        /// </summary>
        private void OnEnable()
        {
            foreach (var (item, go) in MenuItemCache.Values)
                ApplyItemState(go, item);
        }

        public void ToggleVisibility()
        {
            if (gameObject.activeSelf)
            {
                SetInvisible();
            }
            else
            {
                SetVisible();
            }
        }

        public virtual void SetVisible()
        {
            gameObject.SetActive(true);
        }

        public virtual void SetInvisible()
        {
            gameObject.SetActive(false);
        }

        private void CreateRootElements()
        {
            var backPic = TextureService.GetMaterial(MenuInstance.BackPic);
            if (backPic.mainTexture == null)
            {
                // Some mod menus (e.g. New Balance's MENU_MAIN under Union) define no backPic.
                backPic = TextureService.MainMenuSaveLoadBackgroundMaterial;
            }

            SetupBackground(backPic);
            SetupCanvasSize();
            ComputePixelRatios();
            _bigMenuFontSize = GetBigFontSize();
            BuildAllMenuItems();
            SeparateOverlappingHitAreas();
            SetupPaging();
        }

        /// <summary>
        /// Gothic selects menu items with the keys, so their boxes may overlap: The Chronicles Of Myrtana's "Wstecz"
        /// (x -1000..5192) and "Dalej" (3000..9192) in the game options share a third of their width, a pointer there
        /// hit "Dalej" (drawn later) right next to the word "Wstecz". Each of two overlapping items gets the part of
        /// the overlap on its side of the middle between them, by its text's raycastPadding.
        /// </summary>
        private void SeparateOverlappingHitAreas()
        {
            var targets = MenuItemCache.Values
                .Where(cached => cached.go.GetComponent<Button>() != null)
                .Select(cached => (cached.item, text: cached.go.GetComponentInChildren<TMP_Text>()))
                .Where(target => target.text != null && target.text.raycastTarget)
                .ToList();
            var rects = targets.Select(target => GetCanvasRect(target.text.rectTransform)).ToList();

            for (var i = 0; i < targets.Count; i++)
            {
                for (var j = i + 1; j < targets.Count; j++)
                {
                    // Items of two different pages never show together (SetupPaging).
                    var pageA = targets[i].item.Page;
                    var pageB = targets[j].item.Page;
                    if (pageA.HasValue && pageB.HasValue && pageA != pageB)
                        continue;
                    // Only boxes that overlap at their edges: one inside the other is left as it is.
                    if (!IsEdgeOverlap(rects[i], rects[j]))
                        continue;

                    SeparateHitAreas(targets[i].text, rects[i], targets[j].text, rects[j]);
                }
            }
        }

        private void SeparateHitAreas(TMP_Text textA, Rect rectA, TMP_Text textB, Rect rectB)
        {
            var (paddingA, paddingB) = GetHitPaddings(rectA, rectB);
            AddHitPadding(textA, paddingA.x, paddingA.y, paddingA.z, paddingA.w);
            AddHitPadding(textB, paddingB.x, paddingB.y, paddingB.z, paddingB.w);

            Logger.LogEditor($"[Menu] {MenuInstance.Name}: {textA.transform.parent.name} and " +
                             $"{textB.transform.parent.name} overlap - each is hit on its side.", LogCat.Ui);
        }

        /// <summary>
        /// Whether two items' boxes overlap at their edges (SeparateOverlappingHitAreas): one inside the other, or
        /// with the center of one inside the other, is left as it is.
        /// </summary>
        public static bool IsEdgeOverlap(Rect rectA, Rect rectB)
        {
            return rectA.Overlaps(rectB) && !rectA.Contains(rectB.center) && !rectB.Contains(rectA.center);
        }

        /// <summary>
        /// The raycastPadding (left, bottom, right, top - a positive value shrinks the hit area) that splits two
        /// overlapping boxes at the middle between their centers, in the boxes' units.
        /// </summary>
        public static (Vector4 paddingA, Vector4 paddingB) GetHitPaddings(Rect rectA, Rect rectB)
        {
            var delta = rectB.center - rectA.center;
            var middle = (rectA.center + rectB.center) / 2;
            if (Mathf.Abs(delta.x) >= Mathf.Abs(delta.y))
            {
                var leftPadding = new Vector4(0, 0, (delta.x >= 0 ? rectA : rectB).xMax - middle.x, 0);
                var rightPadding = new Vector4(middle.x - (delta.x >= 0 ? rectB : rectA).xMin, 0, 0, 0);
                return delta.x >= 0 ? (leftPadding, rightPadding) : (rightPadding, leftPadding);
            }

            var bottomPadding = new Vector4(0, 0, 0, (delta.y >= 0 ? rectA : rectB).yMax - middle.y);
            var topPadding = new Vector4(0, middle.y - (delta.y >= 0 ? rectB : rectA).yMin, 0, 0);
            return delta.y >= 0 ? (bottomPadding, topPadding) : (topPadding, bottomPadding);
        }

        /// <summary>
        /// Canvas units in, the text's own units into its raycastPadding; the largest padding of a side stays.
        /// </summary>
        private void AddHitPadding(TMP_Text text, float left = 0, float bottom = 0, float right = 0, float top = 0)
        {
            var scale = text.rectTransform.lossyScale;
            var canvasScale = Canvas.transform.lossyScale;
            var scaleX = Mathf.Approximately(scale.x, 0) ? 1 : canvasScale.x / scale.x;
            var scaleY = Mathf.Approximately(scale.y, 0) ? 1 : canvasScale.y / scale.y;
            var padding = text.raycastPadding;
            text.raycastPadding = new Vector4(
                Mathf.Max(padding.x, left * scaleX),
                Mathf.Max(padding.y, bottom * scaleY),
                Mathf.Max(padding.z, right * scaleX),
                Mathf.Max(padding.w, top * scaleY));
        }

        private Rect GetCanvasRect(RectTransform rectTransform)
        {
            var corners = new Vector3[4];
            rectTransform.GetWorldCorners(corners);
            var canvasTransform = Canvas.transform;
            var min = canvasTransform.InverseTransformPoint(corners[0]);
            var max = canvasTransform.InverseTransformPoint(corners[2]);
            return Rect.MinMaxRect(Mathf.Min(min.x, max.x), Mathf.Min(min.y, max.y), Mathf.Max(min.x, max.x),
                Mathf.Max(min.y, max.y));
        }
        
        private void BuildAllMenuItems()
        {
            foreach (var item in MenuInstance.Items)
            {
                CreateMenuItem(item);
            }
        }

        private void CreateMenuItem(AbstractMenuItemInstance item)
        {
            var itemGo = InstantiateItemGameObject(item);
            itemGo.transform.localPosition = Vector3.zero;
            MenuItemCache[item.Name] = (item, itemGo);

            ConfigureRectTransform(itemGo, item, out var itemWidth, out var itemHeight);
            AddBackPicIfAny(itemGo, item, itemWidth, itemHeight);
            SetupTextIfAny(itemGo, item, itemWidth, itemHeight);
            SetupCommentIfAny(itemGo, item);
            ApplyItemState(itemGo, item);
        }

        /// <summary>
        /// A menu with more option rows than fit gets up/down arrows right of its rows, one arrow width apart, like
        /// the quest log's text viewer.
        /// </summary>
        private void SetupPaging()
        {
            foreach (var cachedItem in MenuItemCache.Values)
            {
                // A disabled item hidden by ApplyItemState() stays hidden on its page too.
                if (cachedItem.item.Page.HasValue && cachedItem.go.activeSelf)
                    _pagedItems.Add(cachedItem);
            }

            _pageCount = _pagedItems.Count == 0 ? 0 : _pagedItems.Max(i => i.item.Page!.Value) + 1;
            if (_pageCount <= 1)
                return;

            var right = float.MinValue;
            var top = float.MinValue;
            var bottom = float.MaxValue;
            foreach (var (_, go) in _pagedItems)
            {
                var rect = go.GetComponent<RectTransform>();
                right = Mathf.Max(right, rect.anchoredPosition.x + rect.sizeDelta.x / 2);
                top = Mathf.Max(top, rect.anchoredPosition.y + rect.sizeDelta.y / 2);
                bottom = Mathf.Min(bottom, rect.anchoredPosition.y - rect.sizeDelta.y / 2);
            }

            _pageUpArrow = CreatePageArrow("ARROW_UP", TextureService.ArrowUpMaterial, right, top, true,
                () => ShowPage(_currentPage - 1));
            _pageDownArrow = CreatePageArrow("ARROW_DOWN", TextureService.ArrowDownMaterial, right, bottom, false,
                () => ShowPage(_currentPage + 1));

            ShowPage(0);
        }

        private GameObject CreatePageArrow(string arrowName, Material material, float rowsRight, float rowsEdgeY,
            bool isTop, UnityAction onClick)
        {
            var go = _resourceCacheService.TryGetPrefabObject(PrefabType.UiButtonTextured, name: arrowName,
                parent: Canvas)!;
            var rect = go.GetComponentInChildren<RectTransform>();
            var rend = go.GetComponentInChildren<MeshRenderer>();
            var button = go.GetComponentInChildren<Button>();

            go.transform.localScale = new Vector3(2, 2, 1);
            rend.sharedMaterial = material;
            button.onClick.AddListener(onClick);

            var arrowWidth = material.mainTexture.width * go.transform.localScale.x;
            var halfArrowHeight = material.mainTexture.height * go.transform.localScale.y / 2;
            rect.SetWidth(material.mainTexture.width);
            rect.SetHeight(material.mainTexture.height);
            // The arrow sits left of the menu border, beside the rows.
            rect.SetPositionX(rowsRight + arrowWidth * 1.15f);
            rect.SetPositionY(isTop ? rowsEdgeY - halfArrowHeight : rowsEdgeY + halfArrowHeight);

            var position = rect.localPosition;
            position.z = -0.03f;
            rect.localPosition = position;

            return go;
        }

        private void ShowPage(int page)
        {
            _currentPage = Mathf.Clamp(page, 0, _pageCount - 1);

            foreach (var (item, go) in _pagedItems)
                go.SetActive(item.Page == _currentPage);

            _pageUpArrow.SetActive(_currentPage > 0);
            _pageDownArrow.SetActive(_currentPage < _pageCount - 1);

            // The hovered item's pointer exit doesn't fire once it's hidden.
            if (Comment != null)
                Comment.text = string.Empty;
        }

        private void SetupBackground(Material backPic)
        {
            Background.GetComponentInChildren<MeshRenderer>().sharedMaterial = backPic;
        }

        private void SetupCanvasSize()
        {
            var canvasRect = Canvas.GetComponent<RectTransform>();
            canvasRect.SetWidth(_canvasSize);
            canvasRect.SetHeight(_canvasSize);
        }

        private void ComputePixelRatios()
        {
            PixelRatioX = (float)(MenuInstance.DimX + 1) / _canvasSize;
            PixelRatioY = (float)(MenuInstance.DimY + 1) / _canvasSize;
        }

        /// <summary>
        /// The size of big texts: as large as fits between two rows. The Chronicles Of Myrtana's main menu has its
        /// entries closer together than the original games.
        /// </summary>
        private float GetBigFontSize()
        {
            var rows = MenuInstance.Items
                .Where(item => item.Flags.HasFlag(MenuItemFlag.Selectable) && item.DimY > 0)
                .Select(item => item.PosY).Distinct().OrderBy(y => y).ToList();
            var size = _bigFontSize;
            for (var i = 1; i < rows.Count; i++)
                size = Mathf.Min(size, (rows[i] - rows[i - 1]) / PixelRatioY);
            return Mathf.Max(size, _smallFontSize);
        }

        private GameObject InstantiateItemGameObject(AbstractMenuItemInstance item)
        {
            GameObject itemGo;
            if (item.MenuItemType == MenuItemType.ListBox)
            {
                itemGo = _resourceCacheService.TryGetPrefabObject(PrefabType.UiEmpty, name: item.Name, parent: Canvas)!;
            }
            else if (item.Flags.HasFlag(MenuItemFlag.Selectable))
            {
                itemGo = _resourceCacheService.TryGetPrefabObject(PrefabType.UiButton, name: item.Name, parent: Canvas)!;
                var button = itemGo.GetComponentInChildren<Button>();
                button.onClick.AddListener(() => HandleMenuItemClick(item));
            }
            else if (item.MenuItemType == MenuItemType.ChoiceBox)
            {
                itemGo = _resourceCacheService.TryGetPrefabObject(PrefabType.UiButton, name: item.Name, parent: Canvas)!;
                var button = itemGo.GetComponentInChildren<Button>();
                button.onClick.AddListener(() => HandleChoiceBoxClick(item, itemGo));
            }
            else if (item.MenuItemType == MenuItemType.Slider)
            {
                itemGo = _resourceCacheService.TryGetPrefabObject(PrefabType.UiSlider, name: item.Name, parent: Canvas)!;
                SetSliderValues(itemGo, item);
            }
            else if (item.MenuItemType == MenuItemType.Text)
            {
                itemGo = _resourceCacheService.TryGetPrefabObject(PrefabType.UiText, name: item.Name, parent: Canvas)!;
            }
            else
            {
                itemGo = _resourceCacheService.TryGetPrefabObject(PrefabType.UiEmpty, name: item.Name, parent: Canvas)!;
            }
            return itemGo;
        }

        private void ConfigureRectTransform(GameObject itemGo, AbstractMenuItemInstance item, out float itemWidth, out float itemHeight)
        {
            var rect = itemGo.GetComponent<RectTransform>();
            // As we have anchor positions at the center (0.5), we need to move into a certain direction from the center
            // Hint: We need to stick with center, as setting anchor positions at runtime (e.g. left-aligned) causes Unity to crash at a certain amount of changes.
            var menuRect = GetItemMenuRect(item, MenuInstance.DimX, MenuInstance.DimY);
            itemWidth = menuRect.width;
            itemHeight = menuRect.height;

            rect.SetPositionX(menuRect.center.x / PixelRatioX);
            rect.SetWidth(itemWidth / PixelRatioX);
            rect.SetPositionY(menuRect.center.y / PixelRatioY);
            rect.SetHeight(itemHeight / PixelRatioY);
        }

        /// <summary>
        /// An item's box in the menu's virtual pixels, around the menu's center, y up. Without DimX/DimY the item
        /// reaches to the menu's right/bottom edge.
        /// </summary>
        public static Rect GetItemMenuRect(AbstractMenuItemInstance item, int menuDimX, int menuDimY)
        {
            var width = item.DimX > 0 ? item.DimX : (float)menuDimX - item.PosX;
            var height = item.DimY > 0 ? item.DimY : (float)menuDimY - item.PosY;
            var xMin = item.PosX - (float)menuDimX / 2;
            var yMin = (float)menuDimY / 2 - item.PosY - height;
            return new Rect(xMin, yMin, width, height);
        }

        private void AddBackPicIfAny(GameObject itemGo, AbstractMenuItemInstance item, float itemWidth, float itemHeight)
        {
            if (!item.BackPic.NotNullOrEmpty()) return;

            var backPicGo = _resourceCacheService.TryGetPrefabObject(PrefabType.UiTexture, name: item.BackPic, parent: itemGo)!;
            var backPic = TextureService.GetMaterial(item.BackPic);

            if (!item.AlphaMode.IsNullOrEmpty())
            {
                // Gothic's BLEND is plain alpha blending. The premultiplied, alpha-tested transparent mode used before
                // needs a shader variant that builds strip - the G1 menu logo looked different in a build than in the
                // Editor (found on BoroBongo's branch). ADD adds the picture's colors.
                if (item.AlphaMode.EqualsIgnoreCase("ADD"))
                    backPic.ToAdditiveMode();
                else
                    backPic.ToFadeMode();
                var color = backPic.GetColor("_BaseColor");
                var alpha = item.Alpha / 255f;
                backPic.SetColor("_BaseColor", new Color(color.r, color.g, color.b, alpha));
            }

            backPicGo.transform.localPosition = Vector3.zero;
            var backPictRenderer = backPicGo.GetComponentInChildren<MeshRenderer>();
            backPictRenderer.sharedMaterial = backPic;

            // Apply scale and position (move slightly backwards) from normal background to this one.
            backPictRenderer.transform.localScale = new Vector3(itemWidth / PixelRatioX / 10, 1, itemHeight / PixelRatioY / 10);
        }

        /// <summary>
        /// A picture a script puts on a menu item while the menu runs (zCMenuItem::InsertBack), in front of its own
        /// back picture by z (negative is toward the player). Empty texture: none.
        /// </summary>
        protected void SetItemBackPic(GameObject itemGo, string texture, float z)
        {
            if (!_scriptBackPics.TryGetValue(itemGo, out var backPicGo))
            {
                backPicGo = _resourceCacheService.TryGetPrefabObject(PrefabType.UiTexture, name: "ScriptBackPic",
                    parent: itemGo)!;
                _scriptBackPics[itemGo] = backPicGo;
            }

            if (texture.IsNullOrEmpty())
            {
                backPicGo.SetActive(false);
                return;
            }

            if (!_scriptBackPicMaterials.TryGetValue(texture, out var material))
                _scriptBackPicMaterials[texture] = material = TextureService.GetMaterial(texture,
                    MaterialExtension.BlendMode.Fade);
            if (material.mainTexture == null)
                Logger.LogWarningOnce($"Menu.ScriptBackPic.{texture}",
                    $"[Menu] {itemGo.name}: picture {texture} not found (logged once).", LogCat.Ui);

            backPicGo.SetActive(material.mainTexture != null);
            backPicGo.transform.localPosition = new Vector3(0, 0, z);
            var backPicRenderer = backPicGo.GetComponentInChildren<MeshRenderer>();
            backPicRenderer.sharedMaterial = material;
            var size = itemGo.GetComponent<RectTransform>().sizeDelta;
            backPicRenderer.transform.localScale = new Vector3(size.x / 10, 1, size.y / 10);
        }

        private void SetupTextIfAny(GameObject itemGo, AbstractMenuItemInstance item, float itemWidth, float itemHeight)
        {
            var textComp = itemGo.GetComponentInChildren<TMP_Text>();
            if (textComp == null) return;
            SetTextDimensions(textComp, item, itemWidth, itemHeight);
            SetText(textComp, item);
        }

        private void SetupCommentIfAny(GameObject itemGo, AbstractMenuItemInstance item)
        {
            var eventTrigger = itemGo.GetComponent<EventTrigger>();
            if (eventTrigger == null) return;
            var comment = item.GetText(1);
            if (comment.NotNullOrEmpty())
            {
                SetComment(eventTrigger, comment);
            }
        }

        /// <summary>
        /// Item is disabled == grayed out and not interactable
        /// </summary>
        private void ApplyItemState(GameObject itemGo, AbstractMenuItemInstance item)
        {
            var isActive = IsMenuItemActive(item.Name);
            var textComp = itemGo.GetComponentInChildren<TMP_Text>();
            if (textComp == null)
            {
                if (!isActive && _hiddenItems.Add(itemGo))
                    itemGo.SetActive(false);
                else if (isActive && _hiddenItems.Remove(itemGo))
                    itemGo.SetActive(true);
                return;
            }

            if (!isActive && !_disabledItemColors.ContainsKey(itemGo))
            {
                _disabledItemColors[itemGo] = textComp.color;
                textComp.color = Constants.TextDisabledColor;
            }
            else if (isActive && _disabledItemColors.Remove(itemGo, out var enabledColor))
            {
                textComp.color = enabledColor;
            }
            else
            {
                return;
            }

            var button = itemGo.GetComponent<Button>();
            if (button != null)
                button.enabled = isActive;

            var eventTrigger = itemGo.GetComponent<EventTrigger>();
            if (eventTrigger != null)
                eventTrigger.enabled = isActive;
        }

        private void SetTextDimensions(TMP_Text textComp, AbstractMenuItemInstance item,
            float itemWidth, float itemHeight)
        {
            // frameSizeX/Y are text paddings from left-right and/or top/bottom.
            var textWidth = itemWidth - 2 * item.FrameSizeX;
            var textHeight = itemHeight - 2 * item.FrameSizeY;

            if (item.Flags.HasFlag(MenuItemFlag.Centered))
            {
                textComp.alignment = TextAlignmentOptions.Center;
            }

            // By default, we let text overflow. This ensures we won't have it being wrapped if we have text >1px too long.
            if (item.Flags.HasFlag(MenuItemFlag.Multiline))
            {
                textComp.textWrappingMode = TextWrappingModes.Normal;
            }

            // Text shall always be rendered from top to bottom. Otherwise, e.g. MENUITEM_OPT_HEADING will be rendered y-centered.
            // VerticalAlignment setting stored on Prefab isn't being used by Unity. We therefore need to set it now.
            textComp.verticalAlignment = VerticalAlignmentOptions.Top;

            textComp.spriteAsset = FontService.TryGetFont(item.FontName);
            // The 10 px fonts: font_old_10_white(_hi), FONT_10_BOOK (The Chronicles Of Myrtana's wanted posters).
            textComp.fontSize = item.FontName.ToLowerInvariant().Contains("_10_")
                ? _smallFontSize
                : _bigMenuFontSize;

            // Text component needs to align in dimensions with parent rect.
            var textRect = textComp.GetComponent<RectTransform>();

            textRect.SetWidth(textWidth / PixelRatioX);
            textRect.SetHeight(textHeight / PixelRatioY);
        }

        private void SetText(TMP_Text textComp, AbstractMenuItemInstance item)
        {
            var text0 = item.GetText(0);
            
            if (item.MenuItemType == MenuItemType.ChoiceBox)
            {
                // We try to load setting from Ini file.
                var entries = text0.Split("|");
                var defaultIfNoIniExists = (int)item.GetUserFloat(3);
                var entryIndex = ConfigService.Gothic.GetInt(item.OnChgSetOption, defaultIfNoIniExists);
                // We need to ensure that we're not out-of-bounds.
                text0 = entryIndex >= entries.Length ? entries[0] : entries[entryIndex];
            }

            textComp.text = text0;
        }

        private void SetComment(EventTrigger eventTrigger, string comment)
        {
            eventTrigger.triggers.First(i => i.eventID == EventTriggerType.PointerEnter).callback.AddListener(_ => { Comment.text = comment; });
            eventTrigger.triggers.First(i => i.eventID == EventTriggerType.PointerExit).callback.AddListener(_ => { Comment.text = string.Empty; });
        }

        private void SetSliderValues(GameObject go, AbstractMenuItemInstance item)
        {
            var slider = go.GetComponentInChildren<Slider>();

            // e.g., setting of userFloat[0] == 15 --> 16 steps to display on Slider (1...16; both are inclusive).
            // HINT: We shift scale by +1 from 0...15 to 1...16 to properly map it to ini values.
            slider.minValue = 1;
            slider.maxValue = item.GetUserFloat(0) + 1; // Steps
            slider.wholeNumbers = true;

            var stepAmount = 1 / (item.GetUserFloat(0)); // -1 as we use elements from 0...15
            var defaultIfNoIniExists = item.GetUserFloat(3) != 0 ? item.GetUserFloat(3) : 1;
            var currentIniValue = ConfigService.Gothic.GetFloat(item.OnChgSetOption, defaultIfNoIniExists);
            
            // Convert INI value (0...1) to slider value (1...maxValue)
            var sliderValue = Mathf.Round(currentIniValue / stepAmount) + 1; // +1, as minValue == 1, not zero
            slider.value = sliderValue;
            
            // Handle changes
            if (item.IsAppliedOnRelease)
                SetApplyOnRelease(slider, item, stepAmount);
            else
                slider.onValueChanged.AddListener(value => HandleSliderValueChange(item, stepAmount, value));
            
            // Set image for handle bar.
            var handlebarImage = go.GetComponentInChildren<Image>();
            handlebarImage.material = TextureService.GetMaterial(item.GetUserString(0));
        }

        /// <summary>
        /// This function is used as a callback for menu items when they are clicked.
        /// </summary>
        private void HandleMenuItemClick(AbstractMenuItemInstance item)
        {
            for (var i = 0;; i++)
            {
                MenuItemSelectAction action;
                try
                {
                    action = item.GetOnSelAction(i);
                }
                catch (Exception e)
                {
                    break;
                }
        
                if (action == MenuItemSelectAction.Undefined)
                {
                    break;
                }
        
                string actionName = "";
                try
                {
                    actionName = item.GetOnSelActionS(i);
                }
                catch (Exception e)
                {
                    OnMenuItemClicked(action, item.Name, actionName);
                    break;
                }
        
                OnMenuItemClicked(action, item.Name, actionName);
            }
        }

        private void HandleChoiceBoxClick(AbstractMenuItemInstance item, GameObject itemGo)
        {
            var option = item.OnChgSetOption;
            var optionSection = item.OnChgSetOptionSection;

            var options = item.GetText(0).Split("|");
            var textComp = itemGo.GetComponentInChildren<TMP_Text>();
            var currentText = textComp.text;
            var currentIndex = options.IndexOfItem(currentText);
            
            var nextIndex = currentIndex + 1;

            if (currentIndex == -1 || nextIndex >= options.Length)
            {
                ConfigService.Gothic.SetInt(optionSection, option, 0);
                textComp.text = options[0];
            }
            else
            {
                ConfigService.Gothic.SetInt(optionSection, option, currentIndex+1);
                textComp.text = options[currentIndex+1];
            }
        }

        private void HandleSliderValueChange(AbstractMenuItemInstance item, float stepAmount, float value)
        {
            ConfigService.Gothic.SetFloat(item.OnChgSetOptionSection, item.OnChgSetOption,
                GetSliderIniValue(stepAmount, value));
        }

        private static float GetSliderIniValue(float stepAmount, float value)
        {
            var iniValue = stepAmount * (value - 1); // -1 as we need to normalize back to 0...1
            return (float)Math.Round(iniValue, 9);
        }

        /// <summary>
        /// The slider moves while dragging, its value is saved on release (pointer up). The EventTrigger sits on the
        /// Slider itself: it handles the pointer, a trigger on a parent wouldn't get the release.
        /// </summary>
        private void SetApplyOnRelease(Slider slider, AbstractMenuItemInstance item, float stepAmount)
        {
            slider.onValueChanged.AddListener(value =>
                _pendingSliderValues[item] = GetSliderIniValue(stepAmount, value));

            var eventTrigger = slider.GetComponent<EventTrigger>();
            if (eventTrigger == null)
                eventTrigger = slider.gameObject.AddComponent<EventTrigger>();

            var pointerUp = new EventTrigger.Entry { eventID = EventTriggerType.PointerUp };
            pointerUp.callback.AddListener(_ => ApplyPendingSliderValue(item));
            eventTrigger.triggers.Add(pointerUp);
        }

        private void ApplyPendingSliderValue(AbstractMenuItemInstance item)
        {
            if (!_pendingSliderValues.Remove(item, out var iniValue))
                return;

            ConfigService.Gothic.SetFloat(item.OnChgSetOptionSection, item.OnChgSetOption, iniValue);
        }

        /// <summary>
        /// A menu closed while a slider is still held: keep what the player set.
        /// </summary>
        private void OnDisable()
        {
            foreach (var item in _pendingSliderValues.Keys.ToList())
                ApplyPendingSliderValue(item);
        }
        
        private void OnMenuItemClicked(MenuItemSelectAction action, string itemName, string commandName)
        {
            switch (action)
            {
                case MenuItemSelectAction.Undefined:
                    Undefined(itemName, commandName);
                    break;
                case MenuItemSelectAction.Back:
                    Back(itemName, commandName);
                    break;
                case MenuItemSelectAction.StartMenu:
                    StartMenu(itemName, commandName);
                    break;
                case MenuItemSelectAction.StartItem:
                    StartItem(itemName, commandName);
                    break;
                case MenuItemSelectAction.Close:
                    Close(itemName, commandName);
                    break;
                case MenuItemSelectAction.ConsoleCommand:
                    ConsoleCommand(itemName, commandName);
                    break;
                case MenuItemSelectAction.PlaySound:
                    PlaySound(itemName, commandName);
                    break;
                case MenuItemSelectAction.ExecuteCommand:
                    ExecuteCommand(itemName, commandName);
                    break;
                default:
                    Logger.LogError($"Unknown command {commandName}({action})", LogCat.Ui);
                    break;
            }
        }
    }
}
