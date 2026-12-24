using System;
using System.Collections.Generic;
using System.Text;

namespace Gothic.Core.Domain.Audio
{
    /// <summary>
    /// The Chronicles Of Myrtana's music data (played by its native KmLib.dll with BASS in the original): Daedalus
    /// instances of "class MUSICTRACK { FILENAME, LOOPOFFSETDURATION, FADEOUTSLIDEDURATION, FADEINSLIDEDURATION, ... }"
    /// and "class MUSICZONE { DAY, NIGHT, DAYFIGHT, NIGHTFIGHT, ... }" (the tracks' symbol indices). ZenKit only
    /// initializes its own instance types, so the assignments are read from the instances' bytecode in GOTHIC.DAT -
    /// they are plain "member = constant;" lines.
    /// </summary>
    public static class KmMusicScriptReader
    {
        public const string TrackClass = "MUSICTRACK";
        public const string ZoneClass = "MUSICZONE";

        public sealed class Track
        {
            public string Name;
            public string File;
            public int LoopOffsetMs;
            public int FadeOutMs;
            public int FadeInMs;
        }

        public sealed class Zone
        {
            public string Name;
            public string Day;
            public string Night;
            public string DayFight;
            public string NightFight;
        }

        public sealed class Data
        {
            public readonly Dictionary<string, Track> Tracks = new(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, Zone> Zones = new(StringComparer.OrdinalIgnoreCase);
        }

        private const int _typeInt = 2;
        private const int _typeString = 3;
        private const int _typeClass = 4;
        private const int _typePrototype = 6;
        private const int _typeInstance = 7;
        private const int _flagMember = 4;

        private sealed class Symbol
        {
            public string Name;
            public int Type;
            public int Flags;
            public int[] Ints;
            public string[] Strings;
            public int Address = -1;
            public int Parent;
        }

        /// <summary>
        /// Null when the script has no KmLib music classes (every other game and mod).
        /// </summary>
        public static Data TryRead(byte[] gothicDat)
        {
            if (gothicDat == null || gothicDat.Length < 8)
                return null;

            var pos = 1;
            var symbols = ReadSymbols(gothicDat, ref pos);
            var codeSize = ReadInt(gothicDat, ref pos);
            if (codeSize < 0 || pos + codeSize > gothicDat.Length)
                return null;
            var code = new ArraySegment<byte>(gothicDat, pos, codeSize);

            var trackClass = FindClass(symbols, TrackClass);
            var zoneClass = FindClass(symbols, ZoneClass);
            if (trackClass < 0 || zoneClass < 0)
                return null;

            var data = new Data();
            for (var i = 0; i < symbols.Count; i++)
            {
                var symbol = symbols[i];
                if (symbol.Type != _typeInstance || symbol.Address < 0)
                    continue;

                var owningClass = GetClass(symbols, i);
                if (owningClass != trackClass && owningClass != zoneClass)
                    continue;

                var values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                // A prototype's body runs before the instance's own.
                var parent = symbol.Parent;
                if (parent >= 0 && parent < symbols.Count && symbols[parent].Type == _typePrototype)
                    ReadAssignments(code, symbols, symbols[parent].Address, values);
                ReadAssignments(code, symbols, symbol.Address, values);

                if (owningClass == trackClass)
                {
                    data.Tracks[symbol.Name] = new Track
                    {
                        Name = symbol.Name,
                        File = values.TryGetValue("FILENAME", out var file) ? file as string : null,
                        LoopOffsetMs = GetInt(values, "LOOPOFFSETDURATION"),
                        FadeOutMs = GetInt(values, "FADEOUTSLIDEDURATION"),
                        FadeInMs = GetInt(values, "FADEINSLIDEDURATION")
                    };
                }
                else
                {
                    data.Zones[symbol.Name] = new Zone
                    {
                        Name = symbol.Name,
                        Day = GetTrackName(symbols, values, "DAY"),
                        Night = GetTrackName(symbols, values, "NIGHT"),
                        DayFight = GetTrackName(symbols, values, "DAYFIGHT"),
                        NightFight = GetTrackName(symbols, values, "NIGHTFIGHT")
                    };
                }
            }

            return data;
        }

        private static int GetInt(Dictionary<string, object> values, string member)
        {
            return values.TryGetValue(member, out var value) && value is int i ? i : 0;
        }

        private static string GetTrackName(List<Symbol> symbols, Dictionary<string, object> values, string member)
        {
            var index = GetInt(values, member);
            return index > 0 && index < symbols.Count ? symbols[index].Name : null;
        }

