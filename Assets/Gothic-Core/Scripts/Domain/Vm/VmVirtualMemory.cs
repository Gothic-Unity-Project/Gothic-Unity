using System;
using System.Collections.Generic;
using System.Text;
using Gothic.Core.Const;
using ZenKit;

namespace Gothic.Core.Domain.Vm
{
    /// <summary>
    /// The 32-bit memory Ikarus and LeGo scripts believe in. Three kinds of addresses:
    ///   - Heap (MEM_Alloc): blocks of real bytes. "ptr to instance" puts a script class over them: a field lies at its
    ///     offset in the class, so every instance made from the same pointer sees the same values. A mapped block
    ///     (AllocMapped) is an object of the game: its mapped int fields read and write that object.
    ///   - Script variables (_@): reading or writing the address reads or writes the variable.
    ///   - The symbol table (VmSymbolTable): a list of pointers, looked up when read.
    ///   - Anything else is Gothic's own memory, which we don't have. It reads 0 until a script writes there.
    /// A zString is 20 bytes in Gothic. Its text is kept next to the bytes, by address. Scripts read its length and the
    /// pointer to its characters - the characters are copied to the heap when they ask for the pointer.
    /// </summary>
    public sealed class VmVirtualMemory
    {
        private const int _heapStart = 0x1000_0000;
        private const int _variablesStart = 0x4000_0000;
        public const int PointerTableStart = 0x6000_0000;
        private const int _stringSize = 20;
        private const int _stringCharacters = 8;
        private const int _stringLength = 12;

        // Below are null pointers plus a field's offset - nothing a script writes there can be meant.
        private const int _engineStart = 0x1_0000;

        // A zCArray read (ReadZCArray) holds no more elements: LeGo's arrays of a game are far smaller.
        private const int _maxArrayElements = 1 << 16;

        private readonly Action<int, int> _reportEngineAccess;
        private readonly Func<Encoding> _getEncoding;

        private readonly SortedList<int, byte[]> _heap = new();
        private readonly Dictionary<int, Stack<int>> _freeBySize = new();
        private int _nextHeapAddress = _heapStart;

        private readonly Dictionary<int, string> _strings = new();
        private readonly Dictionary<int, int> _charactersOf = new();
        private readonly Dictionary<int, int> _engineValues = new();
        // Block start -> the game object behind it (AllocMapped).
        private readonly Dictionary<int, IMemoryMapped> _mapped = new();

        private sealed class Variable
        {
            public DaedalusSymbol Symbol;
            public DaedalusInstance Owner;
            public int ElementSize;
            public int Size;
            public int End;
        }

        private readonly SortedList<int, Variable> _variables = new();
        private readonly Dictionary<(int, object), int> _variableAddresses = new();
        private int _nextVariableAddress = _variablesStart;

        private Func<int, int> _getPointer;
        private int _pointerCount;

        // ZenKit keeps every transient instance alive forever: one per address, not one per "ptr to instance".
        private readonly Dictionary<int, DaedalusInstance> _instances = new();
        private readonly Dictionary<int, int> _itemAddresses = new();
        // The script instance an engine object in our memory stands for (SetInstanceId).
        private readonly Dictionary<int, int> _instanceIds = new();
        private readonly Dictionary<DaedalusInstance, int> _gameObjectAddresses = new();
        private int _lastFieldAddress;

        /// <param name="reportEngineAccess">Address and size of an access to memory that isn't ours.</param>
        /// <param name="getEncoding">The installation's code page. Read on every use: the language is detected later.</param>
        public VmVirtualMemory(Action<int, int> reportEngineAccess, Func<Encoding> getEncoding)
        {
            _getEncoding = getEncoding;
            _reportEngineAccess = reportEngineAccess;
        }

        /// <param name="getPointer">The pointer at an index of the table.</param>
        public void SetPointerTable(Func<int, int> getPointer, int count)
        {
            _getPointer = getPointer;
            _pointerCount = count;
        }

        public int Alloc(int size)
        {
            if (size <= 0)
                return 0;

            size = (size + 3) & ~3;
            if (!_freeBySize.TryGetValue(size, out var free) || !free.TryPop(out var address))
            {
                address = _nextHeapAddress;
                _nextHeapAddress += size;
            }
            _heap.Add(address, new byte[size]);
            return address;
        }

