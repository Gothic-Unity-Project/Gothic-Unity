using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Gothic.Core.Domain.Vm;
using NUnit.Framework;

namespace Gothic.Tests.EditMode.Vm
{
    /// <summary>
    /// Ikarus' oCNpc fields that are C_NPC fields (same offset in the engine's NPC) read the C_NPC field, so they work
    /// on the game's NPCs. The script is compiled by hand: two classes, their fields and one function using them.
    /// "slf = Hlp_GetNpc(self); slf.focus_vob" (only the engine has it) gets the NPC's oCNpc in our memory.
    /// </summary>
    public class IkarusNpcFieldRedirectTest
    {
        private const byte _assignInstance = 74;
        private const byte _return = 60;
        private const byte _call = 61;
        private const byte _callExternal = 62;
        private const byte _pushInt = 64;
        private const byte _pushVar = 65;
        private const byte _pushInstance = 67;
        private const byte _setInstance = 80;
        private const byte _pushArrayElement = 245;

        // Symbols of BuildFocusScript, in the order of the file
        private const int _focusEngineAttribute = 3;
        private const int _focusVob = 4;
        private const int _getNpc = 5;
        private const int _slf = 8;
        private const int _self = 9;
        private const int _ptrToInstAddress = 27;

        // Symbols, in the order of the file
        private const int _scriptAttribute = 1;
        private const int _engineAttribute = 3;
        private const int _engineBitfield = 4;

        [Test]
        public void TwinFieldReadsTheScriptField()
        {
            var result = IkarusLoopCompiler.Compile(Build());

            Assert.AreEqual(1, result.NpcFieldCount);
            Assert.AreEqual(_scriptAttribute, BitConverter.ToInt32(result.Data, CodeStart(result.Data) + 1));
        }

        [Test]
        public void FieldWithoutTwinStaysTheSame()
        {
            var result = IkarusLoopCompiler.Compile(Build());

            // pusharr (6 bytes), then pushv oCNpc.bitfield
            Assert.AreEqual(_engineBitfield, BitConverter.ToInt32(result.Data, CodeStart(result.Data) + 6 + 1));
        }

        [Test]
        public void FocusVariableGetsTheNpcsEngineObject()
        {
            var result = IkarusLoopCompiler.Compile(BuildFocusScript(false));
            var code = result.Data.Length - _ptrToInstAddress - 1;

            Assert.AreEqual(1, result.NpcVariableCount);
            Assert.AreEqual(IkarusLoopCompiler.NpcSymbolAddress + _self, BitConverter.ToInt32(result.Data, code + 1));
            Assert.AreEqual(_call, result.Data[code + 5]);
            Assert.AreEqual(_ptrToInstAddress, BitConverter.ToInt32(result.Data, code + 6));
            Assert.IsTrue(IkarusLoopCompiler.TryGetNpcSymbol(IkarusLoopCompiler.NpcSymbolAddress + _self, out var npc));
            Assert.AreEqual(_self, npc);
        }

        [Test]
        public void FocusVariableWithTwinFieldStaysTheSame()
        {
            var result = IkarusLoopCompiler.Compile(BuildFocusScript(true));
            var code = result.Data.Length - _ptrToInstAddress - 1 - 11;

            Assert.AreEqual(0, result.NpcVariableCount);
            Assert.AreEqual(_self, BitConverter.ToInt32(result.Data, code + 1));
            Assert.AreEqual(_callExternal, result.Data[code + 5]);
        }

        private static int CodeStart(byte[] dat)
        {
            return dat.Length - 1 - 5 - 6;
        }

