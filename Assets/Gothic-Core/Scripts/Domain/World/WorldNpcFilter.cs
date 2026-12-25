using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;

namespace Gothic.Core.Domain.World
{
    /// <summary>
    /// NPCs stored inside a world file (.zen) in a layout ZenKit can't read: the whole world failed to load. Found with
    /// Dolina Zombie (Gothic 1 mod): 22 of them among 24000 objects, some of its main characters. They only have their
    /// name and place, everything else comes from their script - like an NPC a script inserts. The original games' worlds
    /// have none.
    /// </summary>
    public static class WorldNpcFilter
    {
        private static readonly byte[] _npcClass = Encoding.ASCII.GetBytes(" oCNpc:zCVob ");

        // Gothic's BinSafe archive: every value starts with its type.
        private const byte _typeString = 0x01;
        private const byte _typeFloat3 = 0x07;
        private const byte _typeByte = 0x04;
        private const byte _typeWord = 0x05;
        private const byte _typeRaw = 0x09;
        private const byte _typeRawFloat = 0x10;
        // A packed VOB: bounding box (6 floats), position (3 floats), rotation, flags.
        private const int _positionOffset = 24;

        /// <summary>
        /// Gives the NPCs in this copy of a world file a class name nobody knows - ZenKit skips such objects.
        /// </summary>
        /// <returns>The NPCs hidden now: their script instance and position (cm).</returns>
        public static List<(string Instance, Vector3 Position)> HideNpcs(byte[] world)
        {
            var npcs = new List<(string, Vector3)>();
            for (var i = 0; i <= world.Length - _npcClass.Length; i++)
            {
                if (world[i] != _npcClass[0] || !IsNpcClassAt(world, i))
                    continue;

                world[i + 1] = (byte)'X';
                i += _npcClass.Length - 1;
                npcs.Add(ReadNpc(world, i));
            }

            return npcs;
        }

        private static bool IsNpcClassAt(byte[] world, int position)
        {
            for (var i = 1; i < _npcClass.Length; i++)
            {
                if (world[position + i] != _npcClass[i])
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Reads on from the NPC's class name to the end of its object. Its instance is the last text in it.
        /// </summary>
        private static (string Instance, Vector3 Position) ReadNpc(byte[] world, int position)
        {
            var instance = string.Empty;
            var place = Vector3.Zero;
            position = Array.IndexOf(world, (byte)']', position) + 1;
            var depth = 0;
            while (position > 0 && position + 3 < world.Length)
            {
                var type = world[position++];
                if (type is not (_typeString or _typeRaw or _typeRawFloat))
                {
                    position += type switch { _typeByte => 1, _typeWord => 2, _typeFloat3 => 12, _ => 4 };
                    continue;
                }

                var length = BitConverter.ToUInt16(world, position);
                position += 2;
                if (position + length > world.Length)
                    break;

                if (type != _typeString)
                {
                    if (depth == 0 && place == Vector3.Zero && length >= _positionOffset + 12)
                        place = new Vector3(BitConverter.ToSingle(world, position + _positionOffset),
                            BitConverter.ToSingle(world, position + _positionOffset + 4),
                            BitConverter.ToSingle(world, position + _positionOffset + 8));
                }
                else
                {
                    var text = Encoding.ASCII.GetString(world, position, length);
                    if (text == "[]")
                    {
                        if (depth-- == 0)
                            break;
                    }
                    else if (text.StartsWith("[") && text.EndsWith("]"))
                        depth++;
                    else if (depth == 0)
                        instance = text;
                }

                position += length;
            }

            return (instance, place);
        }
    }
}