        /// <summary>
        /// A block of size bytes whose fields <paramref name="fields"/> maps to an object of the game (an engine
        /// object the scripts found: MEM_SearchVobByName). Its other fields are plain bytes.
        /// </summary>
        public int AllocMapped(int size, IMemoryMapped fields)
        {
            var address = Alloc(size);
            if (address != 0)
                _mapped[address] = fields;
            return address;
        }

        /// <returns>False if no block starts there.</returns>
        public bool Free(int address)
        {
            if (!_heap.TryGetValue(address, out var block))
                return false;

            _mapped.Remove(address);
            RemoveStrings(address, block.Length);
            _instanceIds.Remove(address);
            _heap.Remove(address);
            if (!_freeBySize.TryGetValue(block.Length, out var free))
                _freeBySize[block.Length] = free = new Stack<int>();
            free.Push(address);
            return true;
        }

        public int Realloc(int address, int newSize)
        {
            var newAddress = Alloc(newSize);
            if (!_heap.TryGetValue(address, out var old))
                return newAddress;

            if (newAddress != 0)
                CopyBytes(address, newAddress, Math.Min(old.Length, newSize));
            Free(address);
            return newAddress;
        }

        public int ReadInt(int address)
        {
            if (TryReadStringField(address, out var field))
                return field;
            if (TryGetBlock(address, 4, out var block, out var offset))
                return TryGetMapped(address, offset, out var fields) && fields.TryRead(offset, out var mapped)
                    ? mapped
                    : BitConverter.ToInt32(block, offset);
            if (TryGetVariable(address, out var variable, out var element))
                return variable.Symbol.Type switch
                {
                    DaedalusDataType.Float => BitConverter.SingleToInt32Bits(
                        variable.Symbol.GetFloat(element, variable.Owner)),
                    _ => variable.Symbol.GetInt(element, variable.Owner)
                };

            if (address >= PointerTableStart && address - PointerTableStart < _pointerCount * 4L)
                return _getPointer((address - PointerTableStart) / 4);
            if (_engineValues.TryGetValue(address, out var value))
                return value;
            _reportEngineAccess(address, 4);
            return 0;
        }

        public void WriteInt(int address, int value)
        {
            if (TryGetBlock(address, 4, out var block, out var offset))
            {
                if (!TryGetMapped(address, offset, out var fields) || !fields.TryWrite(offset, value))
                    BitConverter.TryWriteBytes(new Span<byte>(block, offset, 4), value);
            }
            else if (TryGetVariable(address, out var variable, out var element))
            {
                if (variable.Symbol.Type == DaedalusDataType.Float)
                    variable.Symbol.SetFloat(BitConverter.Int32BitsToSingle(value), element, variable.Owner);
                else if (variable.Symbol.Type != DaedalusDataType.String)
                    variable.Symbol.SetInt(value, element, variable.Owner);
            }
            else if (IsEngineAddress(address))
            {
                _engineValues[address] = value;
            }
        }

        public int ReadByte(int address)
        {
            if (TryGetBlock(address, 1, out var block, out var offset))
                return block[offset];
            var shift = 8 * (address & 3);
            return (ReadInt(address & ~3) >> shift) & 0xFF;
        }

        public void WriteByte(int address, int value)
        {
            if (TryGetBlock(address, 1, out var block, out var offset))
            {
                block[offset] = (byte)value;
                return;
            }
            var shift = 8 * (address & 3);
            WriteInt(address & ~3, ReadInt(address & ~3) & ~(0xFF << shift) | (value & 0xFF) << shift);
        }

        public void CopyBytes(int source, int destination, int size)
        {
            if (size <= 0)
                return;

            if (TryGetBlock(source, size, out var from, out var fromOffset) &&
                TryGetBlock(destination, size, out var to, out var toOffset))
                Buffer.BlockCopy(from, fromOffset, to, toOffset, size);
            else
                for (var i = 0; i < size; i++)
                    WriteByte(destination + i, ReadByte(source + i));

            for (var i = 0; i + 4 <= size && _strings.Count > 0; i += 4)
                if (_strings.TryGetValue(source + i, out var text))
                    _strings[destination + i] = text;
                else
                    _strings.Remove(destination + i);
        }

