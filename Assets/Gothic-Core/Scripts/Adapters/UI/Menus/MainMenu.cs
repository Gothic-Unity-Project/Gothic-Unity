using System;
using System.Linq;
using Gothic.Core.Services;
using Gothic.Core.Const;
using Reflex.Attributes;
using UnityEngine.SceneManagement;
using ZenKit.Daedalus;

namespace Gothic.Core.Adapters.UI.Menus
{
    public class MainMenu : AbstractMenu
    {
        [Inject] private readonly BootstrapService _bootstrapService;
        [Inject] private readonly GameStateService _gameStateService;
        
        
        protected override void Undefined(string itemName, string commandName)
        {
            throw new NotImplementedException();
        }

        protected override void StartMenu(string itemName, string commandName)
        {
            MenuHandler.OpenMenu(commandName);
        }

        protected override void StartItem(string itemName, string commandName)
        {
            throw new NotImplementedException();
        }

        protected override void Close(string itemName, string commandName)
        {
            MenuHandler.ToggleVisibility();
            if (commandName == "NEW_GAME")
            {
                _bootstrapService.LoadWorld(ConfigService.GothicMod.World, 0, SceneManager.GetActiveScene().name);
            }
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
            throw new NotImplementedException();
        }

        // FIXME - Intro and credits aren't working yet. We therefore disable them for now.
        private string[] _ignoredMainMenuEntries =
        {
            "MENUITEM_MAIN_INTRO", "MENUITEM_MAIN_CREDITS",
            // The Chronicles Of Myrtana's menu in the running game.
            "MENUITEM_MAIN_INGAME_INTRO", "MENUITEM_MAIN_INGAME_CREDITS"
        };
        
        protected override bool IsMenuItemActive(string menuItemName)
        {
            if (_ignoredMainMenuEntries.Contains(menuItemName))
                return false;

            // Disabled by its script: the Chronicles' "new game" in the running game (it would start right away).
            if ((MenuItemCache[menuItemName].item.Flags & MenuItemFlag.Disabled) != 0)
                return false;

            return ((MenuItemCache[menuItemName].item.Flags & MenuItemFlag.OnlyInGame) == 0 &&
                    !_gameStateService.IsHeroAlive) ||
                   ((MenuItemCache[menuItemName].item.Flags & MenuItemFlag.OnlyOutGame) == 0 &&
                    _gameStateService.IsHeroAlive);
        }
    }
}
