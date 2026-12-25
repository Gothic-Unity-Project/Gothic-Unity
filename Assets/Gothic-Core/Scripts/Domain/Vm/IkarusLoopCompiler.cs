using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Gothic.Core.Domain.Vm
{
    /// <summary>
    /// Turns Ikarus' loops (while/repeat ... end, break, continue) in a compiled script file into plain jumps, before the
    /// VM loads it. Daedalus has no loops: Ikarus writes the jumps into the engine's memory when a loop runs for the
    /// first time (MEMINT_PrepareLoopsAndJumps). We have no such memory - every loop body ran exactly once. Same jumps
    /// here, only ahead of time:
    ///
    ///   while(c); body; end;       c; JumpIfZero out; body; Jump c; out:
    ///   repeat(i, n); body; end;   limit = n; i = 0; check: i &lt; limit; JumpIfZero out; body; i += 1; Jump check; out:
    ///
    ///   label = MEM_StackPos.position; ... MEM_StackPos.position = label;   Jump behind the first statement
    ///
    /// The replaced instructions are five bytes like a jump; what doesn't fit in their place is added at the end of the
    /// code, so no address of a script function changes. One variable is added (<see cref="CounterSymbol"/>): its first
    /// element counts the rounds of all loops, the others keep the limits. A loop that never ends - its condition reads
    /// engine memory we don't have - leaves after <see cref="MaxRounds"/> instead of freezing the game.
    ///
    /// LeGo's create(instance) runs an instance's constructor on memory it allocated. The VM runs a constructor on the
    /// instance used last and can't be called from outside: the ones handed to create/new get a function that says "use
    /// this instance" and goes on there (<see cref="GetConstructorFunction"/>). So do all of the mod's own classes: their
    /// index can come out of a variable (The Chronicles Of Myrtana's 244 recipes).
    ///
    /// "_@(instance)" hands over the instance's symbol index, "_@(variable)" the variable itself. An override can't tell
    /// them apart - the first kind calls MEM_InstToPtr instead.
    ///
    /// No Unity and no VM in here: bytes in, bytes out. Files without Ikarus' loops come back unchanged.
    /// </summary>
    public static class IkarusLoopCompiler
    {
        public const string CounterSymbol = "GOTHICUNITY_LOOPS";
        public const int MaxRounds = 3_000_000;
        /// <summary>
        /// Where the oCNpc of <see cref="RedirectNpcBitfieldAccess"/> lies in our virtual engine memory.
        /// </summary>
        public const int ScratchNpcAddress = 0x0100_0000;
        /// <summary>
        /// "Hlp_GetNpc(npc)" of a variable with the NPC's focus_vob (<see cref="RedirectNpcBitfieldAccess"/>)
        /// becomes "MEM_PtrToInst(this + the npc's symbol index)": the VM picks the NPC's oCNpc at run time
        /// (<see cref="TryGetNpcSymbol"/>).
        /// </summary>
        public const int NpcSymbolAddress = 0x0200_0000;
        private const int _maxNpcSymbols = 0x0100_0000;

        // An array element's index is one byte in the bytecode, element 0 is the round counter.
        private const int _maxRepeatLoops = 254;

        private const byte _opLess = 7;
        private const byte _opAssign = 9;
        private const byte _opAddAssign = 19;
        private const byte _opReturn = 60;
        private const byte _opCall = 61;
        private const byte _opCallExternal = 62;
        private const byte _opPushInt = 64;
        private const byte _opPushVar = 65;
        private const byte _opPushInstance = 67;
        private const byte _opJump = 75;
        private const byte _opJumpIfZero = 76;
        private const byte _opSetInstance = 80;
        private const byte _opPushArrayElement = 245;

        private const int _typeFloat = 1;
        private const int _typeInt = 2;
        private const int _typeString = 3;
        private const int _typeClass = 4;
        private const int _typeFunction = 5;
        private const int _typeInstance = 7;

        private const int _flagConst = 1;
        private const int _flagReturn = 2;
        private const int _flagMember = 4;

        private static readonly HashSet<string> _engineClasses = new(StringComparer.OrdinalIgnoreCase)
        {
            "C_NPC", "C_ITEM", "C_INFO", "C_MISSION", "C_SVM", "C_SPELL", "C_FOCUS", "C_GILVALUES", "C_ITEMREACT"
        };

        public readonly struct Result
        {
            public readonly byte[] Data;
            public readonly int LoopCount;
            /// <summary>Functions whose loops look different from what Ikarus expects. Left as they are.</summary>
            public readonly IReadOnlyList<int> SkippedAddresses;
            /// <summary>Accesses of oCNpc fields that read the C_NPC field now (RedirectNpcScriptFields).</summary>
            public readonly int NpcFieldCount;
            /// <summary>Hlp_GetNpc variables with focus_vob, in our memory now (RedirectNpcBitfieldAccess).</summary>
            public readonly int NpcVariableCount;

            public Result(byte[] data, int loopCount, IReadOnlyList<int> skippedAddresses, int npcFieldCount = 0,
                int npcVariableCount = 0)
            {
                Data = data;
                LoopCount = loopCount;
                SkippedAddresses = skippedAddresses;
                NpcFieldCount = npcFieldCount;
                NpcVariableCount = npcVariableCount;
            }
        }

        private struct Function
        {
            public int Parameters;
            public bool HasReturn;
        }

        private sealed class Script
        {
            public int SymbolCount;
            public int SymbolsEnd;
            public int CodeStart;
            public int CodeSize;
            public int While = -1;
            public int Repeat = -1;
            public int End = -1;
            public int Break = -1;
            public int Continue = -1;
            public int Create = -1;
            public int New = -1;
            public int AddressOf = -1;
            public int InstanceToPointer = -1;
            public int StackPosition = -1;
            public int StackPositionField = -1;
            public int GetNpc = -1;
            public int PtrToInstance = -1;
            public int NpcClass = -1;
            public int NpcBitfield = -1;
            public int NpcFocusVob = -1;
            public readonly Dictionary<int, Function> ByAddress = new();
            public readonly Dictionary<int, Function> ByIndex = new();
            public readonly HashSet<int> Starts = new();
            /// <summary>Instance symbol -> where its constructor's address stands in the file.</summary>
            public readonly Dictionary<int, int> Constructors = new();
            public readonly HashSet<int> Created = new();
            public int[] Parents;
            /// <summary>Classes of the mod itself, the engine makes no instances of them.</summary>
            public readonly HashSet<int> OwnClasses = new();
            /// <summary>Calls of _@ with an instance.</summary>
            public readonly List<int> InstanceAddresses = new();
            /// <summary>Fields of Ikarus' oCNpc and of C_NPC: symbol, offset in the oCNpc, type, elements.</summary>
            public readonly List<(int Symbol, int Offset, int Type, int Count)> EngineNpcFields = new();
            public readonly List<(int Symbol, int Offset, int Type, int Count)> ScriptNpcFields = new();
        }

        private sealed class Jump
        {
            public int From;
            public int To;
        }

        private sealed class Loop
        {
            public bool IsRepeat;
            public int Head;
            public int LimitStart;
            public int Call;
            public int End;
            public readonly List<int> Breaks = new();
            public readonly List<int> Continues = new();
        }

        /// <summary>
        /// The function that runs an instance's constructor. Not there if the constructor is empty.
        /// </summary>
        public static string GetConstructorFunction(int instanceSymbol)
        {
            return $"GOTHICUNITY_CREATE_{instanceSymbol}";
        }

        /// <summary>
        /// The NPC symbol (self, hero, ...) of an address <see cref="NpcSymbolAddress"/> stands for. False for others.
        /// </summary>
        public static bool TryGetNpcSymbol(int address, out int symbolIndex)
        {
            symbolIndex = address - NpcSymbolAddress;
            return symbolIndex is >= 0 and < _maxNpcSymbols;
        }

        public static Result Compile(byte[] dat)
        {
            var script = Parse(dat);
            if (script == null)
                return new Result(dat, 0, Array.Empty<int>());

            var npcVariableCount = RedirectNpcBitfieldAccess(dat, script);
            var npcFieldCount = RedirectNpcScriptFields(dat, script);
            var unchanged = new Result(dat, 0, Array.Empty<int>(), npcFieldCount, npcVariableCount);
            if (script.End < 0 || script.While < 0 && script.Repeat < 0)
                return unchanged;

            SkipEmptyConditions(dat, script);

            var skipped = new List<int>();
            var jumps = new List<Jump>();
            var loops = FindLoops(dat, script, jumps, skipped);
            var count = loops.Count + jumps.Count;
            return count == 0
                ? unchanged
                : new Result(Write(dat, script, loops, jumps), count, skipped, npcFieldCount, npcVariableCount);
        }

        /// <summary>
        /// "if (x = 5)" instead of "==": the assignment leaves nothing on the stack. Gothic reads 0 there and skips the
        /// block, ZenKit runs it (a gate guard's leftover line in Dolina Zombie). The conditional jump becomes a plain
        /// one, both have the same size.
        /// </summary>
        private static void SkipEmptyConditions(byte[] dat, Script script)
        {
            byte last = 0;
            var position = script.CodeStart;
            var end = script.CodeStart + script.CodeSize;
            while (position < end)
            {
                var operation = dat[position];
                if (operation == _opJumpIfZero && last == _opAssign)
                    dat[position] = _opJump;

                last = operation;
                position += SizeOf(operation);
            }
        }

        /// <summary>
        /// "her = Hlp_GetNpc(hero); her.bitfield = her.bitfield | MOVLOCK" (Ikarus' oCNpc, The Chronicles Of Myrtana's
        /// screen fades): oCNpc is a script-only class, ZenKit refuses its fields on the game's NPC ("illegal access of
        /// unbound member") and the script's every frame logs it. A variable that only ever gets this one field is
        /// pointed at a scratch oCNpc in our virtual memory instead. Same sizes: "pushi npc; callx Hlp_GetNpc" becomes
        /// "pushi scratch address; call MEM_PtrToInst". The movement lock is gone, nothing else is lost.
        ///
        /// A variable that reads the NPC's focus_vob and else only fields the engine has (no C_NPC twin,
        /// <see cref="RedirectNpcScriptFields"/>: The Chronicles Of Myrtana's pick-lock spell, "slf = Hlp_GetNpc(self);
        /// slf.focus_vob") gets "pushi <see cref="NpcSymbolAddress"/> + npc; call MEM_PtrToInst": which oCNpc that is
        /// (the player's, with his focus) is only known when it runs. Only with focus_vob: the player's oCNpc in our
        /// memory has nothing else to give.
        /// </summary>
        /// <returns>The number of variables of the second kind.</returns>
        private static int RedirectNpcBitfieldAccess(byte[] dat, Script script)
        {
            if (script.GetNpc < 0 || script.PtrToInstance < 0 || script.NpcClass < 0)
                return 0;

            var engineOnlyFields = script.EngineNpcFields.Select(field => field.Symbol).ToHashSet();
            engineOnlyFields.ExceptWith(FindTwinFields(script).Keys);

            var instructions = new List<int>();
            for (var position = 0; position < script.CodeSize; position += SizeOf(dat[script.CodeStart + position]))
                instructions.Add(position);
            var starts = script.Starts.OrderBy(start => start).ToList();

            int Operand(int instruction) => BitConverter.ToInt32(dat, script.CodeStart + instruction + 1);
            byte Op(int index) => dat[script.CodeStart + instructions[index]];

            var count = 0;
            for (var i = 1; i + 1 < instructions.Count; i++)
            {
                if (Op(i) != _opCallExternal || Operand(instructions[i]) != script.GetNpc ||
                    Op(i - 1) != _opPushInt || Op(i + 1) != _opPushInstance)
                    continue;

                var variable = Operand(instructions[i + 1]);
                if (variable < 0 || variable >= script.SymbolCount || script.Parents[variable] != script.NpcClass)
                    continue;

                // The variable's function: nothing else may use the variable than the bitfield (or engine fields).
                var position = instructions[i];
                var nextStart = starts.FindIndex(start => start > position);
                var end = nextStart < 0 ? script.CodeSize : starts[nextStart];
                var begin = nextStart < 0 ? starts.LastOrDefault() : nextStart == 0 ? 0 : starts[nextStart - 1];
                var isOnlyBitfield = script.NpcBitfield >= 0;
                var isOnlyEngineFields = true;
                var isReadingFocus = false;
                for (var j = 0; j < instructions.Count && (isOnlyEngineFields || isOnlyBitfield); j++)
                {
                    if (instructions[j] < begin || j == i + 1)
                        continue;
                    if (instructions[j] >= end)
                        break;

                    var op = Op(j);
                    if (op is not (_opPushInstance or _opSetInstance or _opPushVar) ||
                        Operand(instructions[j]) != variable)
                        continue;
                    var isField = op == _opSetInstance && j + 1 < instructions.Count &&
                                  Op(j + 1) is _opPushVar or _opPushArrayElement;
                    var field = isField ? Operand(instructions[j + 1]) : -1;
                    isOnlyEngineFields &= engineOnlyFields.Contains(field);
                    isReadingFocus |= field == script.NpcFocusVob;
                    isOnlyBitfield &= isField && Op(j + 1) == _opPushVar && field == script.NpcBitfield;
                }

                var pushedNpc = Operand(instructions[i - 1]);
                if (isOnlyBitfield)
                    BitConverter.GetBytes(ScratchNpcAddress).CopyTo(dat, script.CodeStart + instructions[i - 1] + 1);
                else if (isOnlyEngineFields && isReadingFocus && pushedNpc is >= 0 and < _maxNpcSymbols)
                {
                    BitConverter.GetBytes(NpcSymbolAddress + pushedNpc)
                        .CopyTo(dat, script.CodeStart + instructions[i - 1] + 1);
                    count++;
                }
                else
                    continue;

                dat[script.CodeStart + instructions[i]] = _opCall;
                BitConverter.GetBytes(script.PtrToInstance).CopyTo(dat, script.CodeStart + instructions[i] + 1);
            }
            return count;
        }

        /// <summary>
        /// oCNpc fields that are C_NPC fields (same offset and type, at least as many elements): oCNpc -> C_NPC field.
        /// </summary>
        private static Dictionary<int, int> FindTwinFields(Script script)
        {
            var twins = new Dictionary<int, int>();
            foreach (var engineField in script.EngineNpcFields)
            {
                foreach (var scriptField in script.ScriptNpcFields)
                {
                    if (scriptField.Offset != engineField.Offset || scriptField.Type != engineField.Type ||
                        scriptField.Count < engineField.Count)
                        continue;
                    twins[engineField.Symbol] = scriptField.Symbol;
                    break;
                }
            }
            return twins;
        }

        /// <summary>
        /// Ikarus' oCNpc is the engine's NPC object, and C_NPC lies inside it: oCNpc.attribute is C_NPC.attribute, at
        /// the same offset (oCNpc.aiscriptvars is C_NPC.aivar, ...). ZenKit refuses oCNpc's fields on the game's NPC
        /// ("illegal access of unbound member") - an engine hook (The Chronicles Of Myrtana's OnDamage hooks:
        /// attacker.protection of "var oCNpc attacker") read 0 and its writes were lost. Such an access reads the C_NPC
        /// field instead: on the game's NPC that is the NPC itself, on an oCNpc in our memory (a script class over an
        /// address) the same bytes as before. Fields without a C_NPC twin (bitfield, focus_vob, ...) stay as they are.
        /// Same sizes: only the field's symbol in "pushv" / "pusharr" changes.
        /// </summary>
        /// <returns>The number of instructions changed.</returns>
        private static int RedirectNpcScriptFields(byte[] dat, Script script)
        {
            var twins = FindTwinFields(script);
            if (twins.Count == 0)
                return 0;

            var count = 0;
            var end = script.CodeStart + script.CodeSize;
            for (var position = script.CodeStart; position < end; position += SizeOf(dat[position]))
            {
                if (dat[position] is not (_opPushVar or _opPushArrayElement) ||
                    !twins.TryGetValue(BitConverter.ToInt32(dat, position + 1), out var scriptField))
                    continue;
                BitConverter.GetBytes(scriptField).CopyTo(dat, position + 1);
                count++;
            }
            return count;
        }

        private static Script Parse(byte[] dat)
        {
            var script = new Script();
            var position = 1; // Version byte
            script.SymbolCount = BitConverter.ToInt32(dat, position);
            position += 4 + 4 * script.SymbolCount; // Sort table

            script.Parents = new int[script.SymbolCount];
            for (var i = 0; i < script.SymbolCount; i++)
            {
                var name = string.Empty;
                var isNamed = BitConverter.ToInt32(dat, position) != 0;
                position += 4;
                if (isNamed)
                {
                    var end = Array.IndexOf(dat, (byte)'\n', position);
                    name = Encoding.ASCII.GetString(dat, position, end - position);
                    position = end + 1;
                }

                var offset = BitConverter.ToInt32(dat, position);
                var properties = BitConverter.ToInt32(dat, position + 4);
                position += 28; // Offset, properties, five values about the source file
                var count = properties & 0xFFF;
                var type = (properties >> 12) & 0xF;
                var flags = (properties >> 16) & 0x3F;
                var value = 0;
                if ((flags & _flagMember) != 0 && name.StartsWith("OCNPC.", StringComparison.Ordinal))
                    script.EngineNpcFields.Add((i, offset, type, count));
                else if ((flags & _flagMember) != 0 && name.StartsWith("C_NPC.", StringComparison.Ordinal))
                    script.ScriptNpcFields.Add((i, offset, type, count));

                if ((flags & _flagMember) == 0)
                {
                    if (type is _typeFloat or _typeInt)
                        position += 4 * count;
                    else if (type == _typeString)
                        for (var s = 0; s < count; s++)
                            position = Array.IndexOf(dat, (byte)'\n', position) + 1;
                    else if (type is >= 4 and <= _typeInstance)
                    {
                        value = BitConverter.ToInt32(dat, position);
                        if (type == _typeInstance)
                            script.Constructors[i] = position;
                        position += 4;
                    }
                }
                script.Parents[i] = BitConverter.ToInt32(dat, position);
                position += 4;
                if (type == _typeClass && !_engineClasses.Contains(name))
                    script.OwnClasses.Add(i);

                if (type is _typeFunction or 6 or _typeInstance && (flags & _flagConst) != 0)
                    script.Starts.Add(value);
                if (type == _typeFunction)
                {
                    var function = new Function { Parameters = count, HasReturn = (flags & _flagReturn) != 0 };
                    script.ByIndex[i] = function;
                    if ((flags & _flagConst) != 0)
                        script.ByAddress[value] = function;
                }

                switch (name)
                {
                    case "WHILE" when type == _typeFunction && count == 1: script.While = value; break;
                    case "REPEAT" when type == _typeFunction && count == 2: script.Repeat = value; break;
                    case "CREATE" when type == _typeFunction && count == 1: script.Create = value; break;
                    case "NEW" when type == _typeFunction && count == 1: script.New = value; break;
                    case "_@" when type == _typeFunction && count == 1: script.AddressOf = value; break;
                    case "MEM_INSTTOPTR" when type == _typeFunction && count == 1:
                        script.InstanceToPointer = value;
                        break;
                    case "END" when type == _typeInt: script.End = i; break;
                    case "BREAK" when type == _typeInt: script.Break = i; break;
                    case "CONTINUE" when type == _typeInt: script.Continue = i; break;
                    case "MEM_STACKPOS" when type == _typeInstance: script.StackPosition = i; break;
                    case "HLP_GETNPC" when type == _typeFunction: script.GetNpc = i; break;
                    case "MEM_PTRTOINST" when type == _typeFunction && count == 1: script.PtrToInstance = value; break;
                    case "OCNPC" when type == _typeClass: script.NpcClass = i; break;
                    case "OCNPC.BITFIELD": script.NpcBitfield = i; break;
                    case "OCNPC.FOCUS_VOB": script.NpcFocusVob = i; break;
                    case "MEMINT_STACKPOS.POSITION": script.StackPositionField = i; break;
                }
            }

            script.SymbolsEnd = position;
            script.CodeSize = BitConverter.ToInt32(dat, position);
            script.CodeStart = position + 4;
            return script;
        }

        private static bool IsOfOwnClass(Script script, int symbol)
        {
            // Over at most a prototype
            for (var i = 0; i < 4 && symbol >= 0 && symbol < script.SymbolCount; i++)
            {
                if (script.OwnClasses.Contains(symbol))
                    return true;
                symbol = script.Parents[symbol];
            }
            return false;
        }

        private static List<Loop> FindLoops(byte[] dat, Script script, List<Jump> jumps, List<int> skipped)
        {
            var all = new List<Loop>();
            var instructions = new List<int>(); // Addresses of the current function's instructions
            var open = new Stack<Loop>();
            var found = new List<Loop>();
            var labels = new Dictionary<int, int>(); // Variable -> address behind "variable = MEM_StackPos.position"
            var isBroken = false;
            var address = 0;

            void FinishFunction()
            {
                if (isBroken || open.Count > 0)
                    skipped.Add(instructions[0]);
                else
                    all.AddRange(found);
                instructions.Clear();
                open.Clear();
                found.Clear();
                labels.Clear();
                isBroken = false;
            }

            while (address < script.CodeSize)
            {
                if (instructions.Count > 0 && script.Starts.Contains(address))
                    FinishFunction();

                var op = dat[script.CodeStart + address];
                var size = SizeOf(op);
                var value = size >= 5 ? BitConverter.ToInt32(dat, script.CodeStart + address + 1) : 0;
                instructions.Add(address);

                if (op == _opCall && (value == script.While || value == script.Repeat) && !isBroken)
                {
                    var loop = new Loop { Call = address, IsRepeat = value == script.Repeat };
                    var last = instructions.Count - 2;
                    var first = TraceArgument(dat, script, instructions, last);
                    if (first >= 0 && loop.IsRepeat)
                    {
                        loop.LimitStart = instructions[first];
                        last = first - 1;
                        // The loop variable itself, no value: i or one element of an array
                        first = last >= 0 && dat[script.CodeStart + instructions[last]] is _opPushVar or _opPushArrayElement
                            ? TraceArgument(dat, script, instructions, last)
                            : -1;
                    }

                    isBroken = first < 0;
                    if (!isBroken)
                    {
                        loop.Head = instructions[first];
                        open.Push(loop);
                        found.Add(loop);
                    }
                }
                else if (op == _opCall && (value == script.Create || value == script.New) && instructions.Count > 1)
                {
                    var argument = script.CodeStart + instructions[^2];
                    if (dat[argument] == _opPushInt)
                        script.Created.Add(BitConverter.ToInt32(dat, argument + 1));
                }
                else if (op == _opCall && value == script.AddressOf && instructions.Count > 1)
                {
                    if (dat[script.CodeStart + instructions[^2]] == _opPushInt)
                        script.InstanceAddresses.Add(address);
                }
                else if (op == _opPushVar && open.Count > 0)
                {
                    if (value == script.End)
                        open.Pop().End = address;
                    else if (value == script.Break)
                        open.Peek().Breaks.Add(address);
                    else if (value == script.Continue)
                        open.Peek().Continues.Add(address);
                }

                else if (op == _opAssign && instructions.Count >= 4)
                {
                    FindPositionJump(dat, script, instructions, labels, jumps);
                }

                address += size;
            }

            if (instructions.Count > 0)
                FinishFunction();
            return all;
        }

        /// <summary>
        /// The assignment at the end of the instructions: does it read or write MEM_StackPos.position?
        /// </summary>
        private static void FindPositionJump(byte[] dat, Script script, List<int> instructions,
            Dictionary<int, int> labels, List<Jump> jumps)
        {
            var start = instructions[^4];

            bool Is(int instruction, byte op, int symbol)
            {
                var position = script.CodeStart + instructions[instructions.Count - 4 + instruction];
                return dat[position] == op && (symbol < 0 || BitConverter.ToInt32(dat, position + 1) == symbol);
            }

            int Symbol(int instruction)
            {
                return BitConverter.ToInt32(dat, script.CodeStart + instructions[instructions.Count - 4 + instruction] + 1);
            }

            if (script.StackPosition < 0 || script.StackPositionField < 0)
                return;

            if (Is(0, _opSetInstance, script.StackPosition) && Is(1, _opPushVar, script.StackPositionField) &&
                Is(2, _opPushVar, -1))
                labels[Symbol(2)] = instructions[^1] + 1;
            else if (Is(0, _opPushVar, -1) && Is(1, _opSetInstance, script.StackPosition) &&
                     Is(2, _opPushVar, script.StackPositionField) && labels.TryGetValue(Symbol(0), out var target))
                jumps.Add(new Jump { From = start, To = target });
        }

        /// <summary>
        /// Goes back from the last instruction of an argument to its first one. -1: that's no plain expression.
        /// </summary>
        private static int TraceArgument(byte[] dat, Script script, List<int> instructions, int last)
        {
            var missing = 1;
            var i = last;
            for (; i >= 0 && missing > 0; i--)
            {
                var position = script.CodeStart + instructions[i];
                var op = dat[position];
                switch (op)
                {
                    case _opPushInt or _opPushVar or _opPushInstance or _opPushArrayElement:
                        missing--;
                        break;
                    case <= 8 or >= 11 and <= 18: // Two operands
                        missing++;
                        break;
                    case >= 30 and <= 33: // One operand
                    case _opSetInstance:
                        break;
                    case _opCall or _opCallExternal:
                        var target = BitConverter.ToInt32(dat, position + 1);
                        if (!(op == _opCall ? script.ByAddress : script.ByIndex).TryGetValue(target, out var function) ||
                            !function.HasReturn)
                            return -1;
                        missing += function.Parameters - 1;
                        break;
                    default:
                        return -1;
                }
            }

            if (missing > 0)
                return -1;
            // "instance.field": the instance is set right before its field is pushed
            while (i >= 0 && dat[script.CodeStart + instructions[i]] == _opSetInstance)
                i--;
            return i + 1;
        }

        private static byte[] Write(byte[] dat, Script script, List<Loop> loops, List<Jump> jumps)
        {
            var code = new byte[script.CodeSize];
            Buffer.BlockCopy(dat, script.CodeStart, code, 0, code.Length);

            var counter = script.SymbolCount;
            var added = new MemoryStream();
            var writer = new BinaryWriter(added);
            var repeats = 0;

            int Here() => script.CodeSize + (int)added.Position;

            void Emit(byte op, int value)
            {
                writer.Write(op);
                writer.Write(value);
            }

            void EmitLimit(byte slot)
            {
                Emit(_opPushArrayElement, counter);
                writer.Write(slot);
            }

            // Copies the loop variable's instructions - in their place is a jump soon.
            void EmitCode(int from, int to)
            {
                writer.Write(dat, script.CodeStart + from, to - from);
            }

            // Counts the round and leaves the loop if there were too many.
            void EmitRound(int next, int exit)
            {
                Emit(_opPushInt, 1);
                Emit(_opPushVar, counter);
                writer.Write(_opAddAssign);
                Emit(_opPushInt, MaxRounds);
                Emit(_opPushVar, counter);
                writer.Write(_opLess);
                Emit(_opJumpIfZero, exit);
                Emit(_opJump, next);
            }

            void Patch(int address, byte op, int target)
            {
                code[address] = op;
                Buffer.BlockCopy(BitConverter.GetBytes(target), 0, code, address + 1, 4);
            }

            foreach (var loop in loops)
            {
                var body = loop.Call + 5;
                var exit = loop.End + 5;
                int next;

                if (loop.IsRepeat)
                {
                    var slot = (byte)(1 + repeats++ % _maxRepeatLoops);

                    // limit = n; i = 0 - the limit's instructions can hold an inner jump target of no other loop, they
                    // are only moved.
                    var entry = Here();
                    EmitCode(loop.LimitStart, loop.Call);
                    EmitLimit(slot);
                    writer.Write(_opAssign);
                    Emit(_opPushInt, 0);
                    EmitCode(loop.Head, loop.LimitStart);
                    writer.Write(_opAssign);

                    var check = Here();
                    EmitLimit(slot);
                    EmitCode(loop.Head, loop.LimitStart);
                    writer.Write(_opLess);
                    Emit(_opJumpIfZero, exit);
                    Emit(_opJump, body);

                    next = Here();
                    Emit(_opPushInt, 1);
                    EmitCode(loop.Head, loop.LimitStart);
                    writer.Write(_opAddAssign);
                    EmitRound(check, exit);

                    Patch(loop.Head, _opJump, entry);
                }
                else
                {
                    next = Here();
                    EmitRound(loop.Head, exit);
                    Patch(loop.Call, _opJumpIfZero, exit);
                }

                Patch(loop.End, _opJump, next);
                foreach (var address in loop.Breaks)
                    Patch(address, _opJump, exit);
                foreach (var address in loop.Continues)
                    Patch(address, _opJump, next);
            }

            foreach (var jump in jumps)
            {
                var next = Here();
                EmitRound(jump.To, jump.From + 16); // Behind the assignment: three pushes and the operator
                Patch(jump.From, _opJump, next);
                // "label = MEM_StackPos.position" reads an engine object we don't have - nobody needs the value now
                Patch(jump.To - 16, _opJump, jump.To);
            }

            if (script.InstanceToPointer >= 0)
                foreach (var address in script.InstanceAddresses)
                    Patch(address, _opCall, script.InstanceToPointer);

            var constructors = new Dictionary<int, int>(); // Instance symbol -> address of its constructor function
            foreach (var symbol in script.Constructors.Keys)
                if (IsOfOwnClass(script, symbol))
                    script.Created.Add(symbol);
            foreach (var symbol in script.Created)
            {
                if (!script.Constructors.TryGetValue(symbol, out var position))
                    continue;
                var address = BitConverter.ToInt32(dat, position);
                if (address < 0 || address >= script.CodeSize || dat[script.CodeStart + address] == _opReturn)
                    continue;

                constructors[symbol] = Here();
                Emit(_opSetInstance, symbol);
                Emit(_opJump, address);
            }

            return Assemble(dat, script, code, added.ToArray(), constructors);
        }

        private static byte[] Assemble(byte[] dat, Script script, byte[] code, byte[] addedCode,
            Dictionary<int, int> constructors)
        {
            var result = new MemoryStream(dat.Length + addedCode.Length + 2048);
            var writer = new BinaryWriter(result);

            writer.Write(dat[0]);
            writer.Write(script.SymbolCount + 1 + constructors.Count);
            writer.Write(dat, 5, 4 * script.SymbolCount);
            for (var i = 0; i <= constructors.Count; i++)
                writer.Write(script.SymbolCount + i);
            var symbols = 5 + 4 * script.SymbolCount;
            writer.Write(dat, symbols, script.SymbolsEnd - symbols);

            // var int GOTHICUNITY_LOOPS[255];
            const int elements = _maxRepeatLoops + 1;
            writer.Write(1);
            writer.Write(Encoding.ASCII.GetBytes(CounterSymbol + "\n"));
            writer.Write(0);
            writer.Write(elements | (_typeInt << 12));
            for (var i = 0; i < 5 + elements; i++)
                writer.Write(0);
            writer.Write(-1);

            // func void GOTHICUNITY_CREATE_n()
            foreach (var constructor in constructors)
            {
                writer.Write(1);
                writer.Write(Encoding.ASCII.GetBytes(GetConstructorFunction(constructor.Key) + "\n"));
                writer.Write(0);
                writer.Write((_typeFunction << 12) | (_flagConst << 16));
                for (var i = 0; i < 5; i++)
                    writer.Write(0);
                writer.Write(constructor.Value);
                writer.Write(-1);
            }

            writer.Write(code.Length + addedCode.Length);
            writer.Write(code);
            writer.Write(addedCode);
            return result.ToArray();
        }

        private static int SizeOf(byte op)
        {
            return op switch
            {
                _opCall or _opCallExternal or _opPushInt or _opPushVar or _opPushInstance or _opJump or _opJumpIfZero
                    or _opSetInstance => 5,
                _opPushArrayElement => 6,
                _ => 1
            };
        }
    }
}