        public void Clear(int address, int size)
        {
            for (var i = 0; i < size; i++)
                WriteByte(address + i, 0);
            RemoveStrings(address, size);
        }

        public void SwapBytes(int first, int second, int size)
        {
            for (var i = 0; i < size; i++)
            {
                var value = ReadByte(first + i);
                WriteByte(first + i, ReadByte(second + i));
                WriteByte(second + i, value);
            }
        }

        /// <summary>
        /// Length or character pointer of a zString the scripts filled, or of a string variable.
        /// </summary>
        private bool TryReadStringField(int address, out int value)
        {
            value = 0;
            int start;
            if (TryGetVariable(address, out var variable, out var element))
            {
                if (variable.Symbol.Type != DaedalusDataType.String)
                    return false;
                start = variable.End - variable.Size + element * _stringSize;
            }
            else if (_strings.Count > 0 && _strings.ContainsKey(address - _stringLength))
                start = address - _stringLength;
            else if (_strings.Count > 0 && _strings.ContainsKey(address - _stringCharacters))
                start = address - _stringCharacters;
            else
                return false;

            var characters = _getEncoding().GetBytes(ReadString(start));
            switch (address - start)
            {
                case _stringLength:
                    value = characters.Length;
                    return true;
                case _stringCharacters when characters.Length > 0:
                    value = CharactersAt(start, characters);
                    return true;
                default:
                    return true;
            }
        }

        private int CharactersAt(int stringAddress, byte[] characters)
        {
            if (_charactersOf.TryGetValue(stringAddress, out var address))
                Free(address);
            _charactersOf[stringAddress] = address = Alloc(characters.Length + 1);
            characters.CopyTo(_heap[address], 0);
            return address;
        }

        /// <summary>
        /// The text of the zString at this address - or plain characters up to a zero, if no zString was written there.
        /// </summary>
        public string ReadString(int address)
        {
            if (_strings.TryGetValue(address, out var text))
                return text;
            if (TryGetVariable(address, out var variable, out var element))
                return variable.Symbol.Type == DaedalusDataType.String
                    ? variable.Symbol.GetString(element, variable.Owner)
                    : string.Empty;
            if (!TryGetBlock(address, 1, out var block, out var offset))
                return string.Empty;

            var end = offset;
            while (end < block.Length && block[end] != 0)
                end++;
            return _getEncoding().GetString(block, offset, end - offset);
        }

        public void WriteString(int address, string value)
        {
            if (TryGetVariable(address, out var variable, out var element))
            {
                if (variable.Symbol.Type == DaedalusDataType.String)
                    variable.Symbol.SetString(value, element, variable.Owner);
                return;
            }
            if (TryGetBlock(address, 1, out _, out _) || IsEngineAddress(address))
                _strings[address] = value;
        }

        /// <summary>
        /// Reads <paramref name="length"/> raw bytes as text.
        /// </summary>
        public string ReadBytes(int address, int length)
        {
            return TryGetBlock(address, length, out var block, out var offset)
                ? _getEncoding().GetString(block, offset, length)
                : string.Empty;
        }

        /// <summary>
        /// The elements of the zCArray (of ints or pointers) at this address - empty for 0. At most 65536: a count read
        /// from memory that isn't an array must not allocate gigabytes.
        /// </summary>
        public int[] ReadZCArray(int address)
        {
            if (address == 0)
                return Array.Empty<int>();

            var elements = ReadInt(address + ZenGineAddresses.ZCArrayOffsets.Array);
            var count = Math.Clamp(ReadInt(address + ZenGineAddresses.ZCArrayOffsets.NumInArray), 0,
                _maxArrayElements);
            var result = new int[count];
            for (var i = 0; i < count; i++)
                result[i] = ReadInt(elements + i * 4);
            return result;
        }

        /// <summary>
        /// The zCArray at this address holds these elements: in its own memory, a larger one if they don't fit.
        /// </summary>
        public void WriteZCArray(int address, IReadOnlyList<int> elements)
        {
            if (address == 0)
                return;

            var array = ReadInt(address + ZenGineAddresses.ZCArrayOffsets.Array);
            if (elements.Count > ReadInt(address + ZenGineAddresses.ZCArrayOffsets.NumAlloc))
            {
                array = Realloc(array, elements.Count * 4);
                WriteInt(address + ZenGineAddresses.ZCArrayOffsets.Array, array);
                WriteInt(address + ZenGineAddresses.ZCArrayOffsets.NumAlloc, elements.Count);
            }
            for (var i = 0; i < elements.Count; i++)
                WriteInt(array + i * 4, elements[i]);
            WriteInt(address + ZenGineAddresses.ZCArrayOffsets.NumInArray, elements.Count);
        }

