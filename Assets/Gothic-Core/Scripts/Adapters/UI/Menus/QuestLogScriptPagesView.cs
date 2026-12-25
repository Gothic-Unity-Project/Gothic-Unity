using System;
using System.Collections.Generic;
using System.Linq;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Model.UI.MenuItem;
using Gothic.Core.Models.Caches;
using Gothic.Core.Models.UI;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Meshes;
using Gothic.Core.Services.UI;
using MyBox;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Adapters.UI.Menus
{
    /// <summary>
    /// The quest log's pages a mod's scripts fill (ScriptLogPageService: The Chronicles Of Myrtana's bestiary and
    /// wanted posters): their buttons, the count of a list, and an opened entry - the mod's viewer items with the
    /// texts and pictures its scripts set, back to the log and previous/next entry. Their lists are the log's own
    /// lists (QuestLogMenu). Owned by QuestLogMenu, one per log. Docs/script-log-pages.md
    /// </summary>
    public sealed class QuestLogScriptPagesView
    {
        private readonly Dictionary<string, (AbstractMenuItemInstance item, GameObject go)> _menuItems;
        private readonly GameObject _background;
        private readonly ScriptLogPageService _pageService;
        private readonly ResourceCacheService _resourceCacheService;
        private readonly TextureService _textureService;
        private readonly UIEventsService _uiEventsService;
        private readonly Action<GameObject, string, float> _setItemBackPic;
        private readonly Action _showLog;

        // The lists of script pages this log has all items of, with their button. The pages themselves are looked up
        // again each time: every game start brings new scripts, and with them new page objects.
        private readonly Dictionary<string, string> _pageLists = new();
        // The page entry shown instead of the log (null: none), and its back/previous/next arrows per page list.
        private string _openPageList;
        private int _openPageEntry;
        private readonly Dictionary<string, GameObject[]> _pageStepButtons = new();

        /// <param name="menuItems">The log's menu items by name (AbstractMenu.MenuItemCache).</param>
        /// <param name="setItemBackPic">AbstractMenu.SetItemBackPic: a picture the scripts put on an item.</param>
        /// <param name="showLog">Back to the log with the list that was open.</param>
        public QuestLogScriptPagesView(Dictionary<string, (AbstractMenuItemInstance item, GameObject go)> menuItems,
            GameObject background, ScriptLogPageService pageService, ResourceCacheService resourceCacheService,
            TextureService textureService, UIEventsService uiEventsService,
            Action<GameObject, string, float> setItemBackPic, Action showLog)
        {
            _menuItems = menuItems;
            _background = background;
            _pageService = pageService;
            _resourceCacheService = resourceCacheService;
            _textureService = textureService;
            _uiEventsService = uiEventsService;
            _setItemBackPic = setItemBackPic;
            _showLog = showLog;
        }

        public bool HasPages => _pageLists.Count > 0;

        public bool IsEntryOpen => _openPageList != null;

        /// <summary>
        /// The list items of the pages the log shows (FindPages).
        /// </summary>
        public IEnumerable<string> ListItems => _pageLists.Keys;

        public bool IsPageList(string listItem)
        {
            return _pageLists.ContainsKey(listItem);
        }

        /// <summary>
        /// The script pages whose menu items are all in this log (another mod version could lack some).
        /// </summary>
        public void FindPages()
        {
            foreach (var page in _pageService.Pages)
            {
                var missing = GetPageItems(page).Where(i => !_menuItems.ContainsKey(i)).ToList();
                if (missing.Count > 0)
                {
                    Logger.LogWarning($"[QuestLog] Page {page.Id}: menu items missing in MENU_LOG: " +
                                      $"{string.Join(", ", missing)} - not shown.", LogCat.Ui);
                    continue;
                }
                _pageLists[page.ListItem] = page.SelectItem;
                Logger.Log($"[QuestLog] Page {page.Id} ({page.ListItem}) shown from the mod's scripts.", LogCat.Ui);
            }
        }

        private static IEnumerable<string> GetPageItems(ScriptLogPage page)
        {
            return new[] { page.SelectItem, page.ListItem, page.PreviousItem, page.NextItem }
                .Concat(page.ViewerItems).Concat(page.ListExtraItems);
        }

        /// <summary>
        /// The scripts fill every page again (the log opens), its buttons show whether it is unlocked.
        /// </summary>
        public void Refresh()
        {
            _pageService.Refresh();
            UpdateButtons();
        }

        public ScriptLogPage GetPage(string listItem)
        {
            return _pageService.GetPageByList(listItem);
        }

        /// <summary>
        /// A page's button shows once the scripts unlocked it, like Gothic's IT_DISABLED flag they clear.
        /// </summary>
        public void UpdateButtons()
        {
            foreach (var (list, button) in _pageLists)
                _menuItems[button].go.SetActive(_pageService.GetPageByList(list) is { IsUnlocked: true });
        }

        /// <summary>
        /// What belongs to a page's list (its count of completed wanted posters).
        /// </summary>
        public void ShowListExtras(ScriptLogPage page)
        {
            foreach (var item in page.ListExtraItems)
            {
                var go = _menuItems[item].go;
                go.SetActive(true);
                ShowScriptText(item, go);
            }
        }

        public void HideListExtras(ScriptLogPage page)
        {
            foreach (var item in page?.ListExtraItems ?? Array.Empty<string>())
                _menuItems[item].go.SetActive(false);
        }

        /// <summary>
        /// For each page: back to the log (bottom left, like the topic viewer) and the previous/next entry, on the
        /// mod's own arrow pictures (its NAV items, Gothic switches entries with the strafe keys). Children of the
        /// page's background item, which covers the whole log.
        /// </summary>
        public void CreateViewers()
        {
            foreach (var list in _pageLists.Keys)
            {
                var page = _pageService.GetPageByList(list);
                var background = _menuItems[page.ViewerItems[0]].go;
                var backgroundRect = background.GetComponent<RectTransform>();
                var halfSize = backgroundRect.sizeDelta / 2;

                var backMaterial = _textureService.ArrowLeftMaterial;
                var back = CreatePageButton("ARROW_BACK", backMaterial, background, Close);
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
            var (item, go) = _menuItems[navItem];
            var material = item.BackPic.IsNullOrEmpty()
                ? null
                : _textureService.GetMaterial(item.BackPic, MaterialExtension.BlendMode.Fade);
            if (material?.mainTexture == null)
                material = _textureService.ArrowLeftMaterial;

            // The picture as large as the mod's item (the plane is 10 units wide, see AbstractMenu's back pictures).
            var button = CreatePageButton(navItem, material, background, () => OnStepClick(step));
            var rect = button.GetComponentInChildren<RectTransform>();
            var navRect = go.GetComponent<RectTransform>();
            rect.sizeDelta = navRect.sizeDelta;
            rect.anchoredPosition = navRect.anchoredPosition - background.GetComponent<RectTransform>().anchoredPosition;
            button.GetComponentInChildren<MeshRenderer>().transform.localScale =
                new Vector3(navRect.sizeDelta.x / 10, 1, navRect.sizeDelta.y / 10);
            QuestLogMenu.SetLocalZ(rect, -0.03f);
            return button;
        }

        private GameObject CreatePageButton(string buttonName, Material material, GameObject parent,
            UnityAction onClick)
        {
            var go = _resourceCacheService.TryGetPrefabObject(PrefabType.UiButtonTextured, name: buttonName,
                parent: parent)!;
            go.GetComponentInChildren<MeshRenderer>().sharedMaterial = material;
            go.GetComponentInChildren<Button>().onClick.AddListener(onClick);
            QuestLogMenu.SetLocalZ(go.GetComponentInChildren<RectTransform>(), -0.03f);
            return go;
        }

        /// <summary>
        /// The scripts show the entry (BESTIARY_UPDATESELECTEDITEM), the log makes room for the mod's viewer items.
        /// </summary>
        public void Open(string list, int index)
        {
            var page = _pageService.GetPageByList(list);
            if (page == null || index < 0 || index >= page.Entries.Count)
                return;

            _openPageList = list;
            _openPageEntry = index;
            _pageService.Select(page, index);

            foreach (var menuItem in _menuItems.Values)
            {
                _uiEventsService.SetDefaultFontsForChildren(menuItem.go);
                menuItem.go.SetActive(false);
            }
            _background.SetActive(false);

            for (var i = 0; i < page.ViewerItems.Length; i++)
            {
                var name = page.ViewerItems[i];
                var go = _menuItems[name].go;
                go.SetActive(true);
                ShowScriptText(name, go);
                var texture = _pageService.GetTexture(name);
                // The background stays behind, the pictures on it come to the front.
                if (texture != null)
                    _setItemBackPic(go, texture, i == 0 ? 0f : -0.01f);
            }

            foreach (var button in _pageStepButtons[list])
                button.SetActive(page.Entries.Count > 1);
            Logger.LogEditor($"[QuestLog] {page.Id} entry {index}: {page.Entries[index].Title}", LogCat.Ui);
        }

        /// <summary>
        /// The opened entry closes, the log shows again.
        /// </summary>
        public void Close()
        {
            var page = _openPageList == null ? null : _pageService.GetPageByList(_openPageList);
            foreach (var item in page?.ViewerItems ?? Array.Empty<string>())
                _menuItems[item].go.SetActive(false);
            _openPageList = null;

            _showLog();
        }

        /// <summary>
        /// Like the mod: past the last entry comes the first.
        /// </summary>
        private void OnStepClick(int step)
        {
            var page = _openPageList == null ? null : _pageService.GetPageByList(_openPageList);
            if (page == null || page.Entries.Count == 0)
                return;
            Open(_openPageList, (_openPageEntry + step + page.Entries.Count) % page.Entries.Count);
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
                QuestLogMenu.SetLocalZ(subMesh.rectTransform, -0.02f);
        }
    }
}
