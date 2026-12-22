using System.Collections.Generic;
using System.Linq;
using Gothic.Core.Adapters.UI.Menus;
using Gothic.Core.Model.UI.Menu;
using Gothic.Core.Model.UI.MenuItem;
using Gothic.VR.Services.Context;
using NUnit.Framework;
using UnityEngine;
using ZenKit.Daedalus;

namespace Gothic.Tests.EditMode.VR
{
    /// <summary>
    /// The VR option pages (accessibility, immersion) and the game options page VR adds rows to, built from the menu
    /// scripts' positions without Unity or the Daedalus VM. The Chronicles Of Myrtana (KM, a Gothic 2 mod) positions
    /// are read from its MENU.DAT (MENU_OPT_GAME, MENU_OPT_MOUSE): rows 775 apart, the mouse sensitivity slider in
    /// MENU_OPT_MOUSE instead of MENU_OPT_GAME - the VR sliders copied a missing item, showed no slider and spanned
    /// the whole menu, which pushed the page arrows off the board (PCVR build 2026-12-22).
    /// </summary>
    public class VrSettingsMenuLayoutTest
    {
        private const string _sliderTemplate = "MENUITEM_MSENSITIVITY_SLIDER";
        private const int _menuDim = 8191;
        // KM's MENU_START_Y / MENU_DY, the pitch of its option rows.
        private const int _menuStartY = 800;
        private const int _menuDY = 775;

        // What VmService and VRContextMenuService disable in VR (VmService._disabledGothicMenuSettings,
        // VRContextMenuService.UpdateMainMenu).
        private static readonly HashSet<string> _disabledInVr = new()
        {
            "MENUITEM_GAME_ANIMATE_WINDOWS", "MENUITEM_GAME_ANIMATE_WINDOWS_CHOICE",
            "MENUITEM_GAME_LOOKAROUND_INVERSE", "MENUITEM_GAME_LOOKAROUND_INVERSE_CHOICE",
            "MENUITEM_M", "MENUITEM_M_CHOICE",
            "MENUITEM_MSENSITIVITY", "MENUITEM_MSENSITIVITY_SLIDER",
            "MENUITEM_GAME_BLOOD", "MENUITEM_GAME_BLOOD_CHOICE",
            "MENUITEM_GAME_OLDCONTROLS", "MENUITEM_GAME_OLDCONTROLS_CHOICE",
            "MENUITEM_GAME_INVENTORY", "MENUITEM_GAME_INVENTORY_CHOICE",
            "MENUITEM_GAME_FIGHTFOCUS", "MENUITEM_GAME_FIGHTFOCUS_CHOICE",
            "MENUITEM_GAME_INTERACTFOCUS", "MENUITEM_GAME_INTERACTFOCUS_CHOICE"
        };

        [Test]
        public void SliderTemplate_KmHasItInTheMouseMenu_IsFoundThere()
        {
            var (_, gameMenu, mouseMenu) = BuildKmMenus();

            var template = VRContextMenuService.FindTemplate(gameMenu, _sliderTemplate);

            Assert.That(template, Is.SameAs(mouseMenu.FindMenuItem(_sliderTemplate, out _)));
            Assert.That(template.MenuItemType, Is.EqualTo(MenuItemType.Slider));
        }

        [Test]
        public void SliderTemplate_InTheGameMenu_IsPreferred()
        {
            var (_, gameMenu, _) = BuildKmMenus();
            var gameSlider = Item(_sliderTemplate, MenuItemType.Slider, 4300, 3000, 2000, 600);
            gameMenu.Items.Add(gameSlider);

            Assert.That(VRContextMenuService.FindTemplate(gameMenu, _sliderTemplate), Is.SameAs(gameSlider));
        }

