using System;
using System.Globalization;
using Gothic.Core.Logging;
using ZenKit;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Vm
{
    /// <summary>
    /// LeGo's AI_Function: a script function queued in an NPC's AI. LeGo sends it as an animation with a telling name -
    /// AI_PlayAni(npc, "CALL 1234"), "CALL SI text 5 1234" (types, parameters, the function's symbol index) - and catches
    /// it in the engine.
    /// </summary>
    public static class LeGoScriptCall
    {
        private const string _prefix = "CALL ";

        public static bool IsCall(string animation)
        {
            return animation.StartsWith(_prefix, StringComparison.OrdinalIgnoreCase);
        }

        public static void Run(DaedalusVm vm, string animation)
        {
            var parts = animation.Split(' ');
            var types = parts.Length > 2 ? parts[1].ToUpperInvariant() : string.Empty;
            var function = parts.Length == 2 + types.Length + (types.Length > 0 ? 1 : 0) &&
                           int.TryParse(parts[^1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var index)
                ? vm.GetSymbolByIndex(index)
                : null;
            if (function is not { Type: DaedalusDataType.Function } || function.Size != types.Length)
            {
                Logger.LogWarning($"[LeGo] AI_Function: '{animation}' is no call of a script function.", LogCat.Ai);
                return;
            }

            switch (types)
            {
                case "":
                    vm.Call(function.Index);
                    break;
                case "I":
                    vm.Call(function.Index, Int(0));
                    break;
                case "S":
                    vm.Call(function.Index, Text(0));
                    break;
                case "II":
                    vm.Call(function.Index, Int(0), Int(1));
                    break;
                case "SS":
                    vm.Call(function.Index, Text(0), Text(1));
                    break;
                case "SI":
                    vm.Call(function.Index, Text(0), Int(1));
                    break;
                case "IS":
                    vm.Call(function.Index, Int(0), Text(1));
                    break;
                default:
                    Logger.LogWarning($"[LeGo] AI_Function: unknown parameters in '{animation}'.", LogCat.Ai);
                    break;
            }

            int Int(int parameter)
            {
                return int.Parse(parts[2 + parameter], NumberStyles.Integer, CultureInfo.InvariantCulture);
            }

            // Spaces in a text are escaped by the scripts.
            string Text(int parameter)
            {
                return vm.Call<string, string>("STR_UNESCAPE", parts[2 + parameter]);
            }
        }
    }
}
