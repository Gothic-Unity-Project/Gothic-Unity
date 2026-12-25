using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Gothic.Core.Domain.Vm;
using Gothic.Core.Logging;
using ZenKit;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Extensions
{
    public static class ZenKitVmExtension
    {
        /// <summary>
        /// An instance with a parent class (C_Item, C_Npc, ...). ZenKit's own $INSTANCE_HELP (index 0 - what a missing
        /// item symbol in a script points to) has none: its init failed natively.
        /// </summary>
        public static bool IsInstanceWithClass(this DaedalusSymbol symbol)
        {
            return symbol != null && symbol.Type == DaedalusDataType.Instance && symbol.Parent >= 0 &&
                   !symbol.Name.StartsWith("$", StringComparison.Ordinal);
        }

        /// <summary>
        /// The first of the names that is an instance with a class in the VM's scripts (IsInstanceWithClass), else
        /// null. For pictures that name items of G1 and G2 (GameIcon.Items) - callers cache it per VM.
        /// </summary>
        public static string FirstExistingInstance(this DaedalusVm vm, IEnumerable<string> names)
        {
            if (vm == null || names == null)
                return null;

            foreach (var name in names)
            {
                if (!string.IsNullOrEmpty(name) && vm.GetSymbolByName(name).IsInstanceWithClass())
                    return name;
            }

            return null;
        }

        private const string _zenKitLibrary = "zenkitcapi";

        // ZenKit keeps the native VM pointer internal; the string calls below need it.
        private static readonly FieldInfo _nativeHandle =
            typeof(DaedalusScript).GetField("Handle", BindingFlags.NonPublic | BindingFlags.Instance);

        [DllImport(_zenKitLibrary)]
        private static extern IntPtr ZkDaedalusVm_popString(UIntPtr vm);

        [DllImport(_zenKitLibrary)]
        private static extern void ZkDaedalusVm_pushString(UIntPtr vm, byte[] value);

        /// <summary>
        /// The VM's native pointer for PushNativeString / PopNativeString. It stays the same for the VM's life, so
        /// callers read it once. False if a ZenKit version renamed its internal handle - callers then use ZenKit's
        /// own string calls.
        /// </summary>
        public static bool TryGetNativeHandle(this DaedalusVm vm, out UIntPtr handle)
        {
            handle = UIntPtr.Zero;
            if (_nativeHandle?.GetValue(vm) is not UIntPtr pointer || pointer == UIntPtr.Zero)
                return false;

            handle = pointer;
            return true;
        }

        /// <summary>
        /// ZenKit pitfall: it hands C# strings to its native library through a custom marshaller (the code page of
        /// the installation). IL2CPP (Quest, Pico) ignores custom marshallers and sends UTF-8 instead. A string with
        /// umlauts pushed by ZenKit's DaedalusVm.Push comes back scrambled once the scripts hand it on: each
        /// non-ASCII character shows up as two wrong ones. Mono (editor, Windows build) is fine. This pushes the
        /// bytes in the game's code page itself.
        /// FIXME - Remove once ZenKitCS hands its strings to the native library without a custom marshaller
        /// (not reported upstream yet).
        /// </summary>
        /// <param name="vm">From TryGetNativeHandle.</param>
        public static void PushNativeString(UIntPtr vm, string value, Encoding encoding)
        {
            ZkDaedalusVm_pushString(vm, ToNativeString(value, encoding));
        }

        /// <summary>
        /// Counterpart of PushNativeString for externals registered without ZenKit's typed parameters: takes the
        /// top string off the VM stack. Parameters come off last first.
        /// </summary>
        /// <param name="vm">From TryGetNativeHandle.</param>
        public static string PopNativeString(UIntPtr vm, Encoding encoding)
        {
            var pointer = ZkDaedalusVm_popString(vm);
            if (pointer == IntPtr.Zero)
                return string.Empty;

            var length = 0;
            while (Marshal.ReadByte(pointer, length) != 0)
                length++;
            if (length == 0)
                return string.Empty;

            var bytes = new byte[length];
            Marshal.Copy(pointer, bytes, 0, length);
            return encoding.GetString(bytes);
        }

        /// <summary>
        /// The string as a zero-terminated C string in the given code page.
        /// </summary>
        public static byte[] ToNativeString(string value, Encoding encoding)
        {
            value ??= string.Empty;
            // One byte more than the text: it stays 0 and ends the C string.
            var bytes = new byte[encoding.GetByteCount(value) + 1];
            encoding.GetBytes(value, 0, value.Length, bytes, 0);
            return bytes;
        }

        /// <summary>
        /// Reads the effect's user string as invariant-culture float. False if it is missing or unparsable.
        /// </summary>
        public static bool TryGetUserFloat(this EffectBaseInstance fx, int index, out float value)
        {
            return float.TryParse(fx.GetUserString(index), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out value);
        }

        /// <summary>
        /// Calls a script function by its symbol index. ZenKit runs a C# override only when bytecode calls the
        /// function, a call by index runs the script body - this runs the override if there is one
        /// (VmFunctionOverrides). Every C# call by index of a function that may be overridden goes through here.
        /// </summary>
        public static void CallByIndexWithOverrides(this DaedalusVm vm, int index)
        {
            if (!VmFunctionOverrides.TryCall(vm, index, out _))
                vm.Call(index);
        }

        public static void CallByIndexWithOverrides<TP0>(this DaedalusVm vm, int index, TP0 p0)
        {
            if (!VmFunctionOverrides.Has(vm, index) || !VmFunctionOverrides.TryCall(vm, index, out _, p0))
                vm.Call(index, p0);
        }

        public static void CallByIndexWithOverrides<TP0, TP1>(this DaedalusVm vm, int index, TP0 p0, TP1 p1)
        {
            if (!VmFunctionOverrides.Has(vm, index) || !VmFunctionOverrides.TryCall(vm, index, out _, p0, p1))
                vm.Call(index, p0, p1);
        }

        /// <summary>
        /// Like CallByIndexWithOverrides, for a function returning a value. An override returning nothing or
        /// another type (or one that threw) gives default.
        /// </summary>
        public static TR CallByIndexWithOverridesReturning<TR>(this DaedalusVm vm, int index)
        {
            if (!VmFunctionOverrides.TryCall(vm, index, out var result))
                return vm.Call<TR>(index);
            return result is TR value ? value : default;
        }

        public static TR CallByIndexWithOverridesReturning<TR, TP0>(this DaedalusVm vm, int index, TP0 p0)
        {
            if (!VmFunctionOverrides.Has(vm, index) || !VmFunctionOverrides.TryCall(vm, index, out var result, p0))
                return vm.Call<TR, TP0>(index, p0);
            return result is TR value ? value : default;
        }

        /// <summary>
        /// Overrides the script function only if the scripts declare it with exactly the signature of the handler.
        /// With another signature (another Ikarus/LeGo version) the override would leave values on the VM stack or
        /// take foreign ones - then the script's own function stays.
        /// </summary>
        public static bool TryOverrideMatching(this DaedalusVm vm, string name, Action handler)
        {
            if (!vm.HasSignature(name, null))
                return false;
            vm.OverrideFunction(name, () => handler());
            return true;
        }

        public static bool TryOverrideMatching<TP0>(this DaedalusVm vm, string name, Action<TP0> handler)
        {
            if (!vm.HasSignature(name, null, typeof(TP0)))
                return false;
            vm.OverrideFunction<TP0>(name, p0 => handler(p0));
            return true;
        }

        public static bool TryOverrideMatching<TP0, TP1>(this DaedalusVm vm, string name, Action<TP0, TP1> handler)
        {
            if (!vm.HasSignature(name, null, typeof(TP0), typeof(TP1)))
                return false;
            vm.OverrideFunction<TP0, TP1>(name, (p0, p1) => handler(p0, p1));
            return true;
        }

        public static bool TryOverrideMatching<TP0, TP1, TP2>(this DaedalusVm vm, string name,
            Action<TP0, TP1, TP2> handler)
        {
            if (!vm.HasSignature(name, null, typeof(TP0), typeof(TP1), typeof(TP2)))
                return false;
            vm.OverrideFunction<TP0, TP1, TP2>(name, (p0, p1, p2) => handler(p0, p1, p2));
            return true;
        }

        public static bool TryOverrideMatching<TR>(this DaedalusVm vm, string name, Func<TR> handler)
        {
            if (!vm.HasSignature(name, typeof(TR)))
                return false;
            vm.OverrideFunction(name, () => handler());
            return true;
        }

        public static bool TryOverrideMatching<TR, TP0>(this DaedalusVm vm, string name, Func<TP0, TR> handler)
        {
            if (!vm.HasSignature(name, typeof(TR), typeof(TP0)))
                return false;
            vm.OverrideFunction(name, (TP0 p0) => handler(p0));
            return true;
        }

        /// <summary>
        /// Whether the scripts declare the function with exactly this return and parameter types (warns once if not).
        /// The Ikarus/LeGo overrides check it before they install their guarded handler.
        /// </summary>
        public static bool HasSignature(this DaedalusVm vm, string name, Type returnType, params Type[] paramTypes)
        {
            var sym = vm.GetSymbolByName(name);
            if (sym == null)
                return false;

            var fits = sym.Type == DaedalusDataType.Function && sym.Size == paramTypes.Length &&
                       sym.HasReturn == (returnType != null) &&
                       (returnType == null || Fits(sym.ReturnType, returnType));
            for (var i = 0; fits && i < paramTypes.Length; i++)
                fits = Fits(vm.GetSymbolByIndex(sym.Index + 1 + i)?.Type, paramTypes[i]);

            if (!fits)
                Logger.LogWarning($"[Ikarus] {name}: the scripts declare another signature - not overridden.",
                    LogCat.ZenKit);
            return fits;
        }

        private static bool Fits(DaedalusDataType? scriptType, Type type)
        {
            return scriptType switch
            {
                DaedalusDataType.Int or DaedalusDataType.Function => type == typeof(int),
                DaedalusDataType.Float => type == typeof(float),
                DaedalusDataType.String => type == typeof(string),
                DaedalusDataType.Instance => typeof(DaedalusInstance).IsAssignableFrom(type),
                _ => false
            };
        }
    }
}
