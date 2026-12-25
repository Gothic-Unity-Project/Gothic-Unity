using System;
using System.Collections.Generic;
using Gothic.Core.Const;
using Gothic.Core.Domain.Config;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Model.UI.Menu;
using Gothic.Core.Model.UI.MenuItem;
using Gothic.Core.Services;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Context;
using Gothic.Core.Services.Vm;
using Gothic.Core.Services.World;
using MyBox;
using Reflex.Attributes;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Adapters.UI.Menus
{
    public class MenuHandler : MonoBehaviour
    {
        [Inject] private readonly ContextMenuService _contextMenuService;
        [Inject] private readonly ContextInteractionService _contextInteractionService;
        [Inject] private readonly ResourceCacheService _resourceCacheService;
        [Inject] private readonly BootstrapService _bootstrapService;
        [Inject] private readonly ConfigService _configService;
        [Inject] private readonly ContextGameVersionService _contextGameVersionService;
        [Inject] private readonly MarvinService _marvinService;
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly VmExternalService _vmExternalService;

        private const string _mainMenuName = "MENU_MAIN";
        private const string _newGameCommand = "NEW_GAME";
        // Every menu of a mod's new game without its own prefab looks like the options menu (SettingsMenu: buttons,
        // choiceboxes, sliders from Daedalus).
        private const string _genericMenuPrefabName = "MENU_OPTIONS";
        private const string _newGameItemSuffix = "_NEWGAME";

        // A yes/no question before a new game that we skip, its "yes" is taken right away: Gothic 2's MENU_NEW_GAME,
        // Dolina Zombie's MENU_WIRKLICH_NEUES, Świat Skazańców' MENU_PLAY_SELECT. A plain list: the mods are few.
        private static readonly HashSet<string> _skippedNewGameMenus = new()
        {
            "MENU_NEW_GAME", "MENU_WIRKLICH_NEUES", "MENU_PLAY_SELECT"
        };

        // A mod's further page of an options menu we have a prefab for, shown with the generic menu: The Chronicles Of
        // Myrtana's second game options page ("Dalej": unread documents, summon bar, vomiting, untasted dishes).
        private static readonly HashSet<string> _genericOptionPages = new() { "MENU_OPT_GAME_PAGE2" };

        private Dictionary<string, GameObject> _menuList = new();
        private string _currentMenu;
        // MENU_MAIN, or a mod's own menu for the running game (GetRootMenuName).
        private string _rootMenuName;
        private Stack<string> _menuQueue = new();
        // The menus of a mod's new game (GetNewGameMenuNames), and whether an options menu is open: leaving it raises
        // GlobalEventDispatcher.SettingsMenuClosed.
        private HashSet<string> _newGameMenuNames = new();
        private bool _isSettingsMenuOpen;

        // Cached MainMenu tree hierarchy of submenus (load, save, settings) and their children (sub-settings, settings fields)
        public AbstractMenuInstance MainMenuHierarchy { get; private set; }

        /// <summary>
        /// The open (sub)menu, null while none is open.
        /// </summary>
        public GameObject CurrentMenu =>
            _currentMenu.IsNullOrEmpty() ? null : _menuList.GetValueOrDefault(_currentMenu);

        private void Awake()
        {
            InitializeMenus();
        }

        private void OnEnable()
        {
            OpenMenu(_rootMenuName);

            // Marvin mode activation: typed "marvin" while the menu is open, like in the original status screen.
            _marvinService.OnMenuOpened();
            if (Keyboard.current != null)
                Keyboard.current.onTextInput += _marvinService.OnTextTyped;
        }

        private void OnDisable()
        {
            if (Keyboard.current != null)
                Keyboard.current.onTextInput -= _marvinService.OnTextTyped;
            _marvinService.OnMenuClosed();

            UpdateSettingsMenuState(null);
            GlobalEventDispatcher.MenuClosed.Invoke();
        }

        private void InitializeMenus()
        {
            // Initialize whole ZenKit Menu.dat hierarchy.
            _rootMenuName = GetRootMenuName();
            MainMenuHierarchy = new MenuInstanceAdapter(_rootMenuName, null);
            MainMenuHierarchy.Items.RemoveAll(IsHiddenByOption);

            _contextMenuService.UpdateMainMenu(MainMenuHierarchy);
            
            InstantiateMenus();

            _contextInteractionService.InitUIInteraction();
            
            CloseAllMenus();
        }

        /// <summary>
        /// The Chronicles Of Myrtana (Gothic 2 mod) have a second main menu for the running game, with saving and
        /// continuing: MENU_MAIN is the title screen only. Their scripts write its name (INGAME_MENU_INSTANCE) into the
        /// engine's memory, the original games and other mods have no such constant.
        /// </summary>
        private string GetRootMenuName()
        {
            if (gameObject.scene.name == Constants.SceneMainMenu)
                return _mainMenuName;

            var vm = _gameStateService.GothicVm;
            var inGameMenu = vm?.GetSymbolByName("INGAME_MENU_INSTANCE")?.GetString(0);
            // 2.0 dropped the constant, its KmLib.dll names the menu itself.
            if (inGameMenu.IsNullOrEmpty())
            {
                inGameMenu = _vmExternalService.KmLibInGameMenuName;
                if (!inGameMenu.IsNullOrEmpty() && _gameStateService.MenuVm.GetSymbolByName(inGameMenu) == null)
                    Logger.LogWarning($"[MenuHandler] KmLib names {inGameMenu} as the menu of the running game, but " +
                                      $"the menu scripts have none - {_mainMenuName} instead.", LogCat.Ui);
            }
            if (inGameMenu.IsNullOrEmpty() || _gameStateService.MenuVm.GetSymbolByName(inGameMenu) == null)
                return _mainMenuName;

            Logger.Log($"[MenuHandler] The mod's menu in the running game: {inGameMenu}", LogCat.Ui);
            return inGameMenu;
        }

        /// <summary>
        /// C_MENU_ITEM.hideIfOptionSet: the item is gone while a Gothic.ini option has this value, a missing one is 0
        /// (the Chronicles' CHEAT MENU, for their developers).
        /// </summary>
        private bool IsHiddenByOption(AbstractMenuItemInstance item)
        {
            return !item.HideIfOptionSet.IsNullOrEmpty() &&
                   _configService.Gothic.GetInt(item.HideIfOptionSet) == item.HideOnValue;
        }

        private void InstantiateMenus()
        {
            var menuInstanceNames = MainMenuHierarchy.GetMenuInstanceNamesRecursive();
            Logger.Log($"[MenuHandler] Instantiating {menuInstanceNames.Count} menus: " +
                       $"{string.Join(", ", menuInstanceNames)}", LogCat.Ui);
            _newGameMenuNames = GetNewGameMenuNames();

            foreach (var menuName in menuInstanceNames)
            {
                // A menu reached on two ways is built once (New Balance: both difficulties lead to
                // MENU_OPTIONS_ENCHANT).
                if (_menuList.ContainsKey(menuName))
                    continue;

                var go = InstantiateMenuPrefab(menuName, _newGameMenuNames);
                if (go == null)
                    continue;

                try
                {
                    go.GetComponent<AbstractMenu>().InitializeMenu(MainMenuHierarchy.FindMenuRecursive(menuName));
                    _menuList.Add(menuName, go);
                }
                catch (Exception e)
                {
                    Logger.LogError($"[MenuHandler] Failed to initialize >{menuName}<: {e.Message}", LogCat.Ui);
                    Destroy(go);
                }
            }

            Logger.Log($"[MenuHandler] Instantiated {_menuList.Count}/{menuInstanceNames.Count} menus successfully",
                LogCat.Ui);
        }
        
        private GameObject InstantiateMenuPrefab(string menuName, HashSet<string> newGameMenuNames)
        {
            var prefabName = menuName == _rootMenuName ? _mainMenuName : menuName;
            var go = _resourceCacheService.TryGetPrefabObject($"Prefabs/UI/Menus/{prefabName}",
                parent: gameObject, worldPositionStays: false);
            if (go != null)
                return go;

            // The menus of a mod's new game (difficulty, its options, "are you sure?") and a mod's further options
            // pages get the generic look, the original games' menus stay as they are.
            if ((newGameMenuNames.Contains(menuName) && !_skippedNewGameMenus.Contains(menuName)) ||
                _genericOptionPages.Contains(menuName))
            {
                Logger.Log($"[MenuHandler] No prefab for >{menuName}< - shown with the generic menu", LogCat.Ui);
                return _resourceCacheService.TryGetPrefabObject($"Prefabs/UI/Menus/{_genericMenuPrefabName}",
                    name: menuName, parent: gameObject, worldPositionStays: false);
            }

            // ResourceCacheService already logged the missing prefab. G2 and mods define menus we have no prefab
            // for - skip them, the menu just stays unavailable.
            Logger.LogWarning($"[MenuHandler] No prefab for >{menuName}< - skipping (menu unavailable)", LogCat.Ui);
            return null;
        }

        /// <summary>
        /// The menus behind the root menu's "new game" item (MENUITEM_MAIN_NEWGAME), e.g. The Chronicles Of Myrtana's
        /// MENU_GAMESTART_CONFIRM or New Balance's MENU_NG with its difficulty pages.
        /// </summary>
        private HashSet<string> GetNewGameMenuNames()
        {
            var names = new HashSet<string>();
            foreach (var item in MainMenuHierarchy.Items)
            {
                if (item.MenuInstance != null && item.Name.EndsWith(_newGameItemSuffix, StringComparison.Ordinal))
                    names.UnionWith(item.MenuInstance.GetMenuInstanceNamesRecursive());
            }

            return names;
        }

        public void ToggleVisibility()
        {
            // reset the queue
            if (gameObject.activeSelf)
            {
                CloseAllMenus();
                _menuQueue.Clear();
                _currentMenu = null;
            }

            gameObject.SetActive(!gameObject.activeSelf);
        }

        public void OpenMenu(string menuName, bool viaBackButton = false)
        {
            if (!_menuList.ContainsKey(menuName))
            {
                // A yes/no question before a new game without a menu of ours: "yes" right away.
                //FIXME - Find proper way of having a yes/no popup. Maybe the type is a new one we need to support rather than hardcoded name checking like this.
                if (_skippedNewGameMenus.Contains(menuName))
                {
                    StartNewGame();
                    return;
                }

                // Menu exists in MENU.DAT but couldn't be instantiated (no prefab / init failure).
                // Stay on the currently open menu instead of closing everything into a dead screen.
                Logger.LogWarning($"[MenuHandler] Menu '{menuName}' is unavailable. Staying on '{_currentMenu}'.",
                    LogCat.Ui);
                return;
            }

            if (!viaBackButton && !_currentMenu.IsNullOrEmpty())
            {
                _menuQueue.Push(_currentMenu);
            }

            _currentMenu = menuName;

            CloseAllMenus();
            _menuList[menuName].SetActive(true);
            ModMenuOptionDomain.OnMenuOpened(menuName, _gameStateService.GothicVm, _configService.ModScriptGothic);
            UpdateSettingsMenuState(menuName);

            GlobalEventDispatcher.MenuOpened.Invoke(_menuList[menuName]);
        }

        /// <summary>
        /// SEL_ACTION_CLOSE of a menu item: NEW_GAME starts a new game, anything else just closes the menu.
        /// </summary>
        public void CloseByItem(string commandName)
        {
            if (commandName == _newGameCommand)
            {
                StartNewGame();
                return;
            }

            ToggleVisibility();
        }

        private void StartNewGame()
        {
            // GothicMod.World defaults to G1's "World.zen" when no mod ini is loaded - for a vanilla G2 install the
            // start world is NewWorld.zen instead.
            var world = !_configService.GothicMod.IsLoaded && _contextGameVersionService.IsGothic2()
                ? "NewWorld.zen"
                : _configService.GothicMod.World;
            Logger.Log($"[MenuHandler] New game in {world}", LogCat.Ui);
            ToggleVisibility();
            _bootstrapService.LoadWorld(world, SaveGameService.SlotId.NewGame, SceneManager.GetActiveScene().name);
        }

        /// <summary>
        /// The engine applies its options when the options menu is left (CGameManager::ApplySomeSettings): for another
        /// menu or out of the menus. Its pages (SettingsMenu) count as one. A new game's menus look like it, but start
        /// a game instead - leaving them raises nothing.
        /// </summary>
        /// <param name="openedMenu">The menu shown now, null: the menus are closed.</param>
        private void UpdateSettingsMenuState(string openedMenu)
        {
            var isSettingsMenu = openedMenu != null && !_newGameMenuNames.Contains(openedMenu) &&
                                 _menuList.TryGetValue(openedMenu, out var menu) &&
                                 menu.TryGetComponent<SettingsMenu>(out _);
            if (_isSettingsMenuOpen && !isSettingsMenu)
            {
                Logger.Log("[MenuHandler] Options menu left", LogCat.Ui);
                GlobalEventDispatcher.SettingsMenuClosed.Invoke();
            }
            _isSettingsMenuOpen = isSettingsMenu;
        }

        private void CloseAllMenus()
        {
            foreach (var menu in _menuList.Values)
            {
                menu.SetActive(false);
            }
        }

        public void BackMenu()
        {
            var nextMenu = _menuQueue.TryPop(out string result);
            if (nextMenu)
            {
                OpenMenu(result, true);
            }
            else
            {
                ToggleVisibility();
            }
        }
    }
}
