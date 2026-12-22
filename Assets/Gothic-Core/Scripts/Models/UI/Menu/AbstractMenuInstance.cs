using System.Collections.Generic;
using Gothic.Core.Model.UI.MenuItem;
using Gothic.Core.Extensions;
using JetBrains.Annotations;
using ZenKit.Daedalus;

namespace Gothic.Core.Model.UI.Menu
{
    public abstract class AbstractMenuInstance
    {
        public string Name;
        public AbstractMenuInstance Parent;
        public List<AbstractMenuItemInstance> Items;

        protected AbstractMenuInstance(string name, [CanBeNull] AbstractMenuInstance parentMenu)
        {
            // As we will need it for most of the elements.
            this.Inject();
            
            Name = name;
            Parent = parentMenu;
        }

        public List<string> GetMenuInstanceNamesRecursive()
        {
            var menuInstanceNames = new List<string>();

            menuInstanceNames.Add(Name);

            if (Items == null)
            {
                return menuInstanceNames;
            }

            foreach (var item in Items)
            {
                if (item.MenuInstance != null)
                {
                    menuInstanceNames.AddRange(item.MenuInstance.GetMenuInstanceNamesRecursive());
                }
            }

            return menuInstanceNames;
        }
        
        [CanBeNull]
        public AbstractMenuInstance FindMenuRecursive(string subMenuName)
        {
            if (Name == subMenuName)
                return this;
    
            foreach (var menuItem in Items)
            {
                var foundMenu = menuItem.MenuInstance?.FindMenuRecursive(subMenuName);
                if (foundMenu != null)
                    return foundMenu;
            }

            return null;
        }

        [CanBeNull]
        public AbstractMenuItemInstance FindMenuItem(string menuItemName, out int index)
        {
            index = -1;
            
            for (var i = 0; i < Items.Count; i++)
            {
                var item = Items[i];
                if (item.Name == menuItemName)
                {
                    index = i;
                    return item;
                }
            }
            
            return null;
        }

        /// <summary>
        /// An item of this menu or of one of its submenus, this menu's own first. A mod can move an item to another
        /// page: The Chronicles Of Myrtana (Gothic 2 mod) have the mouse sensitivity slider in MENU_OPT_MOUSE, not in
        /// MENU_OPT_GAME.
        /// </summary>
        [CanBeNull]
        public AbstractMenuItemInstance FindMenuItemRecursive(string menuItemName)
        {
            return FindMenuItemRecursive(menuItemName, new HashSet<AbstractMenuInstance>());
        }

        [CanBeNull]
        private AbstractMenuItemInstance FindMenuItemRecursive(string menuItemName,
            HashSet<AbstractMenuInstance> visited)
        {
            if (Items == null || !visited.Add(this))
                return null;

            var item = FindMenuItem(menuItemName, out _);
            if (item != null)
                return item;

            foreach (var subMenuItem in Items)
            {
                var found = subMenuItem.MenuInstance?.FindMenuItemRecursive(menuItemName, visited);
                if (found != null)
                    return found;
            }

            return null;
        }

        /// <summary>
        /// The menu at the top of this one's parents (MENU_MAIN, or a mod's menu of the running game).
        /// </summary>
        public AbstractMenuInstance GetRootMenu()
        {
            var menu = this;
            while (menu.Parent != null)
                menu = menu.Parent;
            return menu;
        }

        public void ReplaceItemAt(int index, AbstractMenuItemInstance item)
        {
            Items[index] = item;
        }
        
        public abstract string GetItem(int i);

        public virtual string BackPic { get; set; }
        public virtual string BackWorld { get; set; }
        public virtual int PosX { get; set; }
        public virtual int PosY { get; set; }
        public virtual int DimX { get; set; }
        public virtual int DimY { get; set; }
        public virtual int Alpha { get; set; }
        public virtual string MusicTheme { get; set; }
        public virtual int EventTimerMsec { get; set; }
        public virtual MenuFlag Flags { get; set; }
        public virtual int DefaultOutGame { get; set; }
        public virtual int DefaultInGame { get; set; }
    }
}
