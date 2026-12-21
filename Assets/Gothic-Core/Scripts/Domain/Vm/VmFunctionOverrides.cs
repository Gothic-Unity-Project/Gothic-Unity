using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Gothic.Core.Logging;
using ZenKit;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Vm
{
    /// <summary>
    /// The C# overrides of script functions, per VM. ZenKit runs an override only when bytecode calls the function;
    /// a call by symbol index from C# (LeGo's AI_Function, MEM_CallByID) runs the script body instead. Those callers
    /// ask here first. VmExternalGuard fills it for every override.
    /// </summary>
    public static class VmFunctionOverrides
    {
        private static readonly ConditionalWeakTable<DaedalusVm, Dictionary<int, Delegate>> _overrides = new();
        private static readonly HashSet<int> _loggedCalls = new();

        public static void Add(DaedalusVm vm, string name, Delegate callback)
        {
            var symbol = vm.GetSymbolByName(name);
            if (symbol == null)
                return;
            _overrides.GetOrCreateValue(vm)[symbol.Index] = callback;
        }

        /// <summary>
        /// Runs the override of the function with these arguments. False if it has none or its parameters don't fit:
        /// the caller runs the script function as before. A return value is dropped.
        /// </summary>
        public static bool TryCall(DaedalusVm vm, int symbolIndex, params object[] arguments)
        {
            if (!_overrides.TryGetValue(vm, out var overrides) ||
                !overrides.TryGetValue(symbolIndex, out var callback))
                return false;

            var parameters = callback.Method.GetParameters();
            if (parameters.Length != arguments.Length)
                return false;
            for (var i = 0; i < arguments.Length; i++)
            {
                var type = parameters[i].ParameterType;
                if (arguments[i] == null ? type.IsValueType : !type.IsInstanceOfType(arguments[i]))
                    return false;
            }

            if (_loggedCalls.Add(symbolIndex))
                Logger.Log($"[VM] {vm.GetSymbolByIndex(symbolIndex)?.Name} called by index - its C# override runs.",
                    LogCat.ZenKit);
            callback.DynamicInvoke(arguments);
            return true;
        }
    }
}
