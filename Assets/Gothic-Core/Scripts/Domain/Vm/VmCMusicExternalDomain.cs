using System;
using System.Collections;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Services;
using Gothic.Core.Services.Context;
using ZenKit;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Vm
{
    /// <summary>
    /// "CMusic" (Dolina Zombie, a Gothic 1 mod): its scripts pick OGG files by place, time and fight and play them with
    /// their own CMusic.dll (CMUSIC_*, AudioService.PlayScriptMusic). They read the music zone and the hero's situation
    /// from Gothic 1's memory (oCZoneMusic::s_herostatus and the zone playing) through Ikarus: written into the
    /// scripts' memory every frame (PublishMusicState). Only for a Gothic 1 game - the addresses are Gothic 1's.
    /// One per Gothic VM, owned by VmIkarusLeGoDomain (the memory is its).
    /// </summary>
    public class VmCMusicExternalDomain
    {
        // Gothic 1's oCZoneMusic::s_herostatus and the zone playing.
        private const int _heroMusicStatusAddress = 9299208;
        private const int _musicZoneAddress = 9299212;
        private const string _playFunction = "CMUSIC_PLAY";

        private VmExternalGuard _guard;
        private VmVirtualMemory _memory;
        private DaedalusVm _vm;
        private AudioService _audioService;
        private UnityMonoService _unityMonoService;
        private Coroutine _publisher;

        public void Init(VmExternalGuard guard, VmVirtualMemory memory)
        {
            // Resolved here, once: injected, AudioService closes a DI cycle through VmExternalService.
            var container = ReflexProjectInstaller.DIContainer;
            _vm = container.Resolve<GameStateService>().GothicVm;
            if (_vm.GetSymbolByName(_playFunction) == null)
                return;

            if (!container.Resolve<ContextGameVersionService>().IsGothic1())
            {
                Logger.LogWarning("[CMusic] The scripts have CMusic, but this isn't a Gothic 1 game - its memory " +
                                  "layout differs, nothing is emulated.", LogCat.Audio);
                return;
            }

            _guard = guard;
            _memory = memory;
            _audioService = container.Resolve<AudioService>();
            _unityMonoService = container.Resolve<UnityMonoService>();

            Override("CMUSIC_INIT", () => { });
            Override("CMUSIC_TIDY", () => { });
            Override<string>("CMUSIC_SETFOLDER", _ => { });
            Override<string, int, int>(_playFunction, (file, _, isInstant) =>
                _audioService.PlayScriptMusic(file, isInstant != 0));
            Override<int>("CMUSIC_SETVOLUME", volume =>
                _audioService.SetScriptMusicVolume(BitConverter.Int32BitsToSingle(volume)));
            _publisher = _unityMonoService.StartCoroutine(PublishMusicState());
            Logger.Log("[CMusic] The scripts' music DLL is emulated (OGG music, zone and situation in memory)",
                LogCat.Audio);
        }

        public void Stop()
        {
            if (_publisher != null)
                _unityMonoService.StopCoroutine(_publisher);
            _publisher = null;
        }

        private IEnumerator PublishMusicState()
        {
            while (true)
            {
                var (zone, situation) = _audioService.GetScriptMusicState();
                _memory.WriteInt(_heroMusicStatusAddress, situation);
                _memory.WriteInt(_musicZoneAddress, zone);
                yield return null;
            }
        }

        private void Override(string name, Action handler)
        {
            if (IsDeclared(name))
                _guard.OverrideFunction(name, () => handler());
        }

        private void Override<TP0>(string name, Action<TP0> handler)
        {
            if (IsDeclared(name, typeof(TP0)))
                _guard.OverrideFunction<TP0>(name, p0 => handler(p0));
        }

        private void Override<TP0, TP1, TP2>(string name, Action<TP0, TP1, TP2> handler)
        {
            if (IsDeclared(name, typeof(TP0), typeof(TP1), typeof(TP2)))
                _guard.OverrideFunction<TP0, TP1, TP2>(name, (p0, p1, p2) => handler(p0, p1, p2));
        }

        /// <summary>
        /// Declared with the parameters we read (void). Another declaration is logged - the call stays the scripts'.
        /// </summary>
        private bool IsDeclared(string name, params Type[] parameters)
        {
            if (_vm.GetSymbolByName(name) == null)
                return false;
            if (_vm.HasSignature(name, null, parameters))
                return true;

            Logger.LogWarning($"[CMusic] {name} is declared with other parameters - not emulated.", LogCat.Audio);
            return false;
        }
    }
}