        [Test]
        public void HeadlineTemplate_KmHeadline1_IsFound()
        {
            var (_, gameMenu, _) = BuildKmMenus();

            var template = VRContextMenuService.FindTemplate(gameMenu, "MENUITEM_GAME_HEADLINE",
                "MENUITEM_GAME_HEADLINE_1");

            Assert.That(template?.Name, Is.EqualTo("MENUITEM_GAME_HEADLINE_1"));
        }

        [Test]
        public void ImmersionPages_EveryRowKeepsItsChoiceOrSlider()
        {
            var (menu, rows, sliderRows) = BuildImmersionPages();

            for (var i = 0; i < rows.Length; i++)
            {
                Assert.That(VRContextMenuService.IsOptionValue(rows[i].value), Is.True,
                    $"row {i} ({rows[i].label.Name}) lost its value");
                if (sliderRows.Contains(i))
                    Assert.That(rows[i].value.MenuItemType, Is.EqualTo(MenuItemType.Slider),
                        $"row {i} ({rows[i].label.Name}) shows no slider");
            }
            Assert.That(menu.Items.Count, Is.EqualTo(rows.Length * 2));
        }

        [Test]
        public void ImmersionPages_RowsStayInsideTheMenuAndLeaveRoomForThePageArrows()
        {
            var (menu, _, _) = BuildImmersionPages();
            var halfMenu = _menuDim / 2f;
            // The page arrows sit right of the rows (AbstractMenu.SetupPaging): the rows have to end well before the
            // board's right edge. KM's values end at x 7500 of 8191.
            var arrowRoom = _menuDim * 0.05f;

            foreach (var item in menu.Items)
            {
                var rect = AbstractMenu.GetItemMenuRect(item, _menuDim, _menuDim);
                Assert.That(rect.xMin, Is.GreaterThanOrEqualTo(-halfMenu), item.Name);
                Assert.That(rect.yMin, Is.GreaterThanOrEqualTo(-halfMenu), item.Name);
                Assert.That(rect.yMax, Is.LessThanOrEqualTo(halfMenu), item.Name);
                Assert.That(rect.xMax, Is.LessThanOrEqualTo(halfMenu - arrowRoom),
                    $"{item.Name} reaches the menu's right edge - the page arrows go off the board");
            }
        }

        [Test]
        public void ImmersionPages_NoTwoRowsOfAPageShareAY()
        {
            var (menu, rows, _) = BuildImmersionPages();

            var labels = rows.Select(row => row.label).ToList();
            foreach (var page in labels.GroupBy(label => label.Page))
                Assert.That(page.Select(label => label.PosY).Distinct().Count(), Is.EqualTo(page.Count()),
                    $"page {page.Key}");
            var pageCount = (rows.Length + VRContextMenuService.RowsPerPage - 1) / VRContextMenuService.RowsPerPage;
            Assert.That(menu.Items.Max(item => item.Page), Is.EqualTo(pageCount - 1));
            foreach (var (label, value) in rows)
                Assert.That(value.Page, Is.EqualTo(label.Page), value.Name);
        }

        [Test]
        public void KmGameOptionsPage_VrRowsTakeRowsVrDoesNotUse()
        {
            var (_, gameMenu, _) = BuildKmMenus();
            var (textSize, colorVision) = AddVrGameMenuRows(gameMenu);

            Assert.That(textSize.label.PosY, Is.EqualTo(2350), "animated windows' row");
            Assert.That(colorVision.label.PosY, Is.EqualTo(3125), "fight focus' row");
            // The template's value sits 120 below its label (MENU_CHOICE_YPLUS).
            Assert.That(textSize.value.PosY - textSize.label.PosY, Is.EqualTo(120));
            var names = gameMenu.Items.Select(item => item.Name).ToList();
            CollectionAssert.DoesNotContain(names, "MENUITEM_GAME_ANIMATE_WINDOWS");
            CollectionAssert.DoesNotContain(names, "MENUITEM_GAME_ANIMATE_WINDOWS_CHOICE");
            CollectionAssert.DoesNotContain(names, "MENUITEM_GAME_FIGHTFOCUS");
            CollectionAssert.DoesNotContain(names, "MENUITEM_GAME_FIGHTFOCUS_CHOICE");
        }

