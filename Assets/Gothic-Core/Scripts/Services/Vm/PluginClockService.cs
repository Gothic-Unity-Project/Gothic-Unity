using System.Collections;
using Gothic.Core.Const;
using Gothic.Core.Domain.Vm;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Reflex.Attributes;
using UnityEngine;
using UnityEngine.SceneManagement;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Services.Vm
{
    /// <summary>
    /// Proof of concept for New Balance (Gothic 2 mod): its scripts don't run by themselves, the mod's Union plugin calls
    /// them on a clock. We can't load the plugin, so we call them - without it Xardas never starts to talk. Games whose
    /// scripts don't have these functions are not affected.
    /// Not done yet: the plugin's PerFrame, RX_OnEnterLoc_* and B_CheckMenuOption calls.
    /// </summary>
    public class PluginClockService
    {
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly UnityMonoService _unityMonoService;
        [Inject] private readonly VmService _vmService;
        [Inject] private readonly AudioService _audioService;

        private Coroutine _clock;

        public void Init()
        {
            GlobalEventDispatcher.WorldSceneLoaded.AddListener(StartClock);
            GlobalEventDispatcher.LoadingSceneLoaded.AddListener(StopClock);
            GlobalEventDispatcher.UnloadGameStart.AddListener(StopClock);
            GlobalEventDispatcher.CutsceneCameraSkipped.AddListener(OnCutsceneCameraSkipped);
        }

        private void StartClock()
        {
            StopClock();

            if (_gameStateService.GothicVm.GetSymbolByName(PluginClockDomain.CycleFunction) == null)
                return;

            Logger.Log("[PluginClock] New Balance scripts found - calling them like the mod's plugin.", LogCat.ZenKit);
            _clock = _unityMonoService.StartCoroutine(RunClock());
        }

        private void StopClock()
        {
            if (_clock == null)
                return;

            _unityMonoService.StopCoroutine(_clock);
            _clock = null;
        }

        /// <summary>
        /// The prologue counts on without its camera: the player would wait up to a minute in front of a silent Xardas.
        /// </summary>
        private void OnCutsceneCameraSkipped(string cameraName)
        {
            if (_clock == null)
                return;

            var counter = _gameStateService.GothicVm.GetSymbolByName(PluginClockDomain.PrologueCounter);
            if (counter == null || counter.GetInt(0) >= PluginClockDomain.LastPrologueStep)
                return;

            Logger.Log($"[PluginClock] Prologue skipped at step {counter.GetInt(0)}", LogCat.ZenKit);
            counter.SetInt(PluginClockDomain.LastPrologueStep, 0);
            _audioService.StopSounds2D();
        }

        private IEnumerator RunClock()
        {
            // The plugin starts when the world is loaded to its end: WorldSceneLoaded comes while it is still built.
            while (SceneManager.GetSceneByName(Constants.SceneLoading).isLoaded)
                yield return null;

            var clock = new PluginClockDomain();
            var prologueCounter = _gameStateService.GothicVm.GetSymbolByName(PluginClockDomain.PrologueCounter);

            while (!clock.IsStopped)
            {
                clock.ReportResult(_vmService.CallAsHero(clock.NextFunction(), LogCat.ZenKit));
                yield return new WaitForSeconds(PluginClockDomain.GetDelay(prologueCounter?.GetInt(0) ?? 1));
            }

            Logger.LogError("[PluginClock] The mod's scripts keep failing - clock stopped until the next load.",
                LogCat.ZenKit);
        }
    }
}