        /// <summary>
        /// The address of an item of the game: "pointer to instance" gives the item itself back.
        /// </summary>
        public int AddressOfItem(DaedalusInstance item)
        {
            if (!_itemAddresses.TryGetValue(item.Index, out var address))
                _itemAddresses[item.Index] = address = Alloc(4);
            _instances[address] = item;
            return address;
        }

        /// <summary>
        /// The address of an object of the game the engine hands to scripts (the NPCs of an engine hook: ECX, the
        /// attacker): "pointer to instance" gives the object itself back, so its fields and externals work on it. A
        /// block of size bytes lies there, for scripts reading the engine object's other fields (zeros).
        /// </summary>
        public int AddressOfGameObject(DaedalusInstance instance, int size)
        {
            if (!_gameObjectAddresses.TryGetValue(instance, out var address))
                _gameObjectAddresses[instance] = address = Alloc(Math.Max(4, size));
            _instances[address] = instance;
            return address;
        }

        /// <summary>
        /// The script instance whose fields are the memory at this address. The same one for the same address.
        /// </summary>
        public DaedalusInstance InstanceAt(int address)
        {
            if (address == 0)
                return null;
            if (!_instances.TryGetValue(address, out var instance))
            {
                var memoryInstance = new MemoryInstance(address, this);
                _instances[address] = instance = DaedalusInstance.CreateTransient(memoryInstance);
                // ZenKit hands externals a new wrapper of the same native instance: its user data finds the address.
                instance.UserData = memoryInstance;
            }
            return instance;
        }

        /// <summary>
        /// The block at this address is the engine object of a script instance (Itm_GetPtr: an oCItem of ITMI_GOLD).
        /// Hlp_GetInstanceID on the instance _^ makes of it gives that instance, like the engine's oCItem::instanz.
        /// </summary>
        public void SetInstanceId(int address, int instanceIndex)
        {
            _instanceIds[address] = instanceIndex;
        }

        /// <summary>
        /// The script instance behind an instance made by <see cref="InstanceAt"/>, set by
        /// <see cref="SetInstanceId"/>. False for anything else - NPCs, items, ... of the game have their own index.
        /// </summary>
        public static bool TryGetInstanceId(DaedalusInstance instance, out int instanceIndex)
        {
            instanceIndex = -1;
            return instance?.UserData is MemoryInstance memoryInstance &&
                   memoryInstance.Memory._instanceIds.TryGetValue(memoryInstance.Address, out instanceIndex);
        }

        /// <summary>
        /// The address of a script variable, one element of an array or an instance's field.
        /// </summary>
        /// <param name="owner">The instance of a field, null for a variable.</param>
        public int AddressOf(DaedalusSymbol symbol, int element, DaedalusInstance owner)
        {
            if (!symbol.IsMember)
                owner = null;
            else if (TryGetFieldAddress(symbol, (ushort)element, owner, out var fieldAddress))
                return fieldAddress;

            var key = (symbol.Index, owner == null ? null : owner.UserData ?? owner.Index);
            var elementSize = symbol.Type == DaedalusDataType.String ? _stringSize : 4;
            if (!_variableAddresses.TryGetValue(key, out var address))
            {
                _variableAddresses[key] = address = _nextVariableAddress;
                var size = Math.Max(1, symbol.Size) * elementSize;
                _nextVariableAddress += size;
                _variables[address] = new Variable
                {
                    Symbol = symbol, ElementSize = elementSize, Size = size, End = _nextVariableAddress
                };
            }
            _variables[address].Owner = owner;
            return address + element * elementSize;
        }

        /// <summary>
        /// The address behind an instance made by <see cref="InstanceAt"/>. False for NPCs, items, ... of the game.
        /// </summary>
        /// <param name="firstField">The first field of the instance's class.</param>
        public bool TryGetAddress(DaedalusInstance instance, DaedalusSymbol firstField, out int address)
        {
            if (!TryGetFieldAddress(firstField, 0, instance, out address))
                return false;
            address -= (int)firstField.OffsetAsMember;
            return true;
        }