        [Test]
        public void KmGameOptionsPage_NoTwoRowsShareAYAndEveryValueKeepsItsLabel()
        {
            var (_, gameMenu, _) = BuildKmMenus();
            AddVrGameMenuRows(gameMenu);

            var rows = VRContextMenuService.GetOptionRows(gameMenu);
            var values = gameMenu.Items.Where(VRContextMenuService.IsOptionValue).ToList();

            Assert.That(rows.Count, Is.EqualTo(values.Count));
            Assert.That(rows.Select(row => row.label.PosY).Distinct().Count(), Is.EqualTo(rows.Count));
            Assert.That(rows.Select(row => row.label).Distinct().Count(), Is.EqualTo(rows.Count));
        }

        [Test]
        public void KmGameOptionsPage_BackAndNextHitAreasDoNotOverlap()
        {
            var (_, gameMenu, _) = BuildKmMenus();
            var back = AbstractMenu.GetItemMenuRect(gameMenu.FindMenuItem("MENUITEM_GAME_BACK", out _), _menuDim,
                _menuDim);
            var next = AbstractMenu.GetItemMenuRect(gameMenu.FindMenuItem("MENUITEM_GAME_NEXT", out _), _menuDim,
                _menuDim);
            Assert.That(AbstractMenu.IsEdgeOverlap(back, next), Is.True, "KM's boxes share a third of their width");

            var (backPadding, nextPadding) = AbstractMenu.GetHitPaddings(back, next);
            var backHit = Shrink(back, backPadding);
            var nextHit = Shrink(next, nextPadding);

            Assert.That(backHit.Overlaps(nextHit), Is.False);
            // Each word ("Wstecz", "Dalej") is centered in its box and stays hit.
            Assert.That(backHit.Contains(back.center), Is.True);
            Assert.That(nextHit.Contains(next.center), Is.True);
        }

        [Test]
        public void HitPaddings_RowsAboveEachOther_SplitAtTheMiddle()
        {
            var lower = new Rect(0, 0, 100, 60);
            var upper = new Rect(0, 40, 100, 60);

            var (lowerPadding, upperPadding) = AbstractMenu.GetHitPaddings(lower, upper);

            Assert.That(Shrink(lower, lowerPadding).yMax, Is.EqualTo(50).Within(0.001f));
            Assert.That(Shrink(upper, upperPadding).yMin, Is.EqualTo(50).Within(0.001f));
        }

        /// <summary>
        /// The immersion menu's rows the way VRContextMenuService builds them: labels copy the subtitles' label, values
        /// its choicebox or the mouse sensitivity slider (hit numbers size, shadow range).
        /// </summary>
        private static (AbstractMenuInstance menu,
            (AbstractMenuItemInstance label, AbstractMenuItemInstance value)[] rows, HashSet<int> sliderRows)
            BuildImmersionPages()
        {
            var (root, gameMenu, _) = BuildKmMenus();
            var labelTemplate = VRContextMenuService.FindTemplate(gameMenu, "MENUITEM_GAME_SUB_TITLES");
            var choiceTemplate = VRContextMenuService.FindTemplate(gameMenu, "MENUITEM_GAME_SUB_TITLES_CHOICE");
            var sliderTemplate = VRContextMenuService.FindTemplate(gameMenu, _sliderTemplate);
            var sliderRows = new HashSet<int> { 14, 22 };

            var rows = new (AbstractMenuItemInstance label, AbstractMenuItemInstance value)[23];
            for (var i = 0; i < rows.Length; i++)
                rows[i] = (CopyOf($"MENUITEM_VR_ROW_{i}", labelTemplate),
                    CopyOf($"MENUITEM_VR_ROW_{i}_VALUE", sliderRows.Contains(i) ? sliderTemplate : choiceTemplate));

            var menu = new StubMenu("MENU_GOTHIC_OPT_VR_IMMERSION", root, _menuDim);
            VRContextMenuService.LayoutOptionRows(menu, _menuStartY, _menuDY, rows);
            return (menu, rows, sliderRows);
        }

