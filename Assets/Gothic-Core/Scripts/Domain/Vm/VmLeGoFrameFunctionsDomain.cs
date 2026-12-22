using System;
using System.Collections;
using System.Collections.Generic;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Services;
using Reflex.Attributes;
using UnityEngine;
using ZenKit;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Vm
{
    /// <summary>
    /// DeveloperConfig.EnableLeGoFrameFunctions: LeGo's FrameFunctions in C#. LeGo calls the functions scheduled with
    /// FF_Apply* from a hook in oCGame::Render (_FF_Hook) - we have no engine to hook, so nothing scheduled ever ran:
    /// quest events, cutscenes and movers of LeGo mods (The Chronicles Of Myrtana: 678 schedules, its quest event
    /// manager included). The FF_* script functions are replaced by externals, the schedule runs every frame while a world
    /// is loaded: the scheduled functions reach into NPCs and VOBs.
    ///
    /// Like LeGo: the first call comes after the delay (ms), then every delay; cycles -1 = forever. "GT" functions run on
    /// game time (they wait while the game is paused), the others on real time. "Once" only adds a function that isn't
    /// scheduled yet. Not saved (LeGo keeps them in the savegame's PermMem): cleared when a world loads, scripts
    /// schedule their recurring functions again in INIT_*.
    /// </summary>
    public class VmLeGoFrameFunctionsDomain
    {
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly UnityMonoService _unityMonoService;

        // A function failing this often in a row is dropped (one broken script must not spam every frame). One scheduled
        // forever only pauses: without its quest event manager a mod's story stands still.
        private const int _maxFailures = 3;
        private const double _pauseAfterFailures = 10000.0;

        // The Chronicles Of Myrtana 2.0 (Gothic 2 mod): its KmLib.dll calls KM_PerFrame every frame, which runs these
        // two (after checks of engine fields we don't have). 1.x scheduled its quest event manager as a FrameFunction.
        private const string _kmPerFrame = "KM_PERFRAME";
        private static readonly string[] _kmPerFrameFunctions = { "QUESTSEVENTSMANAGER", "RANDOMEVENTSMANAGER" };

        private sealed class FrameFunction
        {
            public int SymbolIndex;
            public string Name;
            public int Delay;
            public int Cycles;
            public bool IsGameTime;
            public bool HasData;
            public int Data;
            public double Next;
            public int Failures;
        }

        private readonly List<FrameFunction> _functions = new();
        // Tick's snapshot of _functions, reused every frame.
        private readonly List<FrameFunction> _snapshot = new();
        private double _realTime;
        private double _gameTime;
        private Coroutine _coroutine;
        private bool _isWorldRunning;

        public VmLeGoFrameFunctionsDomain()
        {
            this.Inject();
        }

        public int Count => _functions.Count;

        /// <summary>
        /// Before the world loads - it starts ticking on WorldSceneLoaded.
        /// </summary>
        public void Init()
        {
            GlobalEventDispatcher.WorldSceneLoaded.AddListener(OnWorldSceneLoaded);
            GlobalEventDispatcher.LoadingSceneLoaded.AddListener(OnLoadingSceneLoaded);
            _coroutine = _unityMonoService.StartCoroutine(Run());
        }

        /// <summary>
        /// The scripts are replaced: their schedule ends with them.
        /// </summary>
        public void Stop()
        {
            _unityMonoService.StopCoroutine(_coroutine);
            Clear();
            GlobalEventDispatcher.WorldSceneLoaded.RemoveListener(OnWorldSceneLoaded);
            GlobalEventDispatcher.LoadingSceneLoaded.RemoveListener(OnLoadingSceneLoaded);
        }

        private void OnWorldSceneLoaded()
        {
            _isWorldRunning = true;
            ApplyKmLibPerFrame();
        }

        /// <summary>
        /// KmLib's per frame call, on game time: KM_PerFrame skips paused games.
        /// </summary>
        private void ApplyKmLibPerFrame()
        {
            var vm = _gameStateService.GothicVm;
            if (vm.GetSymbolByName(_kmPerFrame) == null)
                return;

            foreach (var name in _kmPerFrameFunctions)
            {
                var function = vm.GetSymbolByName(name);
                if (function is { Type: DaedalusDataType.Function, Size: 0 })
                    Apply(function.Index, 0, -1, true, true, false, 0, "KmLib KM_PerFrame");
                else
                    Logger.LogWarning($"[LeGo] KmLib KM_PerFrame: {name} not found - not run.", LogCat.ZenKit);
            }
        }

        /// <summary>
        /// A world loads (new game, save, level change): its scripts schedule their functions again in INIT_*.
        /// </summary>
        private void OnLoadingSceneLoaded()
        {
            _isWorldRunning = false;
            Clear();
        }

        private IEnumerator Run()
        {
            while (true)
            {
                // Game time stops while the game is paused (Time.timeScale 0: menus, videos).
                if (_isWorldRunning)
                    Tick(Time.unscaledDeltaTime, Time.deltaTime);
                yield return null;
            }
        }

        public void Apply(int symbolIndex, int delay, int cycles, bool isGameTime, bool isOnce, bool hasData, int data,
            string apiName)
        {
            if (isOnce && IsActive(symbolIndex, hasData, data))
                return;

            var name = _gameStateService.GothicVm.GetSymbolByIndex(symbolIndex)?.Name ?? $"#{symbolIndex}";
            _functions.Add(new FrameFunction
            {
                SymbolIndex = symbolIndex,
                Name = name,
                Delay = Math.Max(0, delay),
                Cycles = cycles,
                IsGameTime = isGameTime,
                HasData = hasData,
                Data = data,
                Next = (isGameTime ? _gameTime : _realTime) + Math.Max(0, delay)
            });
            Logger.Log($"[LeGo] {apiName}({name}, delay={delay}, cycles={cycles}{(hasData ? $", data={data}" : "")})" +
                       $" - {_functions.Count} scheduled", LogCat.ZenKit);
        }

        public bool IsActive(int symbolIndex, bool hasData = false, int data = 0)
        {
            return _functions.Exists(f => f.SymbolIndex == symbolIndex && (!hasData || (f.HasData && f.Data == data)));
        }

        /// <summary>
        /// FF_Remove removes one entry of the function, FF_RemoveAll every one, FF_RemoveData the one with this data.
        /// </summary>
        public void Remove(int symbolIndex, bool isAll, bool hasData = false, int data = 0)
        {
            for (var i = _functions.Count - 1; i >= 0; i--)
            {
                var f = _functions[i];
                if (f.SymbolIndex != symbolIndex || (hasData && (!f.HasData || f.Data != data)))
                    continue;
                _functions.RemoveAt(i);
                if (!isAll)
                    return;
            }
        }

        /// <summary>
        /// A new world starts from its scripts (new game, loading a save): the scripts schedule everything again.
        /// </summary>
        public void Clear()
        {
            if (_functions.Count > 0)
                Logger.Log($"[LeGo] FrameFunctions cleared ({_functions.Count})", LogCat.ZenKit);
            _functions.Clear();
        }

        /// <summary>
        /// Every frame while a world is loaded.
        /// </summary>
        private void Tick(float realDeltaSeconds, float gameDeltaSeconds)
        {
            _realTime += realDeltaSeconds * 1000.0;
            _gameTime += gameDeltaSeconds * 1000.0;
            if (_functions.Count == 0)
                return;

            // A function can schedule or remove functions (itself too) - run over a snapshot, skip removed ones.
            _snapshot.Clear();
            _snapshot.AddRange(_functions);
            foreach (var f in _snapshot)
            {
                var now = f.IsGameTime ? _gameTime : _realTime;
                if (now < f.Next || !_functions.Contains(f))
                    continue;

                f.Next += f.Delay;
                // Fell far behind (paused real-time function, long frame): don't call it again and again to catch up.
                if (f.Next < now)
                    f.Next = now + f.Delay;
                if (f.Cycles != -1)
                {
                    f.Cycles--;
                    if (f.Cycles <= 0)
                        _functions.Remove(f);
                }

                Call(f);
            }
            _snapshot.Clear();
        }

        /// <summary>
        /// Like LeGo's render hook, a frame function sees the globals as they are - and leaves them so: whatever it
        /// sets self/other/victim to must not leak into the next script call of the frame.
        /// </summary>
        private void Call(FrameFunction f)
        {
            var vm = _gameStateService.GothicVm;
            using var globals = new VmGlobalsScope(vm, vm.GlobalSelf, vm.GlobalOther, vm.GlobalVictim);
            try
            {
                if (f.HasData)
                    vm.CallByIndexWithOverrides(f.SymbolIndex, f.Data);
                else
                    vm.CallByIndexWithOverrides(f.SymbolIndex);
                f.Failures = 0;
            }
            catch (Exception e)
            {
                f.Failures++;
                Logger.LogWarning($"[LeGo] FrameFunction {f.Name} failed ({f.Failures}/{_maxFailures}): {e.Message}",
                    LogCat.ZenKit);
                if (f.Failures < _maxFailures)
                    return;

                if (f.Cycles != -1)
                {
                    _functions.Remove(f);
                    return;
                }
                f.Failures = 0;
                f.Next = (f.IsGameTime ? _gameTime : _realTime) + _pauseAfterFailures;
            }
        }
    }
}
