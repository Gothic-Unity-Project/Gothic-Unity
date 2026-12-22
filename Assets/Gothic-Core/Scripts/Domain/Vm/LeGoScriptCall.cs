using System;
using System.Globalization;
using Gothic.Core.Logging;
using ZenKit;
using ZenKit.Daedalus;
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

        /// <summary>
        /// "CALL NSII npc S_SMILE 1 -1 function": Mdl_StartFaceAni, an external - the VM can't call those by index.
        /// </summary>
        public static bool TryGetFaceAnimation(DaedalusVm vm, string animation, out NpcInstance npc, out string name,
            out int intensity, out int holdTime)
        {
            npc = null;
            name = null;
            intensity = 0;
            holdTime = 0;

            var parts = animation.Split(' ');
            if (parts.Length != 7 || !parts[1].Equals("NSII", StringComparison.OrdinalIgnoreCase) ||
                !TryGetInt(parts[2], out var npcIndex) || !TryGetInt(parts[4], out intensity) ||
                !TryGetInt(parts[5], out holdTime) || !TryGetInt(parts[6], out var function) ||
                !string.Equals(vm.GetSymbolByIndex(function)?.Name, "MDL_STARTFACEANI",
                    StringComparison.OrdinalIgnoreCase))
                return false;

            name = parts[3];
            npc = vm.GetSymbolByIndex(npcIndex)?.GetInstance() as NpcInstance;
            return npc != null;
        }

        private static bool TryGetInt(string text, out int value)
        {
            return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        /// <summary>
        /// The function a call is for, null if it's none.
        /// </summary>
        public static DaedalusSymbol GetFunction(DaedalusVm vm, string animation)
        {
            return TryGetInt(animation.Substring(animation.LastIndexOf(' ') + 1), out var index)
                ? vm.GetSymbolByIndex(index)
                : null;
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

            // A function we override in C# (e.g. PrintS): ZenKit would run its script body when called by index.
            var arguments = new object[types.Length];
            for (var i = 0; i < types.Length; i++)
                arguments[i] = types[i] switch
                {
                    'S' => Text(i),
                    'F' => Float(i),
                    _ => Int(i)
                };
            if (VmFunctionOverrides.TryCall(vm, function.Index, out _, arguments))
                return;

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
                case "F":
                    vm.Call(function.Index, Float(0));
                    break;
                default:
                    Logger.LogWarning($"[LeGo] AI_Function: unknown parameters in '{animation}'.", LogCat.Ai);
                    break;
            }

            int Int(int parameter)
            {
                return int.Parse(parts[2 + parameter], NumberStyles.Integer, CultureInfo.InvariantCulture);
            }

            // A Daedalus float is an int holding its bits (Ikarus' mkf). Written as a decimal number, it is one.
            float Float(int parameter)
            {
                var text = parts[2 + parameter];
                return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var bits)
                    ? BitConverter.Int32BitsToSingle(bits)
                    : float.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
            }

            // Spaces in a text are escaped by the scripts.
            string Text(int parameter)
            {
                return vm.Call<string, string>("STR_UNESCAPE", parts[2 + parameter]);
            }
        }
    }
}
