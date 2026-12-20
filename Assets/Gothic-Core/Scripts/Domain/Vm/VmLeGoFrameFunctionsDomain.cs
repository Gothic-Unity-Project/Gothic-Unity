using System;
using System.Collections.Generic;
using Gothic.Core.Adapters.Vm;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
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
    /// manager included). The FF_* script functions are replaced by externals, the schedule runs every frame from
    /// LeGoFrameFunctionsAdapter while a world is loaded.
    ///
    /// Like LeGo: the first call comes after the delay (ms), then every delay; cycles -1 = forever. "GT" functions run on
    /// game time (they wait while the game is paused), the others on real time. "Once" only adds a function that isn't
    /// scheduled yet. Not saved (LeGo keeps them in the savegame's PermMem): cleared when a world loads, scripts
    /// schedule their recurring functions again in INIT_*.
    /// </summary>
    public class VmLeGoFrameFunctionsDomain
    {
        [Inject] private readonly GameStateService _gameStateService;

        // A function failing this often in a row is dropped (one broken script must not spam every frame).
        private const int _maxFailures = 3;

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
        private double _realTime;
        private double _gameTime;
        // One per game: a new VM (another game, a mod) replaces the old schedule and its adapter.
        private static LeGoFrameFunctionsAdapter _adapter;

        public VmLeGoFrameFunctionsDomain()
        {
            this.Inject();
        }

        public int Count => _functions.Count;

        /// <summary>
        /// The adapter must exist before the world loads - it starts ticking on WorldSceneLoaded.
        /// </summary>
        public void Init()
        {
            if (_adapter != null)
                UnityEngine.Object.Destroy(_adapter.gameObject);
            var go = new GameObject("_LeGoFrameFunctions");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _adapter = go.AddComponent<LeGoFrameFunctionsAdapter>();
            _adapter.Init(this);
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
        /// Called every frame by LeGoFrameFunctionsAdapter while a world is loaded.
        /// </summary>
        public void Tick(float realDeltaSeconds, float gameDeltaSeconds)
        {
            _realTime += realDeltaSeconds * 1000.0;
            _gameTime += gameDeltaSeconds * 1000.0;
            if (_functions.Count == 0)
                return;

            // A function can schedule or remove functions (itself too) - run over a snapshot, skip removed ones.
            var snapshot = _functions.ToArray();
            foreach (var f in snapshot)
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
        }

        private void Call(FrameFunction f)
        {
            var vm = _gameStateService.GothicVm;
            try
            {
                if (f.HasData)
                    vm.Call(f.SymbolIndex, f.Data);
                else
                    vm.Call(f.SymbolIndex);
                f.Failures = 0;
            }
            catch (Exception e)
            {
                f.Failures++;
                Logger.LogWarning($"[LeGo] FrameFunction {f.Name} failed ({f.Failures}/{_maxFailures}): {e.Message}",
                    LogCat.ZenKit);
                if (f.Failures >= _maxFailures)
                    _functions.Remove(f);
            }
        }
    }
}
