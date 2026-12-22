using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Gothic.Core.Logging;
using ZenKit;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Vm
{
    /// <summary>
    /// The C# overrides of script functions, per VM. ZenKit runs an override only when bytecode calls the function;
    /// a call by symbol index from C# (LeGo's AI_Function, MEM_CallByID) runs the script body instead. Those callers
    /// ask here first (ZenKitVmExtension.CallByIndexWithOverrides). VmExternalGuard fills it for every override.
    /// Everything is kept per VM: symbol indices are only unique within one VM's scripts, and several guards
    /// (VmExternalDomain, VmIkarusLeGoDomain) register into the same VM.
    /// </summary>
    public static class VmFunctionOverrides
    {
        private sealed class Override
        {
            public Delegate Callback;
            public Type[] ParameterTypes;
        }

        private sealed class Registry
        {
            public readonly Dictionary<int, Override> Overrides = new();
            public readonly HashSet<int> LoggedCalls = new();
            public readonly HashSet<int> WarnedMismatches = new();
        }

        private static readonly ConditionalWeakTable<DaedalusVm, Registry> _registries = new();

        public static void Add(DaedalusVm vm, string name, Delegate callback)
        {
            var symbol = vm.GetSymbolByName(name);
            if (symbol == null)
                return;

            var parameters = callback.GetType().GetMethod("Invoke").GetParameters();
            var types = new Type[parameters.Length];
            for (var i = 0; i < parameters.Length; i++)
                types[i] = parameters[i].ParameterType;
            _registries.GetOrCreateValue(vm).Overrides[symbol.Index] = new Override
            {
                Callback = callback,
                ParameterTypes = types
            };
        }

        /// <summary>
        /// Whether the function has a C# override - callers check this before boxing arguments for TryCall.
        /// </summary>
        public static bool Has(DaedalusVm vm, int symbolIndex)
        {
            return _registries.TryGetValue(vm, out var registry) && registry.Overrides.ContainsKey(symbolIndex);
        }

        /// <summary>
        /// Runs the override of the function with these arguments. False if it has none or its parameters don't fit
        /// (warned once per function): the caller runs the script function as before. True once the override ran,
        /// also when it threw (logged) - the script body must not run a second time. result is what it returned
        /// (null for a void override or one that threw).
        /// </summary>
        public static bool TryCall(DaedalusVm vm, int symbolIndex, out object result, params object[] arguments)
        {
            result = null;
            if (!_registries.TryGetValue(vm, out var registry) ||
                !registry.Overrides.TryGetValue(symbolIndex, out var entry))
                return false;

            if (!Fits(entry.ParameterTypes, arguments))
            {
                if (registry.WarnedMismatches.Add(symbolIndex))
                    Logger.LogWarning($"[VM] {GetName(vm, symbolIndex)} called by index with ({Describe(arguments)})," +
                                      $" its C# override takes ({Describe(entry.ParameterTypes)}) - the script body" +
                                      " runs instead. Logged once.", LogCat.ZenKit);
                return false;
            }

            if (registry.LoggedCalls.Add(symbolIndex))
                Logger.Log($"[VM] {GetName(vm, symbolIndex)} called by index - its C# override runs.", LogCat.ZenKit);
            try
            {
                result = entry.Callback.DynamicInvoke(arguments);
            }
            catch (Exception e)
            {
                var cause = e is TargetInvocationException { InnerException: not null } ? e.InnerException : e;
                Logger.LogWarning($"[VM] C# override of {GetName(vm, symbolIndex)} (called by index) threw: " +
                                  $"{cause.GetType().Name}: {cause.Message}", LogCat.ZenKit);
            }
            return true;
        }

        /// <summary>
        /// A Daedalus float is an int holding its bits, and some overrides take it so (CMUSIC_SETVOLUME): a float
        /// argument for an int parameter is passed as its bits.
        /// </summary>
        private static bool Fits(Type[] types, object[] arguments)
        {
            if (types.Length != arguments.Length)
                return false;
            for (var i = 0; i < arguments.Length; i++)
            {
                if (arguments[i] is float value && types[i] == typeof(int))
                    arguments[i] = BitConverter.SingleToInt32Bits(value);
                else if (arguments[i] == null ? types[i].IsValueType : !types[i].IsInstanceOfType(arguments[i]))
                    return false;
            }
            return true;
        }

        private static string GetName(DaedalusVm vm, int symbolIndex)
        {
            return vm.GetSymbolByIndex(symbolIndex)?.Name ?? $"#{symbolIndex}";
        }

        private static string Describe(object[] arguments)
        {
            var names = new string[arguments.Length];
            for (var i = 0; i < arguments.Length; i++)
                names[i] = arguments[i]?.GetType().Name ?? "null";
            return string.Join(", ", names);
        }

        private static string Describe(Type[] types)
        {
            var names = new string[types.Length];
            for (var i = 0; i < types.Length; i++)
                names[i] = types[i].Name;
            return string.Join(", ", names);
        }
    }
}
