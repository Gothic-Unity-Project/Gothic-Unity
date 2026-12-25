using System;
using System.Collections.Generic;
using Gothic.Core.Domain.Vm;
using Gothic.Core.Logging;
using Gothic.Core.Models.Achievements;
using Gothic.Core.Services;
using Reflex.Attributes;
using ZenKit;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Achievements
{
    /// <summary>
    /// A mod whose scripts report their own achievements to Steam (The Chronicles of Myrtana, a Gothic 2 mod:
    /// GameServices_* calls into its native library) gets those script functions replaced on the running Gothic VM,
    /// so the calls reach our list: unlock -> fact ScriptUnlock, stats -> run counters "script.{stat}". Which
    /// functions comes from the definition file (AchievementScriptCalls). Every game start has a fresh VM: EnsureHooked() is called whenever
    /// the definitions are ensured and hooks a VM once. Owned by AchievementService, which decides what is recorded.
    /// </summary>
    public class AchievementScriptCallDomain
    {
        [Inject] private readonly GameStateService _gameStateService;

        private DaedalusVm _hookedVm;


        /// <param name="onUnlock">The scripts unlocked an achievement (its name, upper case).</param>
        /// <param name="onIncrementStat">The scripts raised a stat (counter id, amount).</param>
        /// <param name="getStat">The current value of a stat's counter (counter id).</param>
        public void EnsureHooked(AchievementScriptCalls calls, Action<string> onUnlock,
            Action<string, int> onIncrementStat, Func<string, int> getStat)
        {
            var vm = _gameStateService.GothicVm;
            if (calls == null || vm == null || vm == _hookedVm)
                return;

            _hookedVm = vm;
            var guard = new VmExternalGuard(vm, () => _gameStateService.Encoding);
            var hooked = new List<string>();

            if (CanHook(vm, calls.Unlock))
            {
                guard.OverrideFunction<string>(calls.Unlock, achievement => onUnlock(Normalize(achievement)));
                hooked.Add(calls.Unlock);
            }

            if (CanHook(vm, calls.GetStat))
            {
                guard.OverrideFunction<int, string>(calls.GetStat, stat => getStat(ToCounterId(stat)));
                hooked.Add(calls.GetStat);
            }

            if (CanHook(vm, calls.IncrementStat))
            {
                guard.OverrideFunction<string, int>(calls.IncrementStat,
                    (stat, value) => onIncrementStat(ToCounterId(stat), value));
                hooked.Add(calls.IncrementStat);
            }

            if (hooked.Count > 0)
                Logger.Log($"[Achievements] The scripts' own achievement calls reach our list: " +
                           $"{string.Join(", ", hooked)}.", LogCat.Achievements);
        }

        /// <summary>
        /// Not named, or the scripts don't have it (warning once per VM).
        /// </summary>
        private static bool CanHook(DaedalusVm vm, string function)
        {
            if (string.IsNullOrEmpty(function))
                return false;

            var symbol = vm.GetSymbolByName(function);
            if (symbol != null && symbol.Type == DaedalusDataType.Function)
                return true;

            Logger.LogWarning($"[Achievements] The scripts have no function {function} (definition file " +
                              "\"scriptCalls\"): not hooked.", LogCat.Achievements);
            return false;
        }

        private static string Normalize(string name)
        {
            return (name ?? string.Empty).Trim().ToUpperInvariant();
        }

        private static string ToCounterId(string stat)
        {
            return AchievementCounterIds.ScriptStatPrefix + Normalize(stat);
        }
    }
}
