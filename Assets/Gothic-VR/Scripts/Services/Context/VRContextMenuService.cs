using System.Collections.Generic;
using System.Linq;
using Gothic.Core.Model.UI.Menu;
using Gothic.Core.Model.UI.MenuItem;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Context;
using Gothic.Core.Services.Vm;
using Gothic.Core.Services.World;
using Gothic.Services.UI;
using Gothic.Core;
using Gothic.Core.Const;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.VR.Interaction.Models;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Services.Context
{
    public class VRContextMenuService : IContextMenuService
    {
        [Inject] private readonly LocalizationService _localizationService;
        [Inject] private readonly ConfigService _configService;
        [Inject] private readonly VmService _vmService;

        public const int RowsPerPage = 6;
        private const string _sliderTemplateName = "MENUITEM_MSENSITIVITY_SLIDER";
        // G1/G2, The Chronicles Of Myrtana (Gothic 2 mod).
        private static readonly string[] _headlineTemplateNames =
            { "MENUITEM_GAME_HEADLINE", "MENUITEM_GAME_HEADLINE_1" };
        
        
        /// <summary>
        /// Update menu entries based on VR needs.
        /// --> Replace control menu with VR settings menu
        /// </summary>
        public void UpdateMainMenu(AbstractMenuInstance mainMenu)
        {
            // G2's focus box/highlight and Gothic 1 key controls: VR uses neither. Flat keeps them. The menus are
            // built after this call.
            _vmService.DisableGothicMenuSettings(
                "MENUITEM_GAME_FIGHTFOCUS", "MENUITEM_GAME_FIGHTFOCUS_CHOICE",
                "MENUITEM_GAME_INTERACTFOCUS", "MENUITEM_GAME_INTERACTFOCUS_CHOICE",
                "MENUITEM_GAME_OLDCONTROLS", "MENUITEM_GAME_OLDCONTROLS_CHOICE");

            var vrAccessibilityMenu = CreateAccessibilityMenu(mainMenu);

            // Will be used to clone render settings from its items.
            var gameMenu = mainMenu.FindMenuRecursive("MENU_OPT_GAME")!;

            vrAccessibilityMenu.Items.Add(CreateAccessibilityHeadline(gameMenu));
            AddOptionRows(vrAccessibilityMenu,
                (CreateSitStandLabel(gameMenu), CreateSitStandChoicebox(gameMenu)),
                (CreateHeightOffsetLabel(gameMenu), CreateHeightOffsetSlider(gameMenu)),
                (CreateFavoritesRingZoomLabel(gameMenu), CreateFavoritesRingZoomSlider(gameMenu)),
                (CreateMoveDirectionLabel(gameMenu), CreateMoveDirectionChoicebox(gameMenu)),
                (CreateRotationTypeLabel(gameMenu), CreateRotationTypeChoicebox(gameMenu)),
                (CreateSmoothRotationSpeedLabel(gameMenu), CreateSmoothRotationSpeedSlider(gameMenu)),
                (CreateSnapRotationLabel(gameMenu), CreateSnapRotationChoicebox(gameMenu)),
                (CreateSmoothSpectatorLabel(gameMenu), CreateSmoothSpectatorChoicebox(gameMenu)),
                (CreateOptionLabel(gameMenu, "MENUITEM_GOTHIC_OPT_VR_ACCESSIBILITY_LEDGE_CLIMB_MODE", "ledgeClimbMode"),
                    CreateOptionChoice(gameMenu, "MENUITEM_GOTHIC_OPT_VR_ACCESSIBILITY_LEDGE_CLIMB_MODE",
                        "ledgeClimbMode", VRConstants.IniNames.LedgeClimbMode, VRConstants.IniSectionAccessibility,
                        VRConstants.LedgeClimbModeDefaultValue)),
                // Knocked out, dead, asleep: the view goes down with the hero's body or fades (VrHeroFallMode).
                (CreateOptionLabel(gameMenu, "MENUITEM_GOTHIC_OPT_VR_ACCESSIBILITY_HERO_FALL_MODE", "heroFallMode"),
                    CreateOptionChoice(gameMenu, "MENUITEM_GOTHIC_OPT_VR_ACCESSIBILITY_HERO_FALL_MODE",
                        "heroFallMode", VRConstants.IniNames.HeroFallMode, VRConstants.IniSectionAccessibility,
                        VRConstants.HeroFallModeDefaultValue)),
                // The controller layout (VrControlLayout) - the VR counterpart of Gothic's key bindings.
                (CreateOptionLabel(gameMenu, "MENUITEM_GOTHIC_OPT_VR_ACCESSIBILITY_CONTROLLER_HAND", "controllerHand"),
                    CreateOptionChoice(gameMenu, "MENUITEM_GOTHIC_OPT_VR_ACCESSIBILITY_CONTROLLER_HAND",
                        "controllerHand", VRConstants.IniNames.ControllerHand, VRConstants.IniSectionControls,
                        VRConstants.ControllerHandDefaultValue)),
                (CreateOptionLabel(gameMenu, "MENUITEM_GOTHIC_OPT_VR_ACCESSIBILITY_JUMP_BUTTON", "jumpButton"),
                    CreateOptionChoice(gameMenu, "MENUITEM_GOTHIC_OPT_VR_ACCESSIBILITY_JUMP_BUTTON", "jumpButton",
                        VRConstants.IniNames.JumpButton, VRConstants.IniSectionControls,
                        VRConstants.JumpButtonDefaultValue)),
                (CreateOptionLabel(gameMenu, "MENUITEM_GOTHIC_OPT_VR_ACCESSIBILITY_MENU_BUTTON", "menuButton"),
                    CreateOptionChoice(gameMenu, "MENUITEM_GOTHIC_OPT_VR_ACCESSIBILITY_MENU_BUTTON", "menuButton",
                        VRConstants.IniNames.MenuButton, VRConstants.IniSectionControls,
                        VRConstants.MenuButtonDefaultValue)));
            vrAccessibilityMenu.Items.Add(CreateAccessibilityBackButton(mainMenu));

            var menuDY = _vmService.MenuDY;

            // FIXME - Add - Setting: ItemCollisionWhileDragged
            var vrImmersionMenu = CreateImmersionMenu(mainMenu);
            vrImmersionMenu.Items.Add(CreateImmersionHeadline(gameMenu));
            var rows = new List<(AbstractMenuItemInstance label, AbstractMenuItemInstance value)>
            {
                (CreateMicrophoneLabel(gameMenu), CreateMicrophoneChoice(gameMenu)),
                (CreateOptionLabel(gameMenu, "MENUITEM_GOTHIC_OPT_VR_IMMERSION_PHYSICAL_HANDS", "physicalHands"),
                    CreateOptionChoice(gameMenu, "MENUITEM_GOTHIC_OPT_VR_IMMERSION_PHYSICAL_HANDS", "physicalHands",
                        VRConstants.IniNames.PhysicalHands, VRConstants.IniSectionImmersion,
                        VRConstants.PhysicalHandsDefaultValue)),
                (CreateOptionLabel(gameMenu, "MENUITEM_GOTHIC_OPT_VR_IMMERSION_LEDGE_HINTS", "ledgeHints"),
                    CreateOptionChoice(gameMenu, "MENUITEM_GOTHIC_OPT_VR_IMMERSION_LEDGE_HINTS", "ledgeHints",
                        VRConstants.IniNames.LedgeHints, VRConstants.IniSectionImmersion,
                        VRConstants.LedgeHintsDefaultValue)),
                // Off = like Gothic, no ledge can be grabbed while falling (VrLedgeReach).
                (CreateOptionLabel(gameMenu, "MENUITEM_GOTHIC_OPT_VR_IMMERSION_LEDGE_GRAB_FALLING", "ledgeGrabFalling"),
                    CreateOptionChoice(gameMenu, "MENUITEM_GOTHIC_OPT_VR_IMMERSION_LEDGE_GRAB_FALLING",
                        "ledgeGrabFalling", VRConstants.IniNames.LedgeGrabFalling, VRConstants.IniSectionImmersion,
                        VRConstants.LedgeGrabFallingDefaultValue)),
                (CreateOptionLabel(gameMenu, "MENUITEM_GOTHIC_OPT_VR_IMMERSION_MOVE_VIGNETTE", "moveVignette"),
                    CreateOptionChoice(gameMenu, "MENUITEM_GOTHIC_OPT_VR_IMMERSION_MOVE_VIGNETTE", "moveVignette",
                        VRConstants.IniNames.MoveVignette, VRConstants.IniSectionImmersion,
                        VRConstants.MoveVignetteDefaultValue)),
                // After a deep fall: the camera stays at the head or goes down and up with the body
                // (VrHeroLandingView).
                (CreateOptionLabel(gameMenu, "MENUITEM_GOTHIC_OPT_VR_IMMERSION_HERO_LANDING_VIEW", "heroLandingView"),
                    CreateOptionChoice(gameMenu, "MENUITEM_GOTHIC_OPT_VR_IMMERSION_HERO_LANDING_VIEW",
                        "heroLandingView", VRConstants.IniNames.HeroLandingView, VRConstants.IniSectionImmersion,
                        VRConstants.HeroLandingViewDefaultValue)),
                (CreateToggleLabel(gameMenu, "ITEM_DETAILS_POPUP", "itemDetailsPopup"),
                    CreateToggleChoice(gameMenu, "ITEM_DETAILS_POPUP", VRConstants.IniNames.ItemDetailsPopup,
                        VRConstants.ItemDetailsPopupDefaultValue)),
                (CreateToggleLabel(gameMenu, "BACKPACK_VACUUM", "backpackVacuum"),
                    CreateToggleChoice(gameMenu, "BACKPACK_VACUUM", VRConstants.IniNames.BackpackVacuum,
                        VRConstants.BackpackVacuumDefaultValue)),
                (CreateToggleLabel(gameMenu, "LOOT_TAKE_ALL", "lootTakeAll"),
                    CreateToggleChoice(gameMenu, "LOOT_TAKE_ALL", VRConstants.IniNames.LootTakeAll,
                        VRConstants.LootTakeAllDefaultValue)),
                (CreateToggleLabel(gameMenu, "HERO_BLOCK", "heroBlock"),
                    CreateToggleChoice(gameMenu, "HERO_BLOCK", VRConstants.IniNames.HeroBlock,
                        VRConstants.HeroBlockDefaultValue)),
                // Off = a block covers every side.
                (CreateToggleLabel(gameMenu, "DIRECTIONAL_BLOCK", "directionalBlock"),
                    CreateToggleChoice(gameMenu, "DIRECTIONAL_BLOCK", VRConstants.IniNames.DirectionalBlock,
                        VRConstants.DirectionalBlockDefaultValue)),
                // Core's option (footsteps play in Flat too), stored in Gothic's [SOUND] section.
                (CreateToggleLabel(gameMenu, "FOOTSTEP_SOUNDS", "footstepSounds"),
                    CreateToggleChoice(gameMenu, "FOOTSTEP_SOUNDS", Constants.IniNames.FootstepSounds,
                        Constants.IniNames.FootstepSoundsDefaultValue, Constants.IniNames.IniSectionSound)),
                (CreateToggleLabel(gameMenu, "HIT_NUMBERS", "hitNumbers"),
                    CreateToggleChoice(gameMenu, "HIT_NUMBERS", Constants.IniNames.HitNumbers)),
                (CreateToggleLabel(gameMenu, "HIT_NUMBERS_SIZE", "hitNumbersSize"),
                    CreateHitNumbersSizeSlider(gameMenu)),
                (CreateToggleLabel(gameMenu, "HEALTH_NUMBERS", "healthNumbers"),
                    CreateToggleChoice(gameMenu, "HEALTH_NUMBERS", Constants.IniNames.HealthNumbers)),
                (CreateToggleLabel(gameMenu, "DIALOG_FREE_MOVEMENT", "dialogFreeMovement"),
                    CreateToggleChoice(gameMenu, "DIALOG_FREE_MOVEMENT", Constants.IniNames.DialogFreeMovement)),
                (CreateToggleLabel(gameMenu, "LIGHT_REFRESH", "lightRefresh"), CreateLightRefreshChoice(gameMenu)),
                (CreateToggleLabel(gameMenu, "SHADOWS", "shadows"), CreateShadowsChoice(gameMenu)),
                (CreateToggleLabel(gameMenu, "SHADOW_RANGE", "shadowRange"), CreateShadowRangeSlider(gameMenu))
            };
            // DeveloperConfig.EnableHeroHands: the hero's own fists instead of the VR hand models (needs the hero body).
            if (_configService.Dev.EnableHeroHands && _configService.Dev.EnableVrHeroBody)
                rows.Add((CreateToggleLabel(gameMenu, "HERO_HANDS", "heroHands"),
                    CreateToggleChoice(gameMenu, "HERO_HANDS", VRConstants.IniNames.HeroHands,
                        VRConstants.HeroHandsDefaultValue)));
            rows.Add((CreateToggleLabel(gameMenu, "STAB_FINISH", "stabFinish"),
                CreateToggleChoice(gameMenu, "STAB_FINISH", VRConstants.IniNames.StabFinish,
                    VRConstants.StabFinishDefaultValue)));
            // Off = a swing while the weapon recovers from the last attack does nothing.
            rows.Add((CreateToggleLabel(gameMenu, "RECOVERY_SWING", "recoverySwing"),
                CreateToggleChoice(gameMenu, "RECOVERY_SWING", VRConstants.IniNames.RecoverySwing,
                    VRConstants.RecoverySwingDefaultValue)));
            // Off = the blade goes through a body without stopping.
            rows.Add((CreateToggleLabel(gameMenu, "HIT_STOP", "hitStop"),
                CreateToggleChoice(gameMenu, "HIT_STOP", VRConstants.IniNames.HitStop,
                    VRConstants.HitStopDefaultValue)));
            // Off = weapons are weightless in the hand.
            rows.Add((CreateToggleLabel(gameMenu, "WEAPON_WEIGHT", "weaponWeight"),
                CreateToggleChoice(gameMenu, "WEAPON_WEIGHT", VRConstants.IniNames.WeaponWeight,
                    VRConstants.WeaponWeightDefaultValue)));
            // Off = a crossbow reloads by itself.
            rows.Add((CreateToggleLabel(gameMenu, "CROSSBOW_RELOAD", "crossbowReload"),
                CreateToggleChoice(gameMenu, "CROSSBOW_RELOAD", VRConstants.IniNames.CrossbowReload,
                    VRConstants.CrossbowReloadDefaultValue)));
            // Off = scrolls are cast forever.
            rows.Add((CreateToggleLabel(gameMenu, "SCROLLS_SINGLE_USE", "scrollsSingleUse"),
                CreateToggleChoice(gameMenu, "SCROLLS_SINGLE_USE", VRConstants.IniNames.ScrollsSingleUse, 1)));
            // Off = projectile spells are cast like all others.
            rows.Add((CreateToggleLabel(gameMenu, "THROWABLE_SPELLS", "throwableSpells"),
                CreateToggleChoice(gameMenu, "THROWABLE_SPELLS", VRConstants.IniNames.ThrowableSpells,
                    VRConstants.ThrowableSpellsDefaultValue)));
            // Off = the favorites ring (both hands up, both triggers) doesn't open.
            rows.Add((CreateToggleLabel(gameMenu, "FAVORITES_RING", "favoritesRing"),
                CreateToggleChoice(gameMenu, "FAVORITES_RING", VRConstants.IniNames.FavoritesRing,
                    VRConstants.FavoritesRingDefaultValue)));
            // Off = G2's pickpocketing is only its dialog (G1's purse stays, it is the engine's steal window).
            rows.Add((CreateToggleLabel(gameMenu, "PICKPOCKET_PURSE", "pickpocketPurse"),
                CreateToggleChoice(gameMenu, "PICKPOCKET_PURSE", VRConstants.IniNames.PickpocketPurse,
                    VRConstants.PickpocketPurseDefaultValue)));
            AddOptionRows(vrImmersionMenu, rows.ToArray());
            vrImmersionMenu.Items.Add(CreateImmersionBackButton(mainMenu));

            // The subtitles' text size and the color vision take rows of the game menu VR can't use. Last: it takes
            // items out of MENU_OPT_GAME, which the menus above copy (FindTemplate).
            AddGameMenuRows(gameMenu,
                (CreateOptionLabel(gameMenu, "MENUITEM_GOTHIC_OPT_GAME_TEXT_SIZE", "textSize"),
                    CreateOptionChoice(gameMenu, "MENUITEM_GOTHIC_OPT_GAME_TEXT_SIZE", "textSize",
                        VRConstants.IniNames.TextSize, VRConstants.IniSectionImmersion,
                        VRConstants.TextSizeDefaultValue)),
                (CreateOptionLabel(gameMenu, "MENUITEM_GOTHIC_OPT_GAME_COLOR_VISION", "colorVision"),
                    CreateOptionChoice(gameMenu, "MENUITEM_GOTHIC_OPT_GAME_COLOR_VISION", "colorVision",
                        VRConstants.IniNames.ColorVision, VRConstants.IniSectionImmersion,
                        VRConstants.ColorVisionDefaultValue)));

            AddWindOption(mainMenu, menuDY);
        }

        /// <summary>
        /// Trees and grass swaying (WindService) as the last row of Gothic's graphics menu - G1 has four rows there, G2
        /// five, both one free. Gothic's own zWindEnabled in [ENGINE]. Off on the Quest by default, for performance.
        /// </summary>
        private void AddWindOption(AbstractMenuInstance mainMenu, int menuDY)
        {
            var graphicsMenu = mainMenu.FindMenuRecursive("MENU_OPT_GRAPHICS");
            if (graphicsMenu == null)
            {
                Logger.LogWarning("[Menu] No MENU_OPT_GRAPHICS - the wind option is left out.", LogCat.Ui);
                return;
            }

            var skyLabel = graphicsMenu.FindMenuItem("MENUITEM_GRA_SKY_EFFECTS", out _);
            var skyChoice = graphicsMenu.FindMenuItem("MENUITEM_GRA_SKY_EFFECTS_CHOICE", out _);
            graphicsMenu.FindMenuItem("MENUITEM_GRA_BACK", out var backIndex);
            if (skyLabel == null || skyChoice == null || backIndex < 0)
            {
                Logger.LogWarning("[Menu] MENU_OPT_GRAPHICS lacks the sky effects or back row - the wind option is " +
                    "left out.", LogCat.Ui);
                return;
            }

            var windLabel = new MutableMenuItemInstance("MENUITEM_GOTHIC_OPT_GRA_WIND", skyLabel);
            windLabel.PosY = skyLabel.PosY + menuDY;
            windLabel.SetText(0, _localizationService.GetText("menuitem.wind.label"));
            windLabel.SetText(1, _localizationService.GetText("menuitem.wind.description"));

            var windChoice = new MutableMenuItemInstance("MENUITEM_GOTHIC_OPT_GRA_WIND_CHOICE", skyChoice);
            windChoice.PosY = skyChoice.PosY + menuDY;
            // Default value if no INI value exists.
            windChoice.SetUserFloat(3, WindService.DefaultEnabled);
            // off|on, like the physical hands.
            windChoice.SetText(0, _localizationService.GetText("menuitem.physicalHands.value"));
            windChoice.OnChgSetOption = WindService.IniKeyEnabled;
            windChoice.OnChgSetOptionSection = WindService.IniSection;

            graphicsMenu.Items.Insert(backIndex, windChoice);
            graphicsMenu.Items.Insert(backIndex, windLabel);
        }

        private void AddOptionRows(AbstractMenuInstance menu,
            params (AbstractMenuItemInstance label, AbstractMenuItemInstance value)[] rows)
        {
            LayoutOptionRows(menu, _vmService.MenuStartY, _vmService.MenuDY, rows);
        }

        /// <summary>
        /// One row per option (label + value, a button has no value). Gothic's menus fit RowsPerPage rows, further
        /// rows go on the next page, which the menu shows with up/down arrows. A value that is neither a choicebox nor
        /// a slider lost its template (FindTemplate): its row would show no value and span the whole menu.
        /// </summary>
        public static void LayoutOptionRows(AbstractMenuInstance menu, int menuStartY, int menuDY,
            params (AbstractMenuItemInstance label, AbstractMenuItemInstance value)[] rows)
        {
            for (var i = 0; i < rows.Length; i++)
            {
                var value = rows[i].value;
                if (value != null && !IsOptionValue(value))
                    Logger.LogWarning($"[Menu] {menu.Name}: {value.Name} is no choicebox or slider (" +
                                      $"{value.MenuItemType}) - its template is missing, the row shows no value.",
                        LogCat.Ui);

                var posY = menuStartY + menuDY * (i % RowsPerPage);
                foreach (var item in new[] { rows[i].label, rows[i].value })
                {
                    if (item == null)
                        continue;
                    item.PosY = posY;
                    item.Page = i / RowsPerPage;
                    menu.Items.Add(item);
                }
            }
        }

        /// <summary>
        /// Label of one of our own on/off options (id like THROWABLE_SPELLS). Texts: menuitem.{textKey}.label and
        /// .description. AddOptionRows places them.
        /// </summary>
        private MutableMenuItemInstance CreateToggleLabel(AbstractMenuInstance gameMenu, string id, string textKey)
        {
            var subtitlesLabel = gameMenu.FindMenuItem("MENUITEM_GAME_SUB_TITLES", out _);
            var item = new MutableMenuItemInstance($"MENUITEM_GOTHIC_OPT_VR_IMMERSION_{id}", subtitlesLabel);

            item.SetText(0, _localizationService.GetText($"menuitem.{textKey}.label"));
            item.SetText(1, _localizationService.GetText($"menuitem.{textKey}.description"));

            return item;
        }

        private MutableMenuItemInstance CreateToggleChoice(AbstractMenuInstance gameMenu, string id, string iniName,
            int defaultValue = 0, string iniSection = VRConstants.IniSectionImmersion)
        {
            // Gothic's own subtitles choice gives the "no|yes" values in the game's language.
            var subtitlesChoice = gameMenu.FindMenuItem("MENUITEM_GAME_SUB_TITLES_CHOICE", out _);
            var item = new MutableMenuItemInstance($"MENUITEM_GOTHIC_OPT_VR_IMMERSION_{id}_CHOICE", subtitlesChoice);

            item.SetUserFloat(3, defaultValue); // 0 = off, 1 = on if no INI value exists.
            item.SetText(0, subtitlesChoice?.GetText(0) ?? "Off|On");
            item.OnChgSetOption = iniName;
            item.OnChgSetOptionSection = iniSection;

            return item;
        }

        private MutableMenuItemInstance CreateLightRefreshChoice(AbstractMenuInstance gameMenu)
        {
            var item = CreateToggleChoice(gameMenu, "LIGHT_REFRESH", Constants.IniNames.LightRefresh);
            item.SetText(0, _localizationService.GetText("menuitem.lightRefresh.value"));
            return item;
        }

        /// <summary>
        /// Dynamic shadows (Core, SkyService): off, hard, medium, soft - slower PCs pick hard or off.
        /// </summary>
        private MutableMenuItemInstance CreateShadowsChoice(AbstractMenuInstance gameMenu)
        {
            var item = CreateToggleChoice(gameMenu, "SHADOWS", Constants.IniNames.Shadows,
                Constants.IniNames.ShadowsDefaultValue);
            item.SetText(0, _localizationService.GetText("menuitem.shadows.value"));
            return item;
        }

        /// <summary>
        /// How many lamps/fires cast shadows and how far (Core, StationaryLightsService) - slower PCs slide it down.
        /// </summary>
        private AbstractMenuItemInstance CreateShadowRangeSlider(AbstractMenuInstance gameMenu)
        {
            var mouseSlider = gameMenu.FindMenuItem("MENUITEM_MSENSITIVITY_SLIDER", out _);
            var slider = new MutableMenuItemInstance("MENUITEM_GOTHIC_OPT_VR_IMMERSION_SHADOW_RANGE_SLIDER",
                mouseSlider);

            slider.SetUserFloat(0, VRConstants.SmoothRotationSettingAmount); // Steps.
            slider.SetUserFloat(3, Constants.IniNames.ShadowRangeDefaultValue);
            slider.OnChgSetOption = Constants.IniNames.ShadowRange;
            slider.OnChgSetOptionSection = VRConstants.IniSectionImmersion;

            return slider;
        }

        private AbstractMenuItemInstance CreateHitNumbersSizeSlider(AbstractMenuInstance gameMenu)
        {
            var mouseSlider = FindSliderTemplate(gameMenu);
            var slider = new MutableMenuItemInstance("MENUITEM_GOTHIC_OPT_VR_IMMERSION_HIT_NUMBERS_SIZE_SLIDER",
                mouseSlider);

            slider.SetUserFloat(0, VRConstants.SmoothRotationSettingAmount); // Steps.
            // Default = smallest. AbstractMenu turns a default of exactly 0 into 1 (full), hence the tiny value.
            slider.SetUserFloat(3, 0.0001f);
            slider.OnChgSetOption = Constants.IniNames.HitNumbersSize;
            slider.OnChgSetOptionSection = VRConstants.IniSectionImmersion;

            return slider;
        }

        /// <summary>
        /// Our rows in one of Gothic's option pages, among its own rows at their script positions: each takes the next
        /// row whose label and value VR disables (DisableGothicMenuSettings), those two leave the page, else it goes
        /// one row below the last. Rows were fixed at MENU_START_Y + n * MENU_DY before, on top of the page's own
        /// rows: G2 places them 550 apart, The Chronicles Of Myrtana (Gothic 2 mod) 775 apart from y 800 with rows
        /// of its own (animated windows, item swell), so their texts were drawn over each other.
        /// </summary>
        private void AddGameMenuRows(AbstractMenuInstance menu,
            params (AbstractMenuItemInstance label, AbstractMenuItemInstance value)[] rows)
        {
            PlaceGameMenuRows(menu, _vmService.DisabledGothicMenuSettings, _vmService.MenuStartY, _vmService.MenuDY,
                rows);
        }

        /// <inheritdoc cref="AddGameMenuRows"/>
        public static void PlaceGameMenuRows(AbstractMenuInstance menu, IReadOnlyCollection<string> disabled,
            int menuStartY, int menuDY, params (AbstractMenuItemInstance label, AbstractMenuItemInstance value)[] rows)
        {
            var pageRows = GetOptionRows(menu);
            var freeRows = new Queue<(AbstractMenuItemInstance label, AbstractMenuItemInstance value)>(pageRows.Where(
                row => disabled.Contains(row.label.Name) && disabled.Contains(row.value.Name)));
            var rowPitch = GetRowPitch(pageRows, menuDY);
            var nextRowY = pageRows.Count > 0 ? pageRows[^1].label.PosY + rowPitch : menuStartY;

            foreach (var (label, value) in rows)
            {
                // The value's height in its row, like the template's (G2: MENU_CHOICE_YPLUS below the label).
                var valueOffsetY = value.PosY - label.PosY;
                int index;
                if (freeRows.TryDequeue(out var freeRow))
                {
                    label.PosY = freeRow.label.PosY;
                    index = Mathf.Min(menu.Items.IndexOf(freeRow.label), menu.Items.IndexOf(freeRow.value));
                    menu.Items.Remove(freeRow.label);
                    menu.Items.Remove(freeRow.value);
                    Logger.Log($"[Menu] {menu.Name}: {label.Name} takes the row of {freeRow.label.Name} (y " +
                               $"{label.PosY}), which VR doesn't use.", LogCat.Ui);
                }
                else
                {
                    label.PosY = nextRowY;
                    nextRowY += rowPitch;
                    menu.FindMenuItem("MENUITEM_GAME_BACK", out index);
                    if (index < 0)
                        index = menu.Items.Count;
                    Logger.Log($"[Menu] {menu.Name}: no row VR doesn't use left - {label.Name} goes below the " +
                               $"page's rows (y {label.PosY}).", LogCat.Ui);
                }

                value.PosY = label.PosY + valueOffsetY;
                menu.Items.Insert(index, value);
                menu.Items.Insert(index, label);
            }
        }

        /// <summary>
        /// A page's option rows, top to bottom: each choicebox or slider with its label, the closest item left of it
        /// whose box holds the value's top.
        /// </summary>
        public static List<(AbstractMenuItemInstance label, AbstractMenuItemInstance value)> GetOptionRows(
            AbstractMenuInstance menu)
        {
            var rows = new List<(AbstractMenuItemInstance label, AbstractMenuItemInstance value)>();
            foreach (var value in menu.Items.Where(IsOptionValue))
            {
                var label = menu.Items
                    .Where(item => !IsOptionValue(item) && item.PosX < value.PosX && item.PosY <= value.PosY &&
                                   value.PosY < item.PosY + item.DimY)
                    .OrderByDescending(item => item.PosY)
                    .FirstOrDefault();
                if (label != null)
                    rows.Add((label, value));
            }

            return rows.OrderBy(row => row.label.PosY).ToList();
        }

        public static bool IsOptionValue(AbstractMenuItemInstance item)
        {
            return item.MenuItemType is MenuItemType.ChoiceBox or MenuItemType.Slider;
        }

        /// <summary>
        /// The smallest distance between two of the page's rows, MENU_DY without rows.
        /// </summary>
        private static int GetRowPitch(List<(AbstractMenuItemInstance label, AbstractMenuItemInstance value)> rows,
            int menuDY)
        {
            var pitch = int.MaxValue;
            for (var i = 1; i < rows.Count; i++)
            {
                var distance = rows[i].label.PosY - rows[i - 1].label.PosY;
                if (distance > 0)
                    pitch = Mathf.Min(pitch, distance);
            }

            return pitch == int.MaxValue ? menuDY : pitch;
        }

        private static AbstractMenuItemInstance FindSliderTemplate(AbstractMenuInstance gameMenu)
        {
            return FindTemplate(gameMenu, _sliderTemplateName);
        }

        private static AbstractMenuItemInstance FindHeadlineTemplate(AbstractMenuInstance gameMenu)
        {
            return FindTemplate(gameMenu, _headlineTemplateNames);
        }

        /// <summary>
        /// A Gothic menu item our VR options copy their look and position from: in the game menu, else anywhere in
        /// the menus - The Chronicles Of Myrtana (Gothic 2 mod) have the mouse sensitivity slider in MENU_OPT_MOUSE.
        /// Without it the copies had no type and no size: the VR pages' sliders were missing, their rows spanned the
        /// whole menu and pushed the page arrows off the board.
        /// </summary>
        public static AbstractMenuItemInstance FindTemplate(AbstractMenuInstance gameMenu, params string[] itemNames)
        {
            foreach (var itemName in itemNames)
            {
                var item = gameMenu.FindMenuItem(itemName, out _) ??
                           gameMenu.GetRootMenu().FindMenuItemRecursive(itemName);
                if (item != null)
                    return item;
            }

            Logger.LogWarningOnce($"Menu.Template.{itemNames[0]}",
                $"[Menu] None of {string.Join(", ", itemNames)} in the game's menus - the VR options copying it get " +
                "no look of their own (logged once).", LogCat.Ui);
            return null;
        }

        private MutableMenuInstance CreateAccessibilityMenu(AbstractMenuInstance mainMenu)
        {
            // Find MENU_OPT_AUDIO menu item to overwrite
            var controlsMenuParent = mainMenu.FindMenuRecursive("MENU_OPT_AUDIO")!.Parent;
            var controlsMenuItem = controlsMenuParent.FindMenuItem("MENUITEM_OPT_CONTROLS", out var controlsItemIndex);
            
            // Create empty menu
            var vrAccessibilityMenu = new MutableMenuInstance("MENU_GOTHIC_OPT_VR_ACCESSIBILITY", controlsMenuParent);
            
            // Create menu item and replace it where >Keyboard< settings are normally
            var vrAccessibilityMenuItem = new MutableMenuItemInstance("MENUITEM_GOTHIC_OPT_VR_ACCESSIBILITY", controlsMenuItem);
            controlsMenuParent.ReplaceItemAt(controlsItemIndex, vrAccessibilityMenuItem);

            // Add some setting
            vrAccessibilityMenuItem.SetText(0, _localizationService.GetText("menuitem.vr_accessibility"));
            vrAccessibilityMenuItem.SetOnSelAction(0, MenuItemSelectAction.StartMenu);
            vrAccessibilityMenuItem.SetOnSelActionS(0, "MENU_GOTHIC_OPT_VR_ACCESSIBILITY");
            vrAccessibilityMenuItem.MenuInstance = vrAccessibilityMenu;

            return vrAccessibilityMenu;
        }

        private MutableMenuItemInstance CreateAccessibilityHeadline(AbstractMenuInstance gameMenu)
        {
            var gameHeadline = FindHeadlineTemplate(gameMenu);
            var vrHeadline = new MutableMenuItemInstance("MENUITEM_GOTHIC_OPT_VR_ACCESSIBILITY_HEADLINE", gameHeadline);
            vrHeadline.SetText(0, _localizationService.GetText("menuitem.vr_accessibility.headline"));
            
            return vrHeadline;
        }
        
        private AbstractMenuItemInstance CreateSitStandChoicebox(AbstractMenuInstance gameMenu)
        {
            var subtitlesLabel = gameMenu.FindMenuItem("MENUITEM_GAME_SUB_TITLES", out _);
            var sitStandLabel= new MutableMenuItemInstance("MENUITEM_GOTHIC_OPT_VR_ACCESSIBILITY_SIT_STAND", subtitlesLabel);
            
            
            sitStandLabel.SetText(0, _localizationService.GetText("menuitem.sitStand.label"));
            sitStandLabel.SetText(1, _localizationService.GetText("menuitem.sitStand.description"));
            
            return sitStandLabel;
        }

        private AbstractMenuItemInstance CreateSitStandLabel(AbstractMenuInstance gameMenu)
        {
            var subtitlesChoice = gameMenu.FindMenuItem("MENUITEM_GAME_SUB_TITLES_CHOICE", out _);
            var sitStandSetting = new MutableMenuItemInstance("MENUITEM_GOTHIC_OPT_VR_ACCESSIBILITY_SIT_STAND_CHOICE", subtitlesChoice);

            sitStandSetting.SetUserFloat(3, (int)VrSitStand.PlayerHeight); // Default value if no INI value exists.

            sitStandSetting.SetText(0, _localizationService.GetText("menuitem.sitStand.value"));
            sitStandSetting.OnChgSetOption = VRConstants.IniNames.SitStand;
            sitStandSetting.OnChgSetOptionSection = VRConstants.IniSectionAccessibility;
            
            return sitStandSetting;
        }

        private AbstractMenuItemInstance CreateHeightOffsetLabel(AbstractMenuInstance gameMenu)
        {
            var subtitlesLabel = gameMenu.FindMenuItem("MENUITEM_GAME_SUB_TITLES", out _);
            var heightOffsetLabel =
                new MutableMenuItemInstance("MENUITEM_GOTHIC_OPT_VR_ACCESSIBILITY_HEIGHT_OFFSET", subtitlesLabel);

            heightOffsetLabel.SetText(0, _localizationService.GetText("menuitem.heightOffset.label"));
            heightOffsetLabel.SetText(1, _localizationService.GetText("menuitem.heightOffset.description"));

            return heightOffsetLabel;
        }

        private AbstractMenuItemInstance CreateHeightOffsetSlider(AbstractMenuInstance gameMenu)
        {
            var mouseSlider = FindSliderTemplate(gameMenu);
            var heightOffsetSetting =
                new MutableMenuItemInstance("MENUITEM_GOTHIC_OPT_VR_ACCESSIBILITY_HEIGHT_OFFSET_SLIDER", mouseSlider);

            // Default value if no INI value exists. Middle == no offset.
            heightOffsetSetting.SetUserFloat(3, VRConstants.HeightOffsetDefaultValue);

            heightOffsetSetting.SetUserFloat(0, VRConstants.HeightOffsetSettingAmount);
            heightOffsetSetting.OnChgSetOption = VRConstants.IniNames.HeightOffset;
            heightOffsetSetting.OnChgSetOptionSection = VRConstants.IniSectionAccessibility;
            // Moving the view on every step moved the player away from the slider they were holding.
            heightOffsetSetting.IsAppliedOnRelease = true;

            return heightOffsetSetting;
        }

        private AbstractMenuItemInstance CreateFavoritesRingZoomLabel(AbstractMenuInstance gameMenu)
        {
            var subtitlesLabel = gameMenu.FindMenuItem("MENUITEM_GAME_SUB_TITLES", out _);
            var zoomLabel =
                new MutableMenuItemInstance("MENUITEM_GOTHIC_OPT_VR_ACCESSIBILITY_FAVORITES_RING_ZOOM", subtitlesLabel);

            zoomLabel.SetText(0, _localizationService.GetText("menuitem.favoritesRingZoom.label"));
            zoomLabel.SetText(1, _localizationService.GetText("menuitem.favoritesRingZoom.description"));

            return zoomLabel;
        }

        private AbstractMenuItemInstance CreateFavoritesRingZoomSlider(AbstractMenuInstance gameMenu)
        {
            var mouseSlider = FindSliderTemplate(gameMenu);
            var zoomSetting = new MutableMenuItemInstance(
                "MENUITEM_GOTHIC_OPT_VR_ACCESSIBILITY_FAVORITES_RING_ZOOM_SLIDER", mouseSlider);

            // Default value if no INI value exists: the slider's 0...1 of the normal size.
            zoomSetting.SetUserFloat(3, VRConstants.FavoritesRing.ZoomToIni(VRConstants.FavoritesRingZoomDefaultValue));
            zoomSetting.SetUserFloat(0, VRConstants.FavoritesRingZoomSettingAmount);
            zoomSetting.OnChgSetOption = VRConstants.IniNames.FavoritesRingZoom;
            zoomSetting.OnChgSetOptionSection = VRConstants.IniSectionAccessibility;

            return zoomSetting;
        }

        private AbstractMenuItemInstance CreateMoveDirectionLabel(AbstractMenuInstance gameMenu)
        {
            var subtitlesLabel = gameMenu.FindMenuItem("MENUITEM_GAME_SUB_TITLES", out _);
            var moveDirectionLabel= new MutableMenuItemInstance("MENUITEM_GOTHIC_OPT_VR_ACCESSIBILITY_MOVE_DIRECTION", subtitlesLabel);
            
            
            moveDirectionLabel.SetText(0, _localizationService.GetText("menuitem.moveDirection.label"));
            moveDirectionLabel.SetText(1, _localizationService.GetText("menuitem.moveDirection.description"));
            
            return moveDirectionLabel;
        }
        
        private AbstractMenuItemInstance CreateMoveDirectionChoicebox(AbstractMenuInstance gameMenu)
        {
            var subtitlesChoice = gameMenu.FindMenuItem("MENUITEM_GAME_SUB_TITLES_CHOICE", out _);
            var moveDirectionSetting = new MutableMenuItemInstance("MENUITEM_GOTHIC_OPT_VR_ACCESSIBILITY_MOVE_DIRECTION_CHOICE", subtitlesChoice);

            moveDirectionSetting.SetText(0, _localizationService.GetText("menuitem.moveDirection.value"));
            moveDirectionSetting.OnChgSetOption = VRConstants.IniNames.MoveDirection;
            moveDirectionSetting.OnChgSetOptionSection = VRConstants.IniSectionAccessibility;
            
            return moveDirectionSetting;
        }
        
        private AbstractMenuItemInstance CreateRotationTypeLabel(AbstractMenuInstance gameMenu)
        {
            var subtitlesLabel = gameMenu.FindMenuItem("MENUITEM_GAME_SUB_TITLES", out _);
            var rotationTypeLabel= new MutableMenuItemInstance("MENUITEM_GOTHIC_OPT_VR_ACCESSIBILITY_ROTATION_TYPE", subtitlesLabel);
            
            
            rotationTypeLabel.SetText(0, _localizationService.GetText("menuitem.rotationType.label"));
            rotationTypeLabel.SetText(1, _localizationService.GetText("menuitem.rotationType.description"));
            
            return rotationTypeLabel;
        }

        private AbstractMenuItemInstance CreateRotationTypeChoicebox(AbstractMenuInstance gameMenu)
        {
            var subtitlesChoice = gameMenu.FindMenuItem("MENUITEM_GAME_SUB_TITLES_CHOICE", out _);
            var rotationTypeSetting = new MutableMenuItemInstance("MENUITEM_GOTHIC_OPT_VR_ACCESSIBILITY_ROTATION_TYPE_CHOICE", subtitlesChoice);

            rotationTypeSetting.SetUserFloat(3, (int)VrTurnType.Snap); // Default value if no INI value exists.

            rotationTypeSetting.SetText(0, _localizationService.GetText("menuitem.rotationType.value"));
            rotationTypeSetting.OnChgSetOption = VRConstants.IniNames.RotationType;
            rotationTypeSetting.OnChgSetOptionSection = VRConstants.IniSectionAccessibility;
            
            return rotationTypeSetting;
        }

        private AbstractMenuItemInstance CreateSmoothRotationSpeedLabel(AbstractMenuInstance gameMenu)
        {
            var subtitlesLabel = gameMenu.FindMenuItem("MENUITEM_GAME_SUB_TITLES", out _);
            var smoothRotationLabel= new MutableMenuItemInstance("MENUITEM_GOTHIC_OPT_VR_ACCESSIBILITY_SMOOTH_ROTATION", subtitlesLabel);
            
            
            smoothRotationLabel.SetText(0, _localizationService.GetText("menuitem.smoothRotation.label"));
            smoothRotationLabel.SetText(1, _localizationService.GetText("menuitem.smoothRotation.description"));
            
            return smoothRotationLabel;
        }
        
        private AbstractMenuItemInstance CreateSmoothRotationSpeedSlider(AbstractMenuInstance gameMenu)
        {
            var mouseSlider = FindSliderTemplate(gameMenu);
            var smoothRotationSetting = new MutableMenuItemInstance("MENUITEM_GOTHIC_OPT_VR_ACCESSIBILITY_SMOOTH_ROTATION_SLIDER", mouseSlider);

            smoothRotationSetting.SetUserFloat(3, VRConstants.SmoothRotationDefaultValue); // Default value if no INI value exists.

            smoothRotationSetting.SetUserFloat(0, VRConstants.SmoothRotationSettingAmount);
            smoothRotationSetting.OnChgSetOption = VRConstants.IniNames.SmoothRotationSpeed;
            smoothRotationSetting.OnChgSetOptionSection = VRConstants.IniSectionAccessibility;
            
            return smoothRotationSetting;
        }
        
        private AbstractMenuItemInstance CreateSnapRotationLabel(AbstractMenuInstance gameMenu)
        {
            var subtitlesLabel = gameMenu.FindMenuItem("MENUITEM_GAME_SUB_TITLES", out _);
            var smoothRotationLabel= new MutableMenuItemInstance("MENUITEM_GOTHIC_OPT_VR_ACCESSIBILITY_SNAP_ROTATION", subtitlesLabel);
            
            
            smoothRotationLabel.SetText(0, _localizationService.GetText("menuitem.snapRotation.label"));
            smoothRotationLabel.SetText(1, _localizationService.GetText("menuitem.snapRotation.description"));
            
            return smoothRotationLabel;
        }
        
        private AbstractMenuItemInstance CreateSnapRotationChoicebox(AbstractMenuInstance gameMenu)
        {
            var subtitlesChoice = gameMenu.FindMenuItem("MENUITEM_GAME_SUB_TITLES_CHOICE", out _);
            var snapRotationSetting = new MutableMenuItemInstance("MENUITEM_GOTHIC_OPT_VR_ACCESSIBILITY_SNAP_ROTATION_CHOICE", subtitlesChoice);

            snapRotationSetting.SetUserFloat(3, VRConstants.SnapRotationDefaultValue); // Default value if no INI value exists.

            snapRotationSetting.SetText(0, _localizationService.GetText("menuitem.snapRotation.value"));
            snapRotationSetting.OnChgSetOption = VRConstants.IniNames.SnapRotationAmount;
            snapRotationSetting.OnChgSetOptionSection = VRConstants.IniSectionAccessibility;
            
            return snapRotationSetting;
        }

        private MutableMenuItemInstance CreateSmoothSpectatorLabel(AbstractMenuInstance gameMenu)
        {
            var subtitlesLabel = gameMenu.FindMenuItem("MENUITEM_GAME_SUB_TITLES", out _);
            var smoothingLabel= new MutableMenuItemInstance("MENUITEM_GOTHIC_OPT_VR_ACCESSIBILITY_SMOOTHSPECTATOR", subtitlesLabel);
            
            
            smoothingLabel.SetText(0, _localizationService.GetText("menuitem.smooth.label"));
            smoothingLabel.SetText(1, _localizationService.GetText("menuitem.smooth.description"));
            
            return smoothingLabel;
        }
        
        private MutableMenuItemInstance CreateSmoothSpectatorChoicebox(AbstractMenuInstance gameMenu)
        {
            var subtitlesChoice = gameMenu.FindMenuItem("MENUITEM_GAME_SUB_TITLES_CHOICE", out _);
            var smoothingSetting = new MutableMenuItemInstance("MENUITEM_GOTHIC_OPT_VR_ACCESSIBILITY_SMOOTHSPECTATOR_CHOICE", subtitlesChoice);

            smoothingSetting.SetText(0, _localizationService.GetText("menuitem.smooth.value"));
            smoothingSetting.OnChgSetOption = VRConstants.IniNames.SmoothSpectator;
            smoothingSetting.OnChgSetOptionSection = VRConstants.IniSectionAccessibility;
            
            return smoothingSetting;
        }

        private MutableMenuItemInstance CreateAccessibilityBackButton(AbstractMenuInstance mainMenu)
        {
            // A mod can rename/restructure MENU_OPT_GRAPHICS itself (not just items inside it) — both
            // lookups fall back to null, and MutableMenuItemInstance/the text below already tolerate that.
            var someOptionsMenu = mainMenu.FindMenuRecursive("MENU_OPT_GRAPHICS");
            var backButtonReference = someOptionsMenu?.FindMenuItem("MENUITEM_GRA_BACK", out _);
            var backButton = new MutableMenuItemInstance("MENU_GOTHIC_OPT_VR_ACCESSIBILITY_BACK", backButtonReference);

            backButton.SetText(0, backButtonReference?.GetText(0) ?? "BACK");
            backButton.SetOnSelAction(0, MenuItemSelectAction.Back);

            return backButton;
        }
        
        
        
        private MutableMenuInstance CreateImmersionMenu(AbstractMenuInstance mainMenu)
        {
            // Find MENU_OPT_AUDIO --> PERF menu item to overwrite
            var optMenuParent = mainMenu.FindMenuRecursive("MENU_OPT_AUDIO")!.Parent;
            var referenceItemMenu = optMenuParent.FindMenuItem("MENUITEM_PERF", out var referenceItemIndex);
            var replace = true;
            
            // e.g., on russian language
            if (referenceItemMenu == null)
            {
                replace = false;
                referenceItemMenu = optMenuParent.FindMenuItem("MENUITEM_GOTHIC_OPT_VR_ACCESSIBILITY", out referenceItemIndex);
            }
            
            // Create empty menu
            var vrImmersionMenu = new MutableMenuInstance("MENU_GOTHIC_OPT_VR_IMMERSION", optMenuParent);
            
            // Create menu item and replace it where >Keyboard< settings are normally
            var vrImmersionMenuItem = new MutableMenuItemInstance("MENUITEM_GOTHIC_OPT_VR_IMMERSION", referenceItemMenu);

            if (replace)
            {
                optMenuParent.ReplaceItemAt(referenceItemIndex, vrImmersionMenuItem);
            }
            // Calculate posY based on other 2 elements' diff and use it.
            else
            {
                var optVideoItem = optMenuParent.FindMenuItem("MENUITEM_OPT_VIDEO", out _);
                var optAudioItem = optMenuParent.FindMenuItem("MENUITEM_OPT_AUDIO", out _);

                // A mod can rename/restructure these too — fall back to no offset (item keeps the
                // position it cloned from referenceItemMenu) rather than crashing menu init.
                if (optVideoItem != null && optAudioItem != null)
                    vrImmersionMenuItem.PosY += optAudioItem.PosY - optVideoItem.PosY;

                optMenuParent.Items.Add(vrImmersionMenuItem);
            }
            
            // Add some setting
            vrImmersionMenuItem.SetText(0, _localizationService.GetText("menuitem.vr_immersion"));
            vrImmersionMenuItem.SetOnSelAction(0, MenuItemSelectAction.StartMenu);
            vrImmersionMenuItem.SetOnSelActionS(0, "MENU_GOTHIC_OPT_VR_IMMERSION");
            vrImmersionMenuItem.MenuInstance = vrImmersionMenu;

            return vrImmersionMenu;
        }
        
        private MutableMenuItemInstance CreateImmersionHeadline(AbstractMenuInstance gameMenu)
        {
            var gameHeadline = FindHeadlineTemplate(gameMenu);
            var vrHeadline = new MutableMenuItemInstance("MENUITEM_GOTHIC_OPT_VR_IMMERSION_HEADLINE", gameHeadline);
            vrHeadline.SetText(0, _localizationService.GetText("menuitem.vr_immersion.headline"));
            
            return vrHeadline;
        }
        
        private AbstractMenuItemInstance CreateMicrophoneLabel(AbstractMenuInstance gameMenu)
        {
            var subtitlesLabel = gameMenu.FindMenuItem("MENUITEM_GAME_SUB_TITLES", out _);
            var microphoneLabel= new MutableMenuItemInstance("MENUITEM_GOTHIC_OPT_VR_IMMERSION_MICROPHONE", subtitlesLabel);
            
            
            microphoneLabel.SetText(0, _localizationService.GetText("menuitem.microphone.label"));
            microphoneLabel.SetText(1, _localizationService.GetText("menuitem.microphone.description"));
            
            return microphoneLabel;
        }
        
        private AbstractMenuItemInstance CreateMicrophoneChoice(AbstractMenuInstance gameMenu)
        {
            var subtitlesChoice = gameMenu.FindMenuItem("MENUITEM_GAME_SUB_TITLES_CHOICE", out _);
            var microphoneSetting = new MutableMenuItemInstance("MENUITEM_GOTHIC_OPT_VR_IMMERSION_MICROPHONE_CHOICE", subtitlesChoice);

            microphoneSetting.SetUserFloat(3, 0); // Default value if no INI value exists.

            microphoneSetting.SetText(0, GetMicrophoneList());
            microphoneSetting.OnChgSetOption = VRConstants.IniNames.Microphone;
            microphoneSetting.OnChgSetOptionSection = VRConstants.IniSectionImmersion;
            
            return microphoneSetting;
        }

        /// <summary>
        /// Label of an option, styled like the game menu's subtitles option. Texts: menuitem.{textKey}.label and
        /// .description.
        /// </summary>
        private MutableMenuItemInstance CreateOptionLabel(AbstractMenuInstance gameMenu, string itemName,
            string textKey)
        {
            var subtitlesLabel = gameMenu.FindMenuItem("MENUITEM_GAME_SUB_TITLES", out _);
            var label = new MutableMenuItemInstance(itemName, subtitlesLabel);

            label.SetText(0, _localizationService.GetText($"menuitem.{textKey}.label"));
            label.SetText(1, _localizationService.GetText($"menuitem.{textKey}.description"));

            return label;
        }

        /// <summary>
        /// Choicebox of an option (itemName + "_CHOICE"), styled like the game menu's subtitles choice, stored in
        /// Gothic.ini [iniSection] iniKey. Choices: menuitem.{textKey}.value ("a|b|c").
        /// </summary>
        private MutableMenuItemInstance CreateOptionChoice(AbstractMenuInstance gameMenu, string itemName,
            string textKey, string iniKey, string iniSection, float defaultValue)
        {
            var subtitlesChoice = gameMenu.FindMenuItem("MENUITEM_GAME_SUB_TITLES_CHOICE", out _);
            var choice = new MutableMenuItemInstance($"{itemName}_CHOICE", subtitlesChoice);

            choice.SetUserFloat(3, defaultValue); // Default value if no INI value exists.

            choice.SetText(0, _localizationService.GetText($"menuitem.{textKey}.value"));
            choice.OnChgSetOption = iniKey;
            choice.OnChgSetOptionSection = iniSection;

            return choice;
        }

        private string GetMicrophoneList()
        {
            var result = new List<string>();
            result.Add(_localizationService.GetText("menuitem.microphone.none_value"));
            result.AddRange(Microphone.devices);
            result = result.Select(i => i.Length > 15 ? i.Substring(0, 12) + "..." : i).ToList();

            return string.Join("|", result);
        }
        
        private MutableMenuItemInstance CreateImmersionBackButton(AbstractMenuInstance mainMenu)
        {
            var someOptionsMenu = mainMenu.FindMenuRecursive("MENU_OPT_GRAPHICS");
            var backButtonReference = someOptionsMenu?.FindMenuItem("MENUITEM_GRA_BACK", out _);
            var backButton = new MutableMenuItemInstance("MENU_GOTHIC_OPT_VR_IMMERSION_BACK", backButtonReference);

            backButton.SetText(0, backButtonReference?.GetText(0) ?? "BACK");
            backButton.SetOnSelAction(0, MenuItemSelectAction.Back);

            return backButton;
        }
    }
}