        private static ((AbstractMenuItemInstance label, AbstractMenuItemInstance value) textSize,
            (AbstractMenuItemInstance label, AbstractMenuItemInstance value) colorVision)
            AddVrGameMenuRows(AbstractMenuInstance gameMenu)
        {
            var label = gameMenu.FindMenuItem("MENUITEM_GAME_SUB_TITLES", out _);
            var choice = gameMenu.FindMenuItem("MENUITEM_GAME_SUB_TITLES_CHOICE", out _);
            var textSize = (CopyOf("MENUITEM_GOTHIC_OPT_GAME_TEXT_SIZE", label),
                CopyOf("MENUITEM_GOTHIC_OPT_GAME_TEXT_SIZE_CHOICE", choice));
            var colorVision = (CopyOf("MENUITEM_GOTHIC_OPT_GAME_COLOR_VISION", label),
                CopyOf("MENUITEM_GOTHIC_OPT_GAME_COLOR_VISION_CHOICE", choice));

            VRContextMenuService.PlaceGameMenuRows(gameMenu, _disabledInVr, _menuStartY, _menuDY, textSize,
                colorVision);
            return (textSize, colorVision);
        }

        /// <summary>
        /// KM's MENU_MAIN > MENU_OPTIONS > MENU_OPT_GAME / MENU_OPT_MOUSE, positions from its MENU.DAT.
        /// </summary>
        private static (AbstractMenuInstance root, AbstractMenuInstance gameMenu, AbstractMenuInstance mouseMenu)
            BuildKmMenus()
        {
            var root = new StubMenu("MENU_MAIN", null, _menuDim);
            var options = new StubMenu("MENU_OPTIONS", root, _menuDim);
            root.Items.Add(SubMenuItem("MENUITEM_MAIN_OPTIONS", options));

            var gameMenu = new StubMenu("MENU_OPT_GAME", options, _menuDim);
            gameMenu.Items.Add(Item("MENUITEM_GAME_HEADLINE_1", MenuItemType.Text, 0, 400, 8100, -1));
            var rowNames = new[]
            {
                "MENUITEM_GAME_SUB_TITLES", "MENUITEM_GAME_ANIMATE_WINDOWS", "MENUITEM_GAME_FIGHTFOCUS",
                "MENUITEM_GAME_INTERACTFOCUS", "MENUITEM_GAME_ITEM_SWELL", "MENUITEM_GAME_STEPBACKFOCUS"
            };
            for (var i = 0; i < rowNames.Length; i++)
            {
                var y = 1575 + 775 * i;
                gameMenu.Items.Add(Item(rowNames[i], MenuItemType.Text, 1000, y, 4000, 750, true));
                gameMenu.Items.Add(Item(rowNames[i] + "_CHOICE", MenuItemType.ChoiceBox, 5500, y + 120, 2000, 350));
            }
            gameMenu.Items.Add(Item("MENUITEM_GAME_BACK", MenuItemType.Text, -1000, 6850, 6192, 650, true));
            gameMenu.Items.Add(Item("MENUITEM_GAME_NEXT", MenuItemType.Text, 3000, 6850, 6192, 650, true));

            var mouseMenu = new StubMenu("MENU_OPT_MOUSE", options, _menuDim);
            mouseMenu.Items.Add(Item("MENUITEM_M_HEADLINE", MenuItemType.Text, 0, 400, 8100, -1));
            mouseMenu.Items.Add(Item("MENUITEM_M", MenuItemType.Text, 1000, 1575, 4000, 750, true));
            mouseMenu.Items.Add(Item("MENUITEM_M_CHOICE", MenuItemType.ChoiceBox, 5500, 1695, 2000, 350));
            mouseMenu.Items.Add(Item("MENUITEM_MSENSITIVITY", MenuItemType.Text, 1000, 2350, 4000, 750, true));
            mouseMenu.Items.Add(Item(_sliderTemplate, MenuItemType.Slider, 5500, 2350, 2000, 600));
            mouseMenu.Items.Add(Item("MENUITEM_M_BACK", MenuItemType.Text, 1000, 7100, 6192, 600, true));

            options.Items.Add(SubMenuItem("MENUITEM_OPT_GAME", gameMenu));
            options.Items.Add(SubMenuItem("MENUITEM_OPT_MOUSE", mouseMenu));
            return (root, gameMenu, mouseMenu);
        }