        private static int FindClass(List<Symbol> symbols, string name)
        {
            for (var i = 0; i < symbols.Count; i++)
            {
                if (symbols[i].Type == _typeClass && symbols[i].Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
            return -1;
        }

        private static int GetClass(List<Symbol> symbols, int index)
        {
            for (var depth = 0; depth < 4 && index >= 0 && index < symbols.Count; depth++)
            {
                var symbol = symbols[index];
                if (symbol.Type == _typeClass)
                    return index;
                index = symbol.Parent;
            }
            return -1;
        }

        /// <summary>
        /// "member = value;" compiles to: push value (pushi int / pushv constant or instance), pushv member, movi/movs.
        /// </summary>
        private static void ReadAssignments(ArraySegment<byte> code, List<Symbol> symbols, int address,
            Dictionary<string, object> values)
        {
            const byte ret = 60, call = 61, callExternal = 62, pushInt = 64, pushVar = 65, pushInstance = 67;
            const byte jump = 75, jumpIfZero = 76, setInstance = 80, pushArrayVar = 245, assignInt = 9,
                assignString = 70;

            var stack = new List<(bool IsSymbol, int Value)>();
            var p = address;
            for (var guard = 0; guard < 4096 && p >= 0 && p < code.Count; guard++)
            {
                var op = code.Array![code.Offset + p];
                switch (op)
                {
                    case ret:
                        return;
                    case pushInt:
                        stack.Add((false, BitConverter.ToInt32(code.Array, code.Offset + p + 1)));
                        p += 5;
                        continue;
                    case pushVar:
                    case pushInstance:
                        stack.Add((true, BitConverter.ToInt32(code.Array, code.Offset + p + 1)));
                        p += 5;
                        continue;
                    case pushArrayVar:
                        stack.Add((true, BitConverter.ToInt32(code.Array, code.Offset + p + 1)));
                        p += 6;
                        continue;
                    case call:
                    case callExternal:
                    case jump:
                    case jumpIfZero:
                    case setInstance:
                        stack.Clear();
                        p += 5;
                        continue;
                    case assignInt:
                    case assignString:
                        if (stack.Count >= 2)
                        {
                            var target = stack[^1];
                            var value = stack[^2];
                            stack.RemoveRange(stack.Count - 2, 2);
                            if (target.IsSymbol && target.Value >= 0 && target.Value < symbols.Count)
                            {
                                var member = symbols[target.Value].Name;
                                var dot = member.LastIndexOf('.');
                                if (dot >= 0)
                                    values[member.Substring(dot + 1)] = Resolve(symbols, value);
                            }
                        }
                        p += 1;
                        continue;
                    default:
                        stack.Clear();
                        p += 1;
                        continue;
                }
            }
        }

        private static object Resolve(List<Symbol> symbols, (bool IsSymbol, int Value) value)
        {
            if (!value.IsSymbol)
                return value.Value;
            if (value.Value < 0 || value.Value >= symbols.Count)
                return 0;
            var symbol = symbols[value.Value];
            return symbol.Type switch
            {
                _typeString => symbol.Strings is { Length: > 0 } ? symbol.Strings[0] : string.Empty,
                _typeInt => symbol.Ints is { Length: > 0 } ? symbol.Ints[0] : 0,
                // An instance assigned to an int member: its symbol index (MUSICZONE.DAY = BEGINNING_03).
                _ => value.Value
            };
        }

        private static List<Symbol> ReadSymbols(byte[] d, ref int pos)
        {
            var count = ReadInt(d, ref pos);
            pos += count * 4; // sort table
            var symbols = new List<Symbol>(count);
            for (var i = 0; i < count; i++)
            {
                var symbol = new Symbol();
                if (ReadInt(d, ref pos) != 0)
                    symbol.Name = ReadLine(d, ref pos);
                symbol.Name ??= string.Empty;
                ReadInt(d, ref pos); // offset / class size
                var props = ReadInt(d, ref pos);
                var elements = props & 0xFFF;
                symbol.Type = (props >> 12) & 0xF;
                symbol.Flags = (props >> 16) & 0x3F;
                pos += 20; // file index, lines, chars

                if ((symbol.Flags & _flagMember) == 0)
                {
                    switch (symbol.Type)
                    {
                        case 1: // float
                            pos += 4 * elements;
                            break;
                        case _typeInt:
                            symbol.Ints = new int[elements];
                            for (var e = 0; e < elements; e++)
                                symbol.Ints[e] = ReadInt(d, ref pos);
                            break;
                        case _typeString:
                            symbol.Strings = new string[elements];
                            for (var e = 0; e < elements; e++)
                                symbol.Strings[e] = ReadLine(d, ref pos);
                            break;
                        case _typeClass:
                            pos += 4;
                            break;
                        case 5:
                        case _typePrototype:
                        case _typeInstance:
                            symbol.Address = ReadInt(d, ref pos);
                            break;
                    }
                }
                symbol.Parent = ReadInt(d, ref pos);
                symbols.Add(symbol);
            }
            return symbols;
        }

        private static int ReadInt(byte[] d, ref int pos)
        {
            var value = BitConverter.ToInt32(d, pos);
            pos += 4;
            return value;
        }

        private static string ReadLine(byte[] d, ref int pos)
        {
            var end = Array.IndexOf(d, (byte)'\n', pos);
            if (end < 0)
                end = d.Length;
            // Byte = char (names and file names are ASCII; Encoding.Latin1 isn't in Unity's .NET profile).
            var builder = new StringBuilder(end - pos);
            for (var i = pos; i < end; i++)
                builder.Append((char)d[i]);
            pos = end + 1;
            return builder.ToString();
        }
    }
}
