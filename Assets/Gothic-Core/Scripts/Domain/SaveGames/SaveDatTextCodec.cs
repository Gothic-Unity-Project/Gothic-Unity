using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ZenKit;

namespace Gothic.Core.Domain.SaveGames
{
    /// <summary>
    /// ZenKit writes SAVEDAT.SAV as a line based ASCII archive (one key=type:value per line) and doesn't escape texts.
    /// A log text with a line break (e.g. a recipe list in The Chronicles of Myrtana 2.0, a Gothic 2 mod) ends its line
    /// early, and ZenKit can't read the save anymore. We store log texts with \ as \\ and line breaks as \n / \r, and
    /// decode them after loading. A SAVEDAT.SAV of an older build with such line breaks can be repaired.
    /// </summary>
    public static class SaveDatTextCodec
    {
        private const byte _backslash = (byte)'\\';
        private const byte _lineFeed = (byte)'\n';
        private const byte _carriageReturn = (byte)'\r';

        // Value types of ZenKit's ASCII archive (key=type:value).
        private static readonly HashSet<string> _entryTypes = new()
        {
            "string", "int", "float", "byte", "word", "enum", "bool", "color", "vec3", "raw", "rawFloat"
        };


        public static string Encode(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOfAny(new[] { '\\', '\n', '\r' }) < 0)
                return text;

            var builder = new StringBuilder(text.Length + 8);
            foreach (var c in text)
            {
                switch (c)
                {
                    case '\\':
                        builder.Append(@"\\");
                        break;
                    case '\n':
                        builder.Append(@"\n");
                        break;
                    case '\r':
                        builder.Append(@"\r");
                        break;
                    default:
                        builder.Append(c);
                        break;
                }
            }

            return builder.ToString();
        }

        /// <summary>
        /// Only \\, \n and \r are decoded. Any other backslash stays (texts of older saves weren't encoded).
        /// </summary>
        public static string Decode(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf('\\') < 0)
                return text;

