using System.Collections.Generic;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Services;
using Reflex.Attributes;
using ZenKit;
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
    /// - its information manager: an open dialog sets ZSTALKBUGFIX2 (OnDialogOpened).
    /// One per Gothic VM, owned by VmExternalService.
    /// </summary>
    public class KmLibEmulationDomain
    {
        [Inject] private readonly GameStateService _gameStateService;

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
        /// Before another Gothic VM replaces this one.
        /// </summary>
        public void Stop()
        {
            GlobalEventDispatcher.DialogOpened.RemoveListener(OnDialogOpened);
            GlobalEventDispatcher.DialogStartRefused.RemoveListener(OnDialogStartRefused);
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