        private static Rect Shrink(Rect rect, Vector4 padding)
        {
            return Rect.MinMaxRect(rect.xMin + padding.x, rect.yMin + padding.y, rect.xMax - padding.z,
                rect.yMax - padding.w);
        }

        private static StubMenuItem Item(string name, MenuItemType type, int posX, int posY, int dimX, int dimY,
            bool isSelectable = false)
        {
            return new StubMenuItem(name)
            {
                MenuItemType = type, PosX = posX, PosY = posY, DimX = dimX, DimY = dimY,
                Flags = isSelectable ? MenuItemFlag.Selectable : (MenuItemFlag)0
            };
        }

        private static StubMenuItem SubMenuItem(string name, AbstractMenuInstance subMenu)
        {
            var item = Item(name, MenuItemType.Text, 0, 0, 0, 0, true);
            item.MenuInstance = subMenu;
            return item;
        }

        /// <summary>
        /// Like MutableMenuItemInstance's copy constructor (type, position, size), which needs the VM for its texts. A
        /// missing template gives an item without type and size, like the real copy.
        /// </summary>
        private static StubMenuItem CopyOf(string name, AbstractMenuItemInstance template)
        {
            var item = new StubMenuItem(name);
            if (template == null)
                return item;
            item.MenuItemType = template.MenuItemType;
            item.PosX = template.PosX;
            item.PosY = template.PosY;
            item.DimX = template.DimX;
            item.DimY = template.DimY;
            item.Flags = template.Flags;
            return item;
        }

        private class StubMenu : AbstractMenuInstance
        {
            public StubMenu(string name, AbstractMenuInstance parent, int dim) : base(name, parent)
            {
                Items = new List<AbstractMenuItemInstance>();
                DimX = dim;
                DimY = dim;
            }

            public override string GetItem(int i)
            {
                return i < Items.Count ? Items[i].Name : null;
            }
        }

        private class StubMenuItem : AbstractMenuItemInstance
        {
            private readonly Dictionary<int, string> _texts = new();
            private readonly Dictionary<int, string> _userStrings = new();
            private readonly Dictionary<int, float> _userFloats = new();
            private readonly Dictionary<int, MenuItemSelectAction> _selActions = new();
            private readonly Dictionary<int, string> _selActionStrings = new();

            public StubMenuItem(string name) : base(name)
            {
            }

            public override string GetText(int i) => _texts.GetValueOrDefault(i);
            public override void SetText(int i, string text) => _texts[i] = text;
            public override MenuItemSelectAction GetOnSelAction(int i) => _selActions.GetValueOrDefault(i);
            public override void SetOnSelAction(int i, MenuItemSelectAction action) => _selActions[i] = action;
            public override string GetOnSelActionS(int i) => _selActionStrings.GetValueOrDefault(i);
            public override void SetOnSelActionS(int i, string actionS) => _selActionStrings[i] = actionS;
            public override int GetOnEventAction(MenuItemEventAction i) => 0;
            public override float GetUserFloat(int i) => _userFloats.GetValueOrDefault(i);
            public override void SetUserFloat(int i, float value) => _userFloats[i] = value;
            public override string GetUserString(int i) => _userStrings.GetValueOrDefault(i);
            public override void SetUserString(int i, string text) => _userStrings[i] = text;
        }
    }
}