        /// <summary>
        /// TEST: "slf = Hlp_GetNpc(self); slf.focus_vob" (and slf.attribute[0] with a twin field), then MEM_PtrToInst.
        /// </summary>
        private static byte[] BuildFocusScript(bool isReadingTwinField)
        {
            var code = new MemoryStream();
            void Write(byte op, int operand)
            {
                code.WriteByte(op);
                code.Write(BitConverter.GetBytes(operand), 0, 4);
            }

            Write(_pushInt, _self);
            Write(_callExternal, _getNpc);
            Write(_pushInstance, _slf);
            code.WriteByte(_assignInstance);
            Write(_setInstance, _slf);
            Write(_pushVar, _focusVob);
            if (isReadingTwinField)
            {
                Write(_setInstance, _slf);
                Write(_pushArrayElement, _focusEngineAttribute);
                code.WriteByte(0);
            }
            code.WriteByte(_return);
            var ptrToInstAddress = (int)code.Length;
            code.WriteByte(_return);

            const int integer = 2 << 12;
            const int classType = 4 << 12;
            const int function = 5 << 12;
            const int instance = 7 << 12;
            const int constant = 1 << 16;
            const int returns = 2 << 16;
            const int member = 4 << 16;
            const int external = 8 << 16;
            var symbols = new List<(string Name, int Offset, int Properties, int? Value, int Parent)>
            {
                ("C_NPC", 1100, 1 | classType, 0, -1),
                ("C_NPC.ATTRIBUTE", 440, 8 | integer | member, null, 0),
                ("OCNPC", 2400, 3 | classType, 0, -1),
                ("OCNPC.ATTRIBUTE", 440, 8 | integer | member, null, 2),
                ("OCNPC.FOCUS_VOB", 1000, 1 | integer | member, null, 2),
                // An external's value is its address in the engine, outside the code.
                ("HLP_GETNPC", 0, 1 | function | constant | returns | external, 0x700_0000, -1),
                ("MEM_PTRTOINST", 0, 1 | function | constant | returns, ptrToInstAddress, -1),
                ("TEST", 0, function | constant, 0, -1),
                ("TEST.SLF", 0, instance, 0, 2),
                ("SELF", 0, instance, 0, 0)
            };

            var file = new MemoryStream();
            var writer = new BinaryWriter(file);
            writer.Write((byte)50);
            writer.Write(symbols.Count);
            foreach (var index in Enumerable.Range(0, symbols.Count))
                writer.Write(index);
            foreach (var symbol in symbols)
            {
                writer.Write(1);
                writer.Write(Encoding.ASCII.GetBytes(symbol.Name + "\n"));
                writer.Write(symbol.Offset);
                writer.Write(symbol.Properties);
                for (var i = 0; i < 5; i++)
                    writer.Write(0);
                if (symbol.Value.HasValue)
                    writer.Write(symbol.Value.Value);
                writer.Write(symbol.Parent);
            }
            writer.Write((int)code.Length);
            writer.Write(code.ToArray());
            return file.ToArray();
        }

        private static byte[] Build()
        {
            var code = new MemoryStream();
            code.WriteByte(_pushArrayElement);
            code.Write(BitConverter.GetBytes(_engineAttribute), 0, 4);
            code.WriteByte(2);
            code.WriteByte(_pushVar);
            code.Write(BitConverter.GetBytes(_engineBitfield), 0, 4);
            code.WriteByte(_return);

            const int integer = 2 << 12;
            const int classType = 4 << 12;
            const int function = 5 << 12;
            const int constant = 1 << 16;
            const int member = 4 << 16;
            var symbols = new List<(string Name, int Offset, int Properties, int? Value, int Parent)>
            {
                ("C_NPC", 1100, 1 | classType, 0, -1),
                ("C_NPC.ATTRIBUTE", 440, 8 | integer | member, null, 0),
                ("OCNPC", 2400, 2 | classType, 0, -1),
                ("OCNPC.ATTRIBUTE", 440, 8 | integer | member, null, 2),
                ("OCNPC.BITFIELD", 400, 1 | integer | member, null, 2),
                ("TEST", 0, function | constant, 0, -1)
            };

            var file = new MemoryStream();
            var writer = new BinaryWriter(file);
            writer.Write((byte)50);
            writer.Write(symbols.Count);
            foreach (var index in Enumerable.Range(0, symbols.Count))
                writer.Write(index);
            foreach (var symbol in symbols)
            {
                writer.Write(1);
                writer.Write(Encoding.ASCII.GetBytes(symbol.Name + "\n"));
                writer.Write(symbol.Offset);
                writer.Write(symbol.Properties);
                for (var i = 0; i < 5; i++)
                    writer.Write(0);
                if (symbol.Value.HasValue)
                    writer.Write(symbol.Value.Value);
                writer.Write(symbol.Parent);
            }
            writer.Write((int)code.Length);
            writer.Write(code.ToArray());
            return file.ToArray();
        }
    }
}
