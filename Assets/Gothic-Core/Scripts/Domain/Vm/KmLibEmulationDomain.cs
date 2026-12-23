using System;
using System.Collections.Generic;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Container;
using Gothic.Core.Services;
using Gothic.Core.Services.Config;
using Reflex.Attributes;
using ZenKit;
using ZenKit.Daedalus;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Vm
{
    /// <summary>
    /// The Chronicles Of Myrtana 2.0 (a Gothic 2 mod) ships KmLib.dll, a native library its scripts call by machine
    /// code. Everything we do in its place is decided here, from one marker symbol (KMLIB_INITIALIZEGAMESTART):
    /// - its native functions (music, Steam) are stubbed by VmIkarusLeGoDomain, the music is MusicDomain's - also the
    ///   scripts' music override (Music_OverrideTrack, Music_DisableOverride);
    /// - the menu of the running game is MENU_GAME (MenuHandler asks through VmExternalService);
    /// - KmLib calls KM_PerFrame every frame, which runs the quest and random event managers -
    ///   VmLeGoFrameFunctionsDomain schedules them;
    /// - its information manager: an open dialog sets ZSTALKBUGFIX2 (OnDialogOpened);
    /// - its [GAME] options (MENU_OPT_GAME_PAGE2): defaults and the ones VR can't use (ApplyOptionDefaults);
    /// - our option for its variables, around the global scripts (OnGlobalScriptsRunning);
    /// - an item's description function (C_ITEM.magic) before it is shown (RefreshItemDescription);
    /// - the telekinesis cast on a puzzle item (TryTelekinesisScriptTrigger).
    /// One per Gothic VM, owned by VmExternalService.
    /// </summary>
    public class KmLibEmulationDomain
    {
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly ConfigService _configService;

        private const string _marker = "KMLIB_INITIALIZEGAMESTART";
        private static readonly string[] _nativeFunctions =
        {
            "KMLIB_INITIALIZEMENU", "KMLIB_INITIALIZEGAMESTART", "KMLIB_INITIALIZEALWAYS"
        };
        private const string _inGameMenuName = "MENU_GAME";
        // KM_PerFrame runs these two (after checks of engine fields we don't have). 1.x scheduled its quest event
        // manager as a FrameFunction itself and has no KM_PerFrame.
        private const string _perFrameFunction = "KM_PERFRAME";
        private static readonly string[] _perFrameFunctionNames = { "QUESTSEVENTSMANAGER", "RANDOMEVENTSMANAGER" };
        private const string _informationManagerFlag = "ZSTALKBUGFIX2";
        // The scripts' functions around KmLib's MusicSystem_OverrideTrack / MusicSystem_DisableTrackOverride and the
        // track they keep for a loaded game (INIT_MusicSystem_Always plays it again).
        public const string MusicOverrideFunction = "MUSIC_OVERRIDETRACK";
        public const string MusicDisableOverrideFunction = "MUSIC_DISABLEOVERRIDE";
        private const string _musicCurrentOverride = "MUSIC_CURRENTOVERRIDE";

        private const string _optionSection = "GAME";
        // Written when Gothic.ini has no value yet (a player's choice stays): the hint on unread documents, the summon's
        // health bar, vomiting after bad food and "(Niespróbowane)" on untasted dishes - on for immersion. The scripts
        // set the first three to 1 themselves when missing (INIT_*_ALWAYS), the food one never (INIT_FOODBONUS_ALWAYS
        // isn't called).
        private static readonly string[] _defaultOnOptions =
        {
            "showUnreadDocsIndicator", "showSummonUI", "showEnableVomit", "showFoodBonus"
        };
        // Gothic 1 controls, Gothic 1 inventory categories and the inverted look-around camera: keyboard and engine
        // inventory features VR doesn't have. The scripts always read them as off (MEM_GetGothOpt), the file keeps
        // the value for the original game. Their menu items are disabled (VmService).
        private static readonly Dictionary<string, string> _forcedOptions = new()
        {
            { "useGothic1Controls", "0" }, { "invCatG1Mode", "0" }, { "camLookaroundInverse", "0" }
        };

        /// <summary>
        /// Our option (Gothic.ini [GAME], 1 = on, off by default): the mod's "advanced enemy behaviour"
        /// (HARDCORE_RANDOMFAI) without its other Hardcore parts - every enemy changes its fight tactic each 10 % of
        /// hit points it loses, humans get the special combos (kicks), monsters their own side attacks (the
        /// *_NOTHARDCORE overlays stay off). Off: the mod's difficulty decides, like in the original game.
        /// </summary>
        public const string AdvancedEnemyBehaviourOption = "kmAdvancedEnemyBehaviour";
        private const string _randomFaiVariable = "HARDCORE_RANDOMFAI";

        // Its Spell_Logic_Telekinesis asks this function about the focused item. True: the item is a puzzle's switch
        // (MG101's cart and brick, Q514's lever, ...) - the script removed it and fired the puzzle, nothing flies.
        private const string _telekinesisTriggerFunction = "TELEKINESIS_ISTRIGGERITEM";

        private readonly List<int> _perFrameFunctions = new();
        // The flag is set at every dialog - its log once per game (one VM) is enough for a build log.
        private bool _isInformationManagerFlagLogged;

        public bool IsKmLib { get; private set; }

        /// <summary>
        /// The mod's menu for the running game, null for every other game.
        /// </summary>
        public string InGameMenuName => IsKmLib ? _inGameMenuName : null;

        /// <summary>
        /// KmLib.dll's functions the scripts declare, stubbed (a missing one is skipped).
        /// </summary>
        public IReadOnlyList<string> NativeFunctions => _nativeFunctions;

        /// <summary>
        /// Symbol indices of the functions KmLib runs every frame (KM_PerFrame), on game time. Empty without KmLib.
        /// </summary>
        public IReadOnlyList<int> PerFrameFunctions => _perFrameFunctions;

        /// <summary>
        /// After the Gothic VM is loaded.
        /// </summary>
        public void Init()
        {
            var vm = _gameStateService.GothicVm;
            IsKmLib = vm.GetSymbolByName(_marker) != null;
            if (!IsKmLib)
                return;

            Logger.Log("[KmLib] The scripts use KmLib.dll (The Chronicles Of Myrtana) - its natives are emulated.",
                LogCat.ZenKit);
            GlobalEventDispatcher.DialogOpened.AddListener(OnDialogOpened);
            GlobalEventDispatcher.DialogStartRefused.AddListener(OnDialogStartRefused);
            GlobalEventDispatcher.StartupGlobalCalled.AddListener(OnGlobalScriptsRunning);
            GlobalEventDispatcher.InitGlobalCalling.AddListener(OnGlobalScriptsRunning);
            ApplyOptionDefaults();

            if (vm.GetSymbolByName(_perFrameFunction) == null)
                return;
            foreach (var name in _perFrameFunctionNames)
            {
                var function = vm.GetSymbolByName(name);
                if (function is { Type: DaedalusDataType.Function, Size: 0 })
                    _perFrameFunctions.Add(function.Index);
                else
                    Logger.LogWarning($"[KmLib] KM_PerFrame: {name} not found - not run.", LogCat.ZenKit);
            }
        }

        /// <summary>
        /// The value MEM_GetGothOpt gives the scripts instead of Gothic.ini's, for options VR can't use.
        /// </summary>
        public bool TryGetForcedOption(string key, out string value)
        {
            value = null;
            return IsKmLib && key != null && _forcedOptions.TryGetValue(key, out value);
        }

        /// <summary>
        /// The mod's engine side calls an item's C_ITEM.magic - a description function (DESCP_*) - before its
        /// inventory shows the item: it sets ITEM.description and text rows from game state, e.g. " (Niespróbowane)"
        /// on a dish not tasted yet (showFoodBonus, MEAL_*_CHECKBONUS) or " (Poznany)" on a known recipe. Without it
        /// the description stayed the one of the instance constructor.
        /// </summary>
        public void RefreshItemDescription(ItemInstance item)
        {
            if (!IsKmLib || item == null || item.Magic <= 0)
                return;

            var vm = _gameStateService.GothicVm;
            var function = vm.GetSymbolByIndex(item.Magic);
            if (function is not { Type: DaedalusDataType.Function, Size: 0 })
                return;

            var oldItem = vm.GlobalItem;
            vm.GlobalItem = item;
            try
            {
                vm.Call(function.Index);
            }
            finally
            {
                vm.GlobalItem = oldItem;
            }
        }

        /// <summary>
        /// Like the engine's cast with the item in focus: the mod's Spell_Logic_Telekinesis calls
        /// TELEKINESIS_ISTRIGGERITEM with the focused item's instance. VR's pull skips Daedalus, so the item a hand
        /// hovers goes there before it's pulled - Q514's lever had no other way to work. Decided by the function: a
        /// game without it has no puzzle items.
        /// </summary>
        /// <returns>True if the script took the item as a puzzle switch (it removed the item and fired the puzzle).
        /// </returns>
        public bool TryTelekinesisScriptTrigger(VobContainer item)
        {
            var vm = _gameStateService.GothicVm;
            var function = vm?.GetSymbolByName(_telekinesisTriggerFunction);
            if (function is not { Type: DaedalusDataType.Function, Size: 1 })
                return false;

            var itemVob = item?.VobAs<IItem>();
            var instance = itemVob != null ? vm.GetSymbolByName(itemVob.GetSymbolName()) : null;
            if (instance == null)
                return false;

            int isTrigger;
            try
            {
                using (new VmGlobalsScope(vm, vm.GlobalHero, vm.GlobalOther, vm.GlobalVictim))
                    isTrigger = vm.Call<int, int>(function.Index, instance.Index);
            }
            catch (Exception e)
            {
                Logger.LogWarning($"[VRTelekinesisSpell] {_telekinesisTriggerFunction}({instance.Name}) failed: " +
                                  $"{e.Message}", LogCat.VR);
                return false;
            }

            if (isTrigger == 0)
                return false;
            Logger.Log($"[VRTelekinesisSpell] {instance.Name} is a script trigger - the script did the trick, " +
                       "no pull", LogCat.VR);
            return true;
        }

        /// <summary>
        /// After STARTUP_GLOBAL (it sets the Hardcore parts of a new game from the chosen difficulty) and before
        /// INIT_GLOBAL (a loaded game has the saved value): our options the scripts read from their variables. Before
        /// the world's NPCs are made - their B_SetVisuals_* choose the monster overlays by HARDCORE_RANDOMFAI.
        /// Sets it to 1 and never back to 0, on purpose: a game saved with the option keeps it
        /// (Docs/adr/2026-12-22-km-engine-calls.md, round 2).
        /// </summary>
        private void OnGlobalScriptsRunning()
        {
            if (!IsKmLib || _configService.Gothic.GetInt(AdvancedEnemyBehaviourOption) != 1)
                return;

            var randomFai = _gameStateService.GothicVm.GetSymbolByName(_randomFaiVariable);
            if (randomFai == null || randomFai.GetInt(0) == 1)
                return;

            randomFai.SetInt(1, 0);
            Logger.Log($"[KmLib] Option {AdvancedEnemyBehaviourOption}: {_randomFaiVariable} = 1 (advanced enemy " +
                       "behaviour without the other Hardcore parts).", LogCat.Fight);
        }

        private void ApplyOptionDefaults()
        {
            var ini = _configService.Gothic;
            foreach (var key in _defaultOnOptions)
            {
                if (!string.IsNullOrEmpty(ini.GetString(key, null)))
                    continue;

                ini.SetString(_optionSection, key, "1");
                Logger.Log($"[KmLib] Gothic.ini has no [{_optionSection}] {key} - set to 1 (on).", LogCat.ZenKit);
            }
        }

        /// <summary>
        /// Before another Gothic VM replaces this one.
        /// </summary>
        public void Stop()
        {
            GlobalEventDispatcher.DialogOpened.RemoveListener(OnDialogOpened);
            GlobalEventDispatcher.DialogStartRefused.RemoveListener(OnDialogStartRefused);
            GlobalEventDispatcher.StartupGlobalCalled.RemoveListener(OnGlobalScriptsRunning);
            GlobalEventDispatcher.InitGlobalCalling.RemoveListener(OnGlobalScriptsRunning);
            _perFrameFunctions.Clear();
            IsKmLib = false;
        }

        /// <summary>
        /// The engine's oCInformationManager has the talking NPC set while a dialog is open. KM 2.0 reads it through
        /// Ikarus in ZS_Talk_Loop and keeps the NPC talking until it saw one (ZSTALKBUGFIX2) - we have no engine object
        /// behind MEM_InformationMan, the NPC stayed in ZS_Talk forever and no other dialog started. The flag stands for
        /// "the information manager had an NPC" once our dialog is open.
        /// </summary>
        private void OnDialogOpened()
        {
            SetInformationManagerFlag("the dialog is open");
        }

        /// <summary>
        /// The NPC's dialog didn't start (hero too far, a VR rule): without the flag its ZS_Talk looped forever - G2
        /// mod Chronicles of Myrtana, Viktor in the Silbach pub never let Q103 go on. In the engine the dialog would
        /// have opened and closed, so ZS_Talk ends and the NPC asks again once the hero is near.
        /// </summary>
        private void OnDialogStartRefused()
        {
            // A rare event, logged each time - the opened dialog logs only once.
            Logger.Log("[KmLib] The dialog didn't start (hero too far) - ZSTALKBUGFIX2 set, the NPC's ZS_Talk ends.",
                LogCat.Dialog);
            SetInformationManagerFlag("the dialog didn't start (hero too far)");
        }

        /// <summary>
        /// Music_OverrideTrack(track): KmLib plays the MUSICTRACK instance instead of the zones' music (a cutscene, a
        /// boss fight, the tavern musicians). The scripts remember it in MUSIC_CURRENTOVERRIDE - saved with the
        /// globals, INIT_MusicSystem_Always plays it again after loading.
        /// </summary>
        public void OverrideMusicTrack(int track)
        {
            var vm = _gameStateService.GothicVm;
            var trackName = vm.GetSymbolByIndex(track)?.Name;
            vm.GetSymbolByName(_musicCurrentOverride)?.SetInt(track, 0);
            Logger.Log($"[KmLib] Music_OverrideTrack({trackName ?? track.ToString()})", LogCat.Audio);
            // Resolved when called: the audio service closes a DI cycle through VmExternalService.
            ReflexProjectInstaller.DIContainer.Resolve<AudioService>().OverrideKmMusicTrack(trackName);
        }

        /// <summary>
        /// Music_DisableOverride(): the zones' music again.
        /// </summary>
        public void DisableMusicOverride()
        {
            _gameStateService.GothicVm.GetSymbolByName(_musicCurrentOverride)?.SetInt(0, 0);
            ReflexProjectInstaller.DIContainer.Resolve<AudioService>().DisableKmMusicTrackOverride();
        }

        private void SetInformationManagerFlag(string reason)
        {
            var flag = _gameStateService.GothicVm?.GetSymbolByName(_informationManagerFlag);
            if (flag == null || flag.GetInt(0) != 0)
                return;

            flag.SetInt(1, 0);
            if (_isInformationManagerFlagLogged)
                return;
            _isInformationManagerFlagLogged = true;
            Logger.Log($"[KmLib] ZSTALKBUGFIX2 set - {reason} (no engine information manager). Logged once.",
                LogCat.Dialog);
        }
    }
}
