using System.Collections.Generic;
using ZenKit;

namespace Gothic.Core.Domain.Vm
{
    /// <summary>
    /// The parser's symbol table as Ikarus and LeGo scripts read it: an array of pointers to zCPar_Symbol (name, offset,
    /// bitfield, parent). They look up there how large a class is, which class an instance has or whether a function
    /// returns something (LeGo's foreachHndl: without it every call left its result on the VM's stack). A symbol is
    /// written to memory the first time a script asks for it.
    /// </summary>
    public sealed class VmSymbolTable
    {
        private const string _symbolClass = "ZCPAR_SYMBOL";

        private readonly DaedalusVm _vm;
        private readonly VmVirtualMemory _memory;
        private readonly Dictionary<int, int> _addresses = new();
        private readonly int _symbolSize;

        private VmSymbolTable(DaedalusVm vm, VmVirtualMemory memory, int symbolSize)
        {
            _vm = vm;
            _memory = memory;
            _symbolSize = symbolSize;
        }

        /// <summary>
        /// Ikarus' variables point to the table from now on. Null if the scripts have no Ikarus.
        /// </summary>
        public static VmSymbolTable Create(DaedalusVm vm, VmVirtualMemory memory)
        {
            var symbolClass = vm.GetSymbolByName(_symbolClass);
            if (symbolClass == null)
                return null;

            var table = new VmSymbolTable(vm, memory, (int)symbolClass.ClassSize);
            memory.SetPointerTable(table.GetAddress, vm.SymbolCount);
            Set(vm, "CURRSYMBOLTABLEADDRESS", VmVirtualMemory.PointerTableStart);
            Set(vm, "CONTENTSYMBOLTABLEADDRESS", VmVirtualMemory.PointerTableStart);
            Set(vm, "CURRSYMBOLTABLELENGTH", vm.SymbolCount);
            return table;
        }

        private static void Set(DaedalusVm vm, string name, int value)
        {
            vm.GetSymbolByName(name)?.SetInt(value, 0);
        }

        private int GetAddress(int index)
        {
            if (_addresses.TryGetValue(index, out var address))
                return address;

            var symbol = _vm.GetSymbolByIndex(index);
            if (symbol == null)
                return 0;

            _addresses[index] = address = _memory.Alloc(_symbolSize);
            _memory.WriteString(FieldAddress(address, "NAME"), symbol.Name);
            _memory.WriteInt(FieldAddress(address, "OFFSET"), GetOffset(symbol));
            _memory.WriteInt(FieldAddress(address, "BITFIELD"), GetBitfield(symbol));
            if (symbol.Type is DaedalusDataType.Function or DaedalusDataType.Instance or DaedalusDataType.Prototype)
                _memory.WriteInt(FieldAddress(address, "CONTENT"), symbol.Address);
            if (symbol.Parent >= 0)
                _memory.WriteInt(FieldAddress(address, "PARENT"), GetAddress(symbol.Parent));
            return address;
        }

        private int FieldAddress(int address, string field)
        {
            return address + (int)_vm.GetSymbolByName($"{_symbolClass}.{field}").OffsetAsMember;
        }

        /// <summary>
        /// One value with a meaning per type: a class' size, a field's place, a function's return type (0: none).
        /// </summary>
        private static int GetOffset(DaedalusSymbol symbol)
        {
            if (symbol.IsMember)
                return (int)symbol.OffsetAsMember;
            return symbol.Type switch
            {
                DaedalusDataType.Class => (int)symbol.ClassSize,
                DaedalusDataType.Function when symbol.HasReturn => (int)symbol.ReturnType,
                _ => 0
            };
        }

        private static int GetBitfield(DaedalusSymbol symbol)
        {
            var flags = (symbol.IsConst ? 1 : 0) | (symbol.HasReturn ? 2 : 0) | (symbol.IsMember ? 4 : 0) |
                        (symbol.IsExternal ? 8 : 0) | (symbol.IsMerged ? 16 : 0);
            return (symbol.Size & 0xFFF) | ((int)symbol.Type << 12) | (flags << 16);
        }
    }
}