        /// <summary>
        /// A field of one of our memory instances: ZenKit doesn't say which instance is behind its own wrapper, but
        /// reading the field asks that instance - it leaves the address.
        /// </summary>
        private bool TryGetFieldAddress(DaedalusSymbol symbol, ushort element, DaedalusInstance owner, out int address)
        {
            _lastFieldAddress = 0;
            switch (symbol.Type)
            {
                case DaedalusDataType.String:
                    symbol.GetString(element, owner);
                    break;
                case DaedalusDataType.Float:
                    symbol.GetFloat(element, owner);
                    break;
                default:
                    symbol.GetInt(element, owner);
                    break;
            }
            address = _lastFieldAddress;
            return address != 0;
        }

        private bool TryGetBlock(int address, int size, out byte[] block, out int offset)
        {
            block = null;
            offset = 0;
            if (address < _heapStart || address >= _nextHeapAddress)
                return false;

            var index = IndexBefore(_heap.Keys, address);
            if (index < 0)
                return false;

            block = _heap.Values[index];
            offset = address - _heap.Keys[index];
            return offset + size <= block.Length;
        }

        /// <param name="offset">The address' offset in its heap block (TryGetBlock).</param>
        private bool TryGetMapped(int address, int offset, out IMemoryMapped fields)
        {
            fields = null;
            return _mapped.Count > 0 && _mapped.TryGetValue(address - offset, out fields);
        }

        private bool TryGetVariable(int address, out Variable variable, out ushort element)
        {
            variable = null;
            element = 0;
            if (address < _variablesStart || address >= _nextVariableAddress)
                return false;

            var index = IndexBefore(_variables.Keys, address);
            variable = _variables.Values[index];
            element = (ushort)((address - _variables.Keys[index]) / variable.ElementSize);
            return address < variable.End;
        }

        private static int IndexBefore(IList<int> sorted, int address)
        {
            var low = 0;
            var high = sorted.Count - 1;
            while (low <= high)
            {
                var middle = (low + high) / 2;
                if (sorted[middle] <= address)
                    low = middle + 1;
                else
                    high = middle - 1;
            }
            return high;
        }

        private static bool IsEngineAddress(int address)
        {
            return address is < 0 or >= _engineStart and < _heapStart;
        }

        private void RemoveStrings(int address, int size)
        {
            for (var i = 0; i < size && _strings.Count > 0; i += 4)
                _strings.Remove(address + i);
        }

        /// <summary>
        /// A script class laid over an address.
        /// </summary>
        private sealed class MemoryInstance : IDaedalusTransientInstance
        {
            private readonly int _address;
            private readonly VmVirtualMemory _memory;

            public int Address => _address;
            public VmVirtualMemory Memory => _memory;

            public MemoryInstance(int address, VmVirtualMemory memory)
            {
                _address = address;
                _memory = memory;
            }

            public int GetInt(DaedalusSymbol symbol, ushort element)
            {
                return _memory.ReadInt(FieldAddress(symbol, element, 4));
            }

            public void SetInt(DaedalusSymbol symbol, ushort element, int value)
            {
                _memory.WriteInt(FieldAddress(symbol, element, 4), value);
            }

            public float GetFloat(DaedalusSymbol symbol, ushort element)
            {
                return BitConverter.Int32BitsToSingle(_memory.ReadInt(FieldAddress(symbol, element, 4)));
            }

            public void SetFloat(DaedalusSymbol symbol, ushort element, float value)
            {
                _memory.WriteInt(FieldAddress(symbol, element, 4), BitConverter.SingleToInt32Bits(value));
            }

            public string GetString(DaedalusSymbol symbol, ushort element)
            {
                return _memory.ReadString(FieldAddress(symbol, element, _stringSize));
            }

            public void SetString(DaedalusSymbol symbol, ushort element, string value)
            {
                _memory.WriteString(FieldAddress(symbol, element, _stringSize), value);
            }

            private int FieldAddress(DaedalusSymbol symbol, ushort element, int elementSize)
            {
                var address = _address + (int)symbol.OffsetAsMember + element * elementSize;
                _memory._lastFieldAddress = address;
                return address;
            }
        }
    }
}