            var builder = new StringBuilder(text.Length);
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                var next = i + 1 < text.Length ? text[i + 1] : '\0';
                if (c == '\\' && next is '\\' or 'n' or 'r')
                {
                    builder.Append(next switch
                    {
                        'n' => '\n',
                        'r' => '\r',
                        _ => '\\'
                    });
                    i++;
                }
                else
                    builder.Append(c);
            }

            return builder.ToString();
        }

        /// <summary>
        /// False (and topics unchanged) if no text needs to be encoded.
        /// </summary>
        public static bool TryEncode(List<SaveLogTopic> topics, out List<SaveLogTopic> encoded)
        {
            return TryConvert(topics, Encode, out encoded);
        }

        /// <summary>
        /// False (and topics unchanged) if no text needs to be decoded.
        /// </summary>
        public static bool TryDecode(List<SaveLogTopic> topics, out List<SaveLogTopic> decoded)
        {
            return TryConvert(topics, Decode, out decoded);
        }

        /// <summary>
        /// Builds a readable SAVEDAT.SAV from one an older build wrote with raw line breaks: a line which is no entry
        /// and no object belongs to the string entry before it. Then the file was written without encoding, and all
        /// its strings are encoded. False if there is no such line or it doesn't follow a string entry.
        /// </summary>
        public static bool TryRepair(byte[] archive, out byte[] repaired, out int lineBreakCount)
        {
            repaired = null;
            lineBreakCount = 0;

            var lines = SplitLines(archive, out var endsWithLineFeed);
            var bodyStart = FindBodyStart(lines);
            if (bodyStart < 0)
                return false;

            using var output = new MemoryStream(archive.Length + 1024);
            for (var i = 0; i < bodyStart; i++)
                WriteLine(output, lines[i]);

            for (var i = bodyStart; i < lines.Count; i++)
            {
                var line = lines[i];
                if (!TryGetStringValueStart(line, out var valueStart))
                {
                    if (!IsEntryOrObject(line) && !IsBlank(line))
                        return false;

                    WriteLine(output, line);
                    continue;
                }

                // The following lines up to the next entry or object are part of this string.
                var value = new List<byte>(line.Length - valueStart);
                value.AddRange(Slice(line, valueStart));
                while (i + 1 < lines.Count && !IsEntryOrObject(lines[i + 1]))
                {
                    value.Add(_lineFeed);
                    value.AddRange(lines[++i]);
                }

                // ZenKit's reader ends a line at \r too.
                lineBreakCount += value.FindAll(b => b is _lineFeed or _carriageReturn).Count;

                output.Write(line, 0, valueStart);
                WriteLine(output, EncodeBytes(value));
            }

            if (lineBreakCount == 0)
                return false;

            // WriteLine ended the last line with a line feed.
            if (!endsWithLineFeed && output.Length > 0)
                output.SetLength(output.Length - 1);

            repaired = output.ToArray();
            return true;
        }

        private static bool TryConvert(List<SaveLogTopic> topics, Func<string, string> convert,
            out List<SaveLogTopic> converted)
        {
            converted = null;
            var isChanged = false;
            var result = new List<SaveLogTopic>(topics.Count);
            foreach (var topic in topics)
            {
                var entries = topic.Entries?.ConvertAll(i => convert(i));
                var description = convert(topic.Description);
                isChanged |= description != topic.Description;
                for (var i = 0; i < (entries?.Count ?? 0); i++)
                    isChanged |= entries[i] != topic.Entries[i];

                result.Add(new SaveLogTopic
                {
                    Description = description,
                    Section = topic.Section,
                    Status = topic.Status,
                    Entries = entries ?? new List<string>()
                });
            }

            if (!isChanged)
                return false;

            converted = result;
            return true;
        }

        private static List<byte[]> SplitLines(byte[] archive, out bool endsWithLineFeed)
        {
            var lines = new List<byte[]>();
            var start = 0;
            for (var i = 0; i < archive.Length; i++)
            {
                if (archive[i] != _lineFeed)
                    continue;

                lines.Add(Slice(archive, start, i - start));
                start = i + 1;
            }

            endsWithLineFeed = start == archive.Length;
            if (!endsWithLineFeed)
                lines.Add(Slice(archive, start, archive.Length - start));

            return lines;
        }

        /// <summary>
        /// The header ends with "objects N" and END.
        /// </summary>
        private static int FindBodyStart(List<byte[]> lines)
        {
            for (var i = 0; i + 1 < lines.Count; i++)
            {
                var isObjectCount = ToText(lines[i]).StartsWith("objects ", StringComparison.Ordinal);
                if (isObjectCount && ToText(lines[i + 1]).Trim() == "END")
                    return i + 2;
            }

            return -1;
        }

        /// <summary>
        /// Like ZenKit's reader: the type is between the first = and the first : after it.
        /// </summary>
        private static bool TryGetStringValueStart(byte[] line, out int valueStart)
        {
            valueStart = -1;
            if (!TryGetEntryType(line, out var type, out var colon) || type != "string")
                return false;

            valueStart = colon + 1;
            return true;
        }

        private static bool IsEntryOrObject(byte[] line)
        {
            if (TryGetEntryType(line, out _, out _))
                return true;

            // Object begin "[name class version index]" or end "[]".
            var text = ToText(line).Trim();
            if (text == "[]")
                return true;
            if (text.Length < 2 || text[0] != '[' || text[^1] != ']')
                return false;

            var parts = text[1..^1].Split(' ');
            return parts.Length == 4 && ushort.TryParse(parts[2], out _) && uint.TryParse(parts[3], out _);
        }

        private static bool TryGetEntryType(byte[] line, out string type, out int colon)
        {
            type = null;
            colon = -1;

            var keyStart = 0;
            while (keyStart < line.Length && line[keyStart] is (byte)'\t' or (byte)' ')
                keyStart++;

            var equals = Array.IndexOf(line, (byte)'=', keyStart);
            if (equals <= keyStart)
                return false;
            for (var i = keyStart; i < equals; i++)
            {
                if (line[i] <= (byte)' ')
                    return false;
            }

            colon = Array.IndexOf(line, (byte)':', equals);
            if (colon < 0)
                return false;

            type = ToText(Slice(line, equals + 1, colon - equals - 1));
            return _entryTypes.Contains(type);
        }

        private static bool IsBlank(byte[] line)
        {
            return ToText(line).Trim().Length == 0;
        }

        private static byte[] EncodeBytes(List<byte> value)
        {
            var encoded = new List<byte>(value.Count + 8);
            foreach (var b in value)
            {
                switch (b)
                {
                    case _backslash:
                        encoded.Add(_backslash);
                        encoded.Add(_backslash);
                        break;
                    case _lineFeed:
                        encoded.Add(_backslash);
                        encoded.Add((byte)'n');
                        break;
                    case _carriageReturn:
                        encoded.Add(_backslash);
                        encoded.Add((byte)'r');
                        break;
                    default:
                        encoded.Add(b);
                        break;
                }
            }

            return encoded.ToArray();
        }

        private static void WriteLine(Stream output, byte[] line)
        {
            output.Write(line, 0, line.Length);
            output.WriteByte(_lineFeed);
        }

        private static byte[] Slice(byte[] bytes, int start, int length = -1)
        {
            if (length < 0)
                length = bytes.Length - start;

            var slice = new byte[length];
            Array.Copy(bytes, start, slice, 0, length);
            return slice;
        }

        /// <summary>
        /// Only for the ASCII structure (keys, types, brackets): other bytes don't need their code page.
        /// </summary>
        private static string ToText(byte[] bytes)
        {
            return Encoding.ASCII.GetString(bytes);
        }
    }
}
