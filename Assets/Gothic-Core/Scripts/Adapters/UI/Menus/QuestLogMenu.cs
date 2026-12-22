using System;
using System.Collections.Generic;
using System.Linq;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Model.UI.Menu;
using Gothic.Core.Model.UI.MenuItem;
using Gothic.Core.Models.Caches;
using Gothic.Core.Models.UI;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.UI;
using Gothic.Core.Services.World;
using Gothic.Core.Services;
using MyBox;
using Reflex.Attributes;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using ZenKit;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Adapters.UI.Menus
{
    /// <summary>
    /// The quest log contains of three major areas:
    /// 1. Left area with clickable elements for e.g. ActiveMissions.
    /// 2. List area where the clickable topics for e.g. ActiveMissions are visible.
    /// 3. Once a list item is clicked on the right, the whole UI changes and shows the topic texts alone.
    ///
    /// |-----------------|----------|            |----------------------------|
    /// | Active Missions | Mission1 |            |  Detail description        |
    /// |-----------------| Mission2 | --click--> |  with all log              |
    /// |                 | ...      |            |  ------------------------  |
    /// |                 |          |            |  entries below each other  |
    /// |-----------------|----------|            |----------------------------|
    ///
    ///
    /// A mod's scripts may fill pages of their own (ScriptLogPageService: The Chronicles Of Myrtana's bestiary and
    /// wanted posters). Their list works like the missions' lists, an opened entry shows the mod's viewer items with
    /// the texts and pictures its scripts set. Docs/script-log-pages.md
    ///
    /// Hint: We need to stick with center for UI elements as setting anchor positions (min=v2(0.5,0.5), max=v2(0.5,0.5))
    ///       Because setting the anchors at runtime (e.g. left-aligned) causes Unity to crash at a certain amount of changes.
    ///       Unfortunately this causes a lot of calculations within this class. But now you know at least. :-)
    /// </summary>
    public class QuestLogMenu : AbstractMenu
    {
        // Create 22 buttons as list elements for all lists
        // TODO - Gothic handled it via FontSize. But for now, we can go with a fixed amount.
        private const int _visibleListItemAmount = 22;
        private const int _listItemHeight = 17;
        private const int _arrowMargin = 12;

        private const string _instanceNameActiveMissions = "MENU_ITEM_LIST_MISSIONS_ACT";
        private const string _instanceNameFailedMissions = "MENU_ITEM_LIST_MISSIONS_FAILED";
        private const string _instanceNameSuccessMissions = "MENU_ITEM_LIST_MISSIONS_OLD";
        private const string _instanceNameLog = "MENU_ITEM_LIST_LOG";
        private const string _instanceContentViewer = "MENU_ITEM_CONTENT_VIEWER";
        private const string _instanceDay = "MENU_ITEM_DAY";
        private const string _instanceTime = "MENU_ITEM_TIME";

        // It's easier to loop through or check .Contains() later. The lists of script pages are added in Setup().
        private readonly List<string> _listItemInstanceNames = new()
        {
            _instanceNameActiveMissions,
            _instanceNameFailedMissions,
            _instanceNameSuccessMissions,
            _instanceNameLog
        };

        // Sub-elements which need to be disabled initially.
        private static readonly string[] _initiallyDisabledMenuItems =
        {
            _instanceNameActiveMissions, _instanceNameFailedMissions, _instanceNameSuccessMissions,
            _instanceNameLog, _instanceContentViewer
        };

        // Script symbol only The Chronicles Of Myrtana 2.0 (Gothic 2 mod) has (its KM lib). TODO: replace by the KM lib
        // emulation's own check once it exists.
        private const string _chroniclesMarkerSymbol = "KMLIB_INITIALIZEGAMESTART";

        // The items of the original MENU_LOG. The Chronicles Of Myrtana 2.0 adds more (a bestiary and a bounty log):
        // they are hidden until their script page uses them (ScriptLogPageService). Other mods' items stay visible.
        private static readonly string[] _originalMenuItems =
        {
            "MENU_ITEM_SEL_MISSIONS_ACT", "MENU_ITEM_SEL_MISSIONS_OLD", "MENU_ITEM_SEL_MISSIONS_FAILED",
            "MENU_ITEM_SEL_LOG", "MENU_ITEM_DAY_TITLE", "MENU_ITEM_TIME_TITLE", _instanceDay, _instanceTime,
            _instanceNameActiveMissions, _instanceNameFailedMissions, _instanceNameSuccessMissions, _instanceNameLog,
            _instanceContentViewer
        };

        private Dictionary<string, ListItemContainer> _listMenuCache = new();
        private ListItemContainer _activeListMenu;

        // The lists of script pages this log has all items of, with their button. The pages themselves are looked up
        // again each time: every game start brings new scripts, and with them new page objects.
        private readonly Dictionary<string, string> _pageLists = new();
        private bool _isHidingModItems;
        // The page entry shown instead of the log (null: none), and its back/previous/next arrows per page list.
        private string _openPageList;
        private int _openPageEntry;
        private readonly Dictionary<string, GameObject[]> _pageStepButtons = new();


        [Inject] private readonly GameTimeService _gameTimeService;
        [Inject] private readonly StoryService _storyService;
        [Inject] private readonly ResourceCacheService _resourceCacheService;
        [Inject] private readonly SaveGameService _saveGameService;
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly ScriptLogPageService _pageService;


        private class ListItemContainer
        {
            public string InstanceName;
            public AbstractMenuItemInstance Instance;
            public List<SaveLogTopic> LogTopics;
            // Set for a script page's list, its entries instead of LogTopics.
            public ScriptLogPage Page;
            public bool IsPageList;
            public GameObject RootGo;
            public GameObject[] ItemGOs;
            public int CurrentListScrollValue; // When we use arrows to move up and down, we store where we are.
            public GameObject ArrowUpGo;
            public GameObject ArrowDownGo;
        }

        private void Awake()
        {
            InitializeMenu(new MenuInstanceAdapter("MENU_LOG", null));
        }

        /// <summary>
        /// When opening the Log for the first time:
        /// 1. Load Daedalus information for menus (UI dimensions, labels, ...)
        /// 3. Use this data to create GameObjects dynamically based on Template elements (button, text, ...)
        /// 3. For lists (e.g. active missions), create the list items and arrows (do not them fill yet)
        /// </summary>
        public override void InitializeMenu(AbstractMenuInstance menuInstance)
        {
            base.InitializeMenu(menuInstance);

            Setup();
            UpdateDayAndTime(_gameTimeService.GetCurrentDateTime());
            GlobalEventDispatcher.GameTimeMinuteChangeCallback.AddListener(UpdateDayAndTime);
        }

        /// <summary>
        /// In VR, the log is shown next to the main menu and gets enabled with it, SetVisible() isn't called.
        /// Refill the lists on every opening, otherwise they show the topics of the game loaded before (and miss new
        /// entries) until a list is clicked. The selected list stays open, an opened topic goes back to its list.
        /// </summary>
        private void OnEnable()
        {
            // Lists not created yet (Awake), or no game running (main menu right after the start).
            if (_listMenuCache.Count == 0 || _saveGameService.Save == null)
                return;

            if (MenuItemCache[_instanceContentViewer].go.activeSelf)
                OnContentViewerBackClick();
            if (_openPageList != null)
                OnPageBackClick();

            var activeList = _activeListMenu;
            ResetView();
            FillLists();
            if (activeList != null)
                ShowList(activeList);
        }

        private void UpdateDayAndTime(DateTime time)
        {
            MenuItemCache[_instanceDay].go.GetComponent<TMP_Text>().SetText(time.Day.ToString());
            MenuItemCache[_instanceTime].go.GetComponent<TMP_Text>().SetText(time.TimeOfDay.ToString(@"hh\:mm"));
        }

        protected override bool IsMenuItemActive(string menuItemName)
        {
            return !_initiallyDisabledMenuItems.Contains(menuItemName);
        }

        /// <summary>
        /// Each time we open the log:
        /// 1. Reset visibility for sub-menus (e.g. if FailedMissions was open last time, we disable it now)
        /// 2. Set current date time (left menu element)
        /// 3. Fill all the mission/note list elements with texts (e.g. all SuccessMissions will get their topic titles)
        /// </summary>
        public override void SetVisible()
        {
            base.SetVisible();
            
            ResetView();
            FillLists();
        }

        private void Setup()
        {
            // Open Gothic also hides it in its screen init
            MenuItemCache[_instanceContentViewer].go.SetActive(false);

            FindScriptPages();
            _isHidingModItems = IsChroniclesMod() || _pageLists.Count > 0;
            if (_isHidingModItems)
            {
                foreach (var menuItem in MenuItemCache.Where(i => !_originalMenuItems.Contains(i.Key)))
                    menuItem.Value.go.SetActive(false);
                Logger.Log($"[QuestLog] Mod log items hidden until their script page shows them: " +
                           $"{string.Join(", ", MenuItemCache.Keys.Where(k => !_originalMenuItems.Contains(k)))}",
                    LogCat.Ui);
            }

            CreateLists();
            CreateContentViewer();
            CreatePageViewers();
        }

        /// <summary>
        /// The script pages whose menu items are all in this log (another mod version could lack some).
        /// </summary>
        private void FindScriptPages()
        {
            foreach (var page in _pageService.Pages)
            {
                var missing = GetPageItems(page).Where(i => !MenuItemCache.ContainsKey(i)).ToList();
                if (missing.Count > 0)
                {
                    Logger.LogWarning($"[QuestLog] Page {page.Id}: menu items missing in MENU_LOG: " +
                                      $"{string.Join(", ", missing)} - not shown.", LogCat.Ui);
                    continue;
                }
                _pageLists[page.ListItem] = page.SelectItem;
                _listItemInstanceNames.Add(page.ListItem);
                Logger.Log($"[QuestLog] Page {page.Id} ({page.ListItem}) shown from the mod's scripts.", LogCat.Ui);
            }
        }

        private static IEnumerable<string> GetPageItems(ScriptLogPage page)
        {
            return new[] { page.SelectItem, page.ListItem, page.PreviousItem, page.NextItem }
                .Concat(page.ViewerItems).Concat(page.ListExtraItems);
        }

        private bool IsChroniclesMod()
        {
            return _gameStateService.GothicVm?.GetSymbolByName(_chroniclesMarkerSymbol) != null;
        }

        private void CreateLists()
        {
            foreach (var entryName in _listItemInstanceNames)
            {
                var listEntry = MenuItemCache[entryName];
                var container = new ListItemContainer()
                {
                    InstanceName = entryName,
                    Instance = listEntry.item,
                    RootGo = listEntry.go,
                    ItemGOs = new GameObject[_visibleListItemAmount],
                    IsPageList = _pageLists.ContainsKey(entryName)
                };

                var halfMainWidth = (float)listEntry.item.DimX / PixelRatioX / 2;
                var halfMainHeight = (float)listEntry.item.DimY / PixelRatioY / 2;

                // Create Item GameObjects (22x)
                for (var i = 0; i < _visibleListItemAmount; i++)
                {
                    var itemGo = _resourceCacheService.TryGetPrefabObject(PrefabType.UiButton, name: $"{i}", parent: listEntry.go)!;
                    container.ItemGOs[i] = itemGo;

                    var rect = itemGo.GetComponentInChildren<RectTransform>();
                    var halfItemHeight = (float)_listItemHeight / 2;
                    rect.SetPositionY((halfMainHeight - (i * _listItemHeight) - halfItemHeight));
                    rect.SetHeight(_listItemHeight);
                    rect.SetWidth(listEntry.item.DimX / PixelRatioX);

                    var textRect = itemGo.GetComponentInChildren<TMP_Text>().GetComponent<RectTransform>();
                    textRect.SetWidth((listEntry.item.DimX / PixelRatioX) - _arrowMargin);
                    textRect.SetHeight(_listItemHeight);

                    var button = itemGo.GetComponentInChildren<Button>();

                    var clickIndex = i; // Fixing "Closing over the loop variable" feature. ;-)
                    button.onClick.AddListener(() =>
                    {
                        OnListItemClicked(clickIndex);
                    });
                }

                // Create arrow buttons
                {
                    // UP
                    {
                        var go = _resourceCacheService.TryGetPrefabObject(PrefabType.UiButtonTextured, name: "ARROW_UP", parent: listEntry.go)!;
                        var rect = go.GetComponentInChildren<RectTransform>();
                        var rend = go.GetComponentInChildren<MeshRenderer>();
                        var button = go.GetComponentInChildren<Button>();

                        go.transform.localScale = new Vector3(2, 2, 1);
                        container.ArrowUpGo = go;
                        rend.sharedMaterial = TextureService.ArrowUpMaterial;
                        button.onClick.AddListener(OnArrowUpClick);

                        rect.SetWidth(rend.sharedMaterial.mainTexture.width);
                        rect.SetHeight(rend.sharedMaterial.mainTexture.height);
                        rect.SetPositionX(halfMainWidth - _arrowMargin);
                        rect.SetPositionY(halfMainHeight - _arrowMargin);
                        SetLocalZ(rect, -0.03f);
                    }

                    // DOWN
                    {
                        var go = _resourceCacheService.TryGetPrefabObject(PrefabType.UiButtonTextured, name: "ARROW_DOWN", parent: listEntry.go)!;
                        var rect = go.GetComponentInChildren<RectTransform>();
                        var rend = go.GetComponentInChildren<MeshRenderer>();
                        var button = go.GetComponentInChildren<Button>();

                        go.transform.localScale = new Vector3(2, 2, 1);
                        container.ArrowDownGo = go;
                        rend.sharedMaterial = TextureService.ArrowDownMaterial;
                        button.onClick.AddListener(OnArrowDownClick);

                        rect.SetWidth(rend.sharedMaterial.mainTexture.width);
                        rect.SetHeight(rend.sharedMaterial.mainTexture.height);
                        rect.SetPositionX(halfMainWidth - _arrowMargin);
                        rect.SetPositionY(-halfMainHeight + _arrowMargin);
                        SetLocalZ(rect, -0.03f);
                    }
                }

                _listMenuCache[entryName] = container;
            }
        }

        private void CreateContentViewer()
        {
            var contentViewer = MenuItemCache[_instanceContentViewer];
            var textComp = contentViewer.go.GetComponentInChildren<TMP_Text>();
            var textRect = textComp.GetComponent<RectTransform>();
            var halfTextWidth = textRect.sizeDelta.x / 2;
            var halfTextHeight = textRect.sizeDelta.y / 2;

            textComp.overflowMode = TextOverflowModes.Page;
            textComp.pageToDisplay = 0;

            // UP - right side, above content
            {
                var go = _resourceCacheService.TryGetPrefabObject(PrefabType.UiButtonTextured, name: "ARROW_UP", parent: contentViewer.go)!;
                var rect = go.GetComponentInChildren<RectTransform>();
                var rend = go.GetComponentInChildren<MeshRenderer>();
                var button = go.GetComponentInChildren<Button>();

                go.transform.localScale = new Vector3(2, 2, 1);
                rend.sharedMaterial = TextureService.ArrowUpMaterial;
                button.onClick.AddListener(OnContentViewerArrowUpClick);

                rect.SetWidth(rend.sharedMaterial.mainTexture.width);
                rect.SetHeight(rend.sharedMaterial.mainTexture.height);
                rect.SetPositionX(halfTextWidth + rend.sharedMaterial.mainTexture.width);
                rect.SetPositionY(halfTextHeight + rend.sharedMaterial.mainTexture.height);
                SetLocalZ(rect, -0.03f);
            }

            // DOWN - right side, below content
            {
                var go = _resourceCacheService.TryGetPrefabObject(PrefabType.UiButtonTextured, name: "ARROW_DOWN", parent: contentViewer.go)!;
                var rect = go.GetComponentInChildren<RectTransform>();
                var rend = go.GetComponentInChildren<MeshRenderer>();
                var button = go.GetComponentInChildren<Button>();

                go.transform.localScale = new Vector3(2, 2, 1);
                rend.sharedMaterial = TextureService.ArrowDownMaterial;
                button.onClick.AddListener(OnContentViewerArrowDownClick);

                rect.SetWidth(rend.sharedMaterial.mainTexture.width);
                rect.SetHeight(rend.sharedMaterial.mainTexture.height);
                rect.SetPositionX(halfTextWidth + rend.sharedMaterial.mainTexture.width);
                rect.SetPositionY(-halfTextHeight - rend.sharedMaterial.mainTexture.height);
                SetLocalZ(rect, -0.03f);
            }

            // BACK - bottom-left corner, same Y as ARROW_DOWN
            {
                var go = _resourceCacheService.TryGetPrefabObject(PrefabType.UiButtonTextured, name: "ARROW_BACK", parent: contentViewer.go)!;
                var rect = go.GetComponentInChildren<RectTransform>();
                var rend = go.GetComponentInChildren<MeshRenderer>();
                var button = go.GetComponentInChildren<Button>();

                go.transform.localScale = new Vector3(2, 2, 1);
                rend.sharedMaterial = TextureService.ArrowLeftMaterial;
                button.onClick.AddListener(OnContentViewerBackClick);

                var arrowW = rend.sharedMaterial.mainTexture.width * go.transform.localScale.x;
                rect.SetWidth(rend.sharedMaterial.mainTexture.width);
                rect.SetHeight(rend.sharedMaterial.mainTexture.height);
                rect.SetPositionX(-halfTextWidth + arrowW);
                rect.SetPositionY(-halfTextHeight - rend.sharedMaterial.mainTexture.height);
                SetLocalZ(rect, -0.03f);
            }
        }

        /// <summary>
        /// Alter visibility: Deactivate ContentViewer and reactivate normal menu + currently active sub-menu (list)
        /// </summary>
        private void OnContentViewerBackClick()
        {
            var contentViewer = MenuItemCache[_instanceContentViewer];
            contentViewer.go.SetActive(false);

            ShowLog();
        }

        /// <summary>
        /// The log again after a topic or page entry was shown, with the list that was open.
        /// </summary>
        private void ShowLog()
        {
            Background.SetActive(true);

            foreach (var menuItem in MenuItemCache)
            {
                if (_initiallyDisabledMenuItems.Contains(menuItem.Key) ||
                    (_isHidingModItems && !_originalMenuItems.Contains(menuItem.Key)))
                {
                    continue;
                }

                menuItem.Value.go.SetActive(true);
            }

            UpdatePageButtons();
            if (_activeListMenu != null)
                ShowList(_activeListMenu);
        }

        /// <summary>
        /// A list with what belongs to it (a page's count of completed wanted posters).
        /// </summary>
        private void ShowList(ListItemContainer list)
        {
            list.RootGo.SetActive(true);
            if (list.Page == null)
                return;
            foreach (var item in list.Page.ListExtraItems)
            {
                var go = MenuItemCache[item].go;
                go.SetActive(true);
                ShowScriptText(item, go);
            }
        }

        /// <summary>
        /// A page's button shows once the scripts unlocked it, like Gothic's IT_DISABLED flag they clear.
        /// </summary>
        private void UpdatePageButtons()
        {
            foreach (var (list, button) in _pageLists)
                MenuItemCache[button].go.SetActive(_pageService.GetPageByList(list) is { IsUnlocked: true });
        }

        private void OnContentViewerArrowUpClick()
        {
            var contentViewer = MenuItemCache[_instanceContentViewer];

            contentViewer.go.GetComponentInChildren<TMP_Text>().pageToDisplay -= 1;
        }

        private void OnContentViewerArrowDownClick()
        {
            var contentViewer = MenuItemCache[_instanceContentViewer];

            contentViewer.go.GetComponentInChildren<TMP_Text>().pageToDisplay += 1;
        }

        private void ResetView()
        {
            foreach (var list in _listMenuCache.Values)
            {
                list.CurrentListScrollValue = 0;
                list.ItemGOs.ForEach(i => i.SetActive(false));
            }

            // Reset visibility for List menus
            foreach (var list in _listMenuCache.Values)
            {
                list.RootGo.SetActive(false);
                list.ArrowUpGo.SetActive(false);
                list.ArrowDownGo.SetActive(false);
                foreach (var item in list.Page?.ListExtraItems ?? Array.Empty<string>())
                    MenuItemCache[item].go.SetActive(false);
            }
        }

        private void FillLists()
        {
            _listMenuCache[_instanceNameActiveMissions].LogTopics = _storyService.GetLogTopics(SaveTopicSection.Missions, SaveTopicStatus.Running);
            _listMenuCache[_instanceNameSuccessMissions].LogTopics = _storyService.GetLogTopics(SaveTopicSection.Missions, SaveTopicStatus.Success);
            _listMenuCache[_instanceNameFailedMissions].LogTopics = _storyService.GetLogTopics(SaveTopicSection.Missions, SaveTopicStatus.Failure);
            _listMenuCache[_instanceNameLog].LogTopics = _storyService.GetLogTopics(SaveTopicSection.Notes, SaveTopicStatus.Free);

            if (_pageLists.Count > 0)
            {
                _pageService.Refresh();
                foreach (var list in _listMenuCache.Values.Where(l => l.IsPageList))
                    list.Page = _pageService.GetPageByList(list.InstanceName);
                UpdatePageButtons();
            }

            foreach (var list in _listMenuCache.Values)
            {
                FillList(list);
            }
        }

        private void FillList(ListItemContainer list)
        {
            var count = GetEntryCount(list);
            for (var i = 0; i < Math.Min(_visibleListItemAmount, count); i++)
            {
                var logItemOffset = i + list.CurrentListScrollValue;
                list.ItemGOs[i].SetActive(true);
                list.ItemGOs[i].GetComponentInChildren<TMP_Text>().text = list.IsPageList
                    ? list.Page.Entries[logItemOffset].Title
                    : list.LogTopics[logItemOffset].Description;
            }

            list.ArrowUpGo.SetActive(list.CurrentListScrollValue > 0);
            list.ArrowDownGo.SetActive(count - _visibleListItemAmount - list.CurrentListScrollValue > 0);
        }

        private static int GetEntryCount(ListItemContainer list)
        {
            return list.IsPageList ? list.Page?.Entries.Count ?? 0 : list.LogTopics.Count;
        }

        private void OnMenuItemClicked(MenuItemSelectAction action, string itemName, string commandName)
        {
            switch (action)
            {
                case MenuItemSelectAction.ExecuteCommand:
                    ExecuteCommand(itemName, commandName);
                    break;
                default:
                    Logger.LogError($"Unknown command {commandName}({action})", LogCat.Ui);
                    break;
            }
        }

        private void OnListItemClicked(int index)
        {
            var realIndex = index + _activeListMenu.CurrentListScrollValue;
            if (_activeListMenu.IsPageList)
            {
                OpenPageEntry(_activeListMenu.InstanceName, realIndex);
                return;
            }

            var text = _activeListMenu.LogTopics[realIndex].Entries.DefaultIfEmpty(string.Empty)
                .Aggregate((i, j) => i + "\n---\n" + j);

            // Disable everything...
            foreach (var menuItem in MenuItemCache.Values)
            {
                UIEventsService.SetDefaultFontsForChildren(menuItem.go);
                menuItem.go.SetActive(false);
            }

            // ...including background
            Background.SetActive(false);

            var contentViewer = MenuItemCache[_instanceContentViewer].go;
            var tmpText = contentViewer.GetComponentInChildren<TMP_Text>();
            tmpText.text = text;
            contentViewer.SetActive(true);
            tmpText.ForceMeshUpdate(ignoreActiveState: true);
            foreach (var subMesh in tmpText.GetComponentsInChildren<TMP_SubMeshUI>())
                SetLocalZ(subMesh.rectTransform, -0.02f);
        }

        /// <summary>
        /// For each page: back to the log (bottom left, like the topic viewer) and the previous/next entry, on the
        /// mod's own arrow pictures (its NAV items, Gothic switches entries with the strafe keys). Children of the
        /// page's background item, which covers the whole log.
        /// </summary>
        private void CreatePageViewers()
        {
            foreach (var list in _pageLists.Keys)
            {
                var page = _pageService.GetPageByList(list);
                var background = MenuItemCache[page.ViewerItems[0]].go;
                var backgroundRect = background.GetComponent<RectTransform>();
                var halfSize = backgroundRect.sizeDelta / 2;

                var back = CreatePageButton("ARROW_BACK", TextureService.ArrowLeftMaterial, background,
                    OnPageBackClick);
                var backMaterial = TextureService.ArrowLeftMaterial;
                var backRect = back.GetComponentInChildren<RectTransform>();
                back.transform.localScale = new Vector3(2, 2, 1);
                backRect.SetWidth(backMaterial.mainTexture.width);
                backRect.SetHeight(backMaterial.mainTexture.height);
                backRect.SetPositionX(-halfSize.x + backMaterial.mainTexture.width * 4);
                backRect.SetPositionY(-halfSize.y + backMaterial.mainTexture.height * 4);

                _pageStepButtons[list] = new[]
                {
                    CreatePageStepButton(page.PreviousItem, background, -1),
                    CreatePageStepButton(page.NextItem, background, 1)
                };
            }
        }

        private GameObject CreatePageStepButton(string navItem, GameObject background, int step)
        {
            var (item, go) = MenuItemCache[navItem];
            var material = item.BackPic.IsNullOrEmpty()
                ? null
                : TextureService.GetMaterial(item.BackPic, MaterialExtension.BlendMode.Fade);
            if (material?.mainTexture == null)
                material = TextureService.ArrowLeftMaterial;

            // The picture as large as the mod's item (the plane is 10 units wide, see AbstractMenu's back pictures).
            var button = CreatePageButton(navItem, material, background, () => OnPageStepClick(step));
            var rect = button.GetComponentInChildren<RectTransform>();
            var navRect = go.GetComponent<RectTransform>();
            rect.sizeDelta = navRect.sizeDelta;
            rect.anchoredPosition = navRect.anchoredPosition - background.GetComponent<RectTransform>().anchoredPosition;
            button.GetComponentInChildren<MeshRenderer>().transform.localScale =
                new Vector3(navRect.sizeDelta.x / 10, 1, navRect.sizeDelta.y / 10);
            SetLocalZ(rect, -0.03f);
            return button;
        }

        private GameObject CreatePageButton(string buttonName, UnityEngine.Material material, GameObject parent,
            UnityAction onClick)
        {
            var go = _resourceCacheService.TryGetPrefabObject(PrefabType.UiButtonTextured, name: buttonName,
                parent: parent)!;
            go.GetComponentInChildren<MeshRenderer>().sharedMaterial = material;
            go.GetComponentInChildren<Button>().onClick.AddListener(onClick);
            SetLocalZ(go.GetComponentInChildren<RectTransform>(), -0.03f);
            return go;
        }

        /// <summary>
        /// The scripts show the entry (BESTIARY_UPDATESELECTEDITEM), the log makes room for the mod's viewer items.
        /// </summary>
        private void OpenPageEntry(string list, int index)
        {
            var page = _pageService.GetPageByList(list);
            if (page == null || index < 0 || index >= page.Entries.Count)
                return;

            _openPageList = list;
            _openPageEntry = index;
            _pageService.Select(page, index);

            foreach (var menuItem in MenuItemCache.Values)
            {
                UIEventsService.SetDefaultFontsForChildren(menuItem.go);
                menuItem.go.SetActive(false);
            }
            Background.SetActive(false);

            for (var i = 0; i < page.ViewerItems.Length; i++)
            {
                var name = page.ViewerItems[i];
                var go = MenuItemCache[name].go;
                go.SetActive(true);
                ShowScriptText(name, go);
                var texture = _pageService.GetTexture(name);
                // The background stays behind, the pictures on it come to the front.
                if (texture != null)
                    SetItemBackPic(go, texture, i == 0 ? 0f : -0.01f);
            }

            foreach (var button in _pageStepButtons[list])
                button.SetActive(page.Entries.Count > 1);
            Logger.LogEditor($"[QuestLog] {page.Id} entry {index}: {page.Entries[index].Title}", LogCat.Ui);
        }

        /// <summary>
        /// The text the scripts set on a menu item, if they set one.
        /// </summary>
        private void ShowScriptText(string itemName, GameObject go)
        {
            var text = _pageService.GetText(itemName);
            var tmpText = go.GetComponentInChildren<TMP_Text>();
            if (text == null || tmpText == null)
                return;

            tmpText.text = text;
            tmpText.ForceMeshUpdate(ignoreActiveState: true);
            foreach (var subMesh in tmpText.GetComponentsInChildren<TMP_SubMeshUI>())
                SetLocalZ(subMesh.rectTransform, -0.02f);
        }

        /// <summary>
        /// Like the mod: past the last entry comes the first.
        /// </summary>
        private void OnPageStepClick(int step)
        {
            var page = _openPageList == null ? null : _pageService.GetPageByList(_openPageList);
            if (page == null || page.Entries.Count == 0)
                return;
            OpenPageEntry(_openPageList, (_openPageEntry + step + page.Entries.Count) % page.Entries.Count);
        }

        private void OnPageBackClick()
        {
            var page = _openPageList == null ? null : _pageService.GetPageByList(_openPageList);
            foreach (var item in page?.ViewerItems ?? Array.Empty<string>())
                MenuItemCache[item].go.SetActive(false);
            _openPageList = null;

            ShowLog();
        }

        private void OnArrowUpClick()
        {
            --_activeListMenu.CurrentListScrollValue;

            FillList(_activeListMenu);
        }

        public void OnArrowDownClick()
        {
            Logger.LogEditor($"OnArrowDownClick()", LogCat.Ui);
            ++_activeListMenu.CurrentListScrollValue;

            FillList(_activeListMenu);
        }

        protected override void Undefined(string itemName, string commandName)
        {
            throw new NotImplementedException();
        }

        protected override void StartMenu(string itemName, string commandName)
        {
            throw new NotImplementedException();
        }

        protected override void StartItem(string itemName, string commandName)
        {
            throw new NotImplementedException();
        }

        protected override void Close(string itemName, string commandName)
        {
            throw new NotImplementedException();
        }

        protected override void ConsoleCommand(string itemName, string commandName)
        {
            throw new NotImplementedException();
        }

        protected override void PlaySound(string itemName, string commandName)
        {
            throw new NotImplementedException();
        }

        protected override void ExecuteCommand(string itemName, string commandName)
        {
            ResetView();
            FillLists();

            var split = commandName.Split(' ');

            // Some commands are named like "EFFECTS MENU_ITEM_XYZ". We remove the unnecessary prefix (e.g. EFFECT).
            var menuItemName = split.Last();

            var itemCache = MenuItemCache[menuItemName];
            itemCache.go.SetActive(true);

            // If the Command==ListMenu, then we set it as currently active.
            if (_listMenuCache.TryGetValue(menuItemName, out _activeListMenu))
                ShowList(_activeListMenu);
        }

        private static void SetLocalZ(RectTransform rect, float z)
        {
            var pos = rect.localPosition;
            pos.z = z;
            rect.localPosition = pos;
        }
    }
}
