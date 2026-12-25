using Gothic.Core.Logging;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Adapters.UI.Menus
{
    /// <summary>
    /// The options menu, and the generic menu for a mod's new game menus without a prefab of their own (MenuHandler):
    /// opens submenus, goes back, closes (NEW_GAME starts a new game), choiceboxes and sliders write Gothic.ini.
    /// </summary>
    public class SettingsMenu : AbstractMenu
    {
        protected override void Undefined(string itemName, string commandName)
        {
        }

        protected override void StartMenu(string itemName, string commandName)
        {
            MenuHandler.OpenMenu(commandName);
        }

        protected override void StartItem(string itemName, string commandName)
        {
            LogUnsupported(itemName, "SEL_ACTION_STARTITEM", commandName);
        }

        protected override void Close(string itemName, string commandName)
        {
            MenuHandler.CloseByItem(commandName);
        }

        protected override void ConsoleCommand(string itemName, string commandName)
        {
            LogUnsupported(itemName, "SEL_ACTION_CONCOMMANDS", commandName);
        }

        protected override void PlaySound(string itemName, string commandName)
        {
            LogUnsupported(itemName, "SEL_ACTION_PLAY_SOUND", commandName);
        }

        protected override void ExecuteCommand(string itemName, string commandName)
        {
            LogUnsupported(itemName, "SEL_ACTION_EXECCOMMANDS", commandName);
        }

        private void LogUnsupported(string itemName, string action, string commandName)
        {
            Logger.LogWarning($"[SettingsMenu] {MenuInstance.Name}/{itemName}: {action} >{commandName}< isn't " +
                              "supported - ignored", LogCat.Ui);
        }
    }
}
