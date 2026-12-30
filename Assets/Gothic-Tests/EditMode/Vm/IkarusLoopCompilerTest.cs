using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Gothic.Core.Domain.Vm;
using NUnit.Framework;
using ZenKit;

namespace Gothic.Tests.EditMode.Vm
{
    /// <summary>
    /// Ikarus' loops run as often as the script says. The scripts here are compiled by hand: a few symbols and the
    /// instructions Gothic's own compiler writes for a loop.
    /// </summary>
    public class IkarusLoopCompilerTest
    {
        private const byte _add = 0;
        private const byte _less = 7;
        private const byte _assign = 9;
        private const byte _equal = 16;
        private const byte _addAssign = 19;
        private const byte _return = 60;
        private const byte _call = 61;
        private const byte _pushInt = 64;
        private const byte _pushVar = 65;
        private const byte _jumpIfZero = 76;
        private const byte _setInstance = 80;

        private const int _allowNullInstances = 1;

        // Symbols, in the order of the file
        private const int _end = 0;
        private const int _break = 1;
        private const int _continue = 2;
        private const int _while = 3;
        private const int _repeat = 5;
        private const int _test = 8;
        private const int _i = 9;
        private const int _sum = 10;
        private const int _j = 11;
        private const int _stackPosition = 13;
        private const int _stackPositionField = 14;
        private const int _label = 15;

        private const int _whileAddress = 0;
        private const int _repeatAddress = 1;

        [Test]
        public void WhileRunsUntilItsConditionIsFalse()
        {
            // while(i < 5); i += 1; sum += i; end;
            var result = Run(c => c.While(5, () => c.Add(_i, 1).AddVariable(_sum, _i)));
            Assert.AreEqual(1 + 2 + 3 + 4 + 5, result);
        }

        [Test]
        public void ContinueChecksTheConditionAgain()
        {
            // while(i < 5); i += 1; if (i == 3) { continue; }; sum += i; end;
            var result = Run(c => c.While(5, () => c.Add(_i, 1).If(_i, 3, _continue).AddVariable(_sum, _i)));
            Assert.AreEqual(1 + 2 + 4 + 5, result);
        }

        [Test]
        public void BreakLeavesTheLoop()
        {
            var result = Run(c => c.While(5, () => c.Add(_i, 1).If(_i, 3, _break).AddVariable(_sum, _i)));
            Assert.AreEqual(1 + 2, result);
        }

        [Test]
        public void RepeatCountsFromZeroToTheLimit()
        {
            // repeat(i, 4); sum += i; end;
            var result = Run(c => c.Repeat(_i, 4, () => c.AddVariable(_sum, _i)));
            Assert.AreEqual(0 + 1 + 2 + 3, result);
        }

        [Test]
        public void RepeatWithoutRoundsSkipsItsBody()
        {
            Assert.AreEqual(0, Run(c => c.Repeat(_i, 0, () => c.Add(_sum, 1))));
        }

        [Test]
        public void ContinueInRepeatTakesTheNextRound()
        {
            var result = Run(c => c.Repeat(_i, 4, () => c.If(_i, 1, _continue).AddVariable(_sum, _i)));
            Assert.AreEqual(0 + 2 + 3, result);
        }

        [Test]
        public void LoopsInLoopsKeepTheirOwnLimit()
        {
            var result = Run(c => c.Repeat(_i, 3, () => c.Repeat(_j, 4, () => c.Add(_sum, 1))));
            Assert.AreEqual(12, result);
        }

        [Test]
        public void StackPositionJumpsBack()
        {
            // label = MEM_StackPos.position; if (i < 5) { i += 1; sum += i; MEM_StackPos.position = label; };
            var result = Run(c => c.PositionLoop(5, () => c.Add(_i, 1).AddVariable(_sum, _i)));
            Assert.AreEqual(1 + 2 + 3 + 4 + 5, result);
        }

        [Test]
        public void EndlessLoopIsLeft()
        {
            // while(i < 5); end;
            Assert.AreEqual(0, Run(c => c.While(5, () => { })));
        }

        [Test]
        public void ScriptWithoutLoopsStaysTheSame()
        {
            var file = Build(c => c.Add(_sum, 1));
            Assert.AreSame(file, IkarusLoopCompiler.Compile(file).Data);
        }

        private static int Run(Action<Code> body)
        {
            var result = IkarusLoopCompiler.Compile(Build(body));
            Assert.Greater(result.LoopCount, 0);
            Assert.IsEmpty(result.SkippedAddresses);
            var vm = new DaedalusVm(new Read(result.Data), _allowNullInstances);
            return vm.Call<int>("TEST");
        }

        private static byte[] Build(Action<Code> body)
        {
            var code = new Code();
            code.Emit(_return).Emit(_return); // WHILE and REPEAT
            var testAddress = code.Position;
            code.Set(_i, 0).Set(_sum, 0).Set(_j, 0);
            body(code);
            code.Emit(_pushVar, _sum).Emit(_return);

            var file = new MemoryStream();
            var writer = new BinaryWriter(file);
            const int integer = 2 << 12;
            const int function = 5 << 12;
            const int constant = 1 << 16;
            const int withReturn = 2 << 16;
            const int member = 4 << 16;
            var symbols = new List<(string Name, int Offset, int Properties, int? Value, int Parent)>
            {
                ("END", 0, 1 | integer | constant, -72, -1),
                ("BREAK", 0, 1 | integer | constant, -42, -1),
                ("CONTINUE", 0, 1 | integer | constant, -23, -1),
                ("WHILE", 0, 1 | function | constant, _whileAddress, -1),
                ("WHILE.B", 0, 1 | integer, 0, -1),
                ("REPEAT", 0, 2 | function | constant, _repeatAddress, -1),
                ("REPEAT.VARIABLE", 0, 1 | integer, 0, -1),
                ("REPEAT.LIMIT", 0, 1 | integer, 0, -1),
                ("TEST", 2, function | constant | withReturn, testAddress, -1),
                ("I", 0, 1 | integer, 0, -1),
                ("SUM", 0, 1 | integer, 0, -1),
                ("J", 0, 1 | integer, 0, -1),
                ("MEMINT_STACKPOS", 4, 1 | 4 << 12, 0, -1),
                ("MEM_STACKPOS", 0, 7 << 12, 0, 12),
                ("MEMINT_STACKPOS.POSITION", 0, 1 | integer | member, null, 12),
                ("LABEL", 0, 1 | integer, 0, -1)
            };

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
            writer.Write(code.Position);
            writer.Write(code.ToArray());
            return file.ToArray();
        }

        private sealed class Code
        {
            private readonly MemoryStream _stream = new();

            public int Position => (int)_stream.Position;

            public byte[] ToArray()
            {
                return _stream.ToArray();
            }

            public Code Emit(byte op)
            {
                _stream.WriteByte(op);
                return this;
            }

            public Code Emit(byte op, int value)
            {
                _stream.WriteByte(op);
                _stream.Write(BitConverter.GetBytes(value), 0, 4);
                return this;
            }

            public Code Set(int variable, int value)
            {
                return Emit(_pushInt, value).Emit(_pushVar, variable).Emit(_assign);
            }

            public Code Add(int variable, int value)
            {
                return Emit(_pushInt, value).Emit(_pushVar, variable).Emit(_addAssign);
            }

            public Code AddVariable(int variable, int added)
            {
                return Emit(_pushVar, added).Emit(_pushVar, variable).Emit(_addAssign);
            }

            public Code If(int variable, int value, int keyword)
            {
                Emit(_pushInt, value).Emit(_pushVar, variable).Emit(_equal);
                return Emit(_jumpIfZero, Position + 10).Emit(_pushVar, keyword);
            }

            public void While(int limit, Action body)
            {
                Emit(_pushInt, limit).Emit(_pushVar, _i).Emit(_less).Emit(_call, _whileAddress);
                body();
                Emit(_pushVar, _end);
            }

            public void Repeat(int variable, int limit, Action body)
            {
                // The limit is an expression: 0 + limit
                Emit(_pushVar, variable).Emit(_pushInt, limit).Emit(_pushInt, 0).Emit(_add).Emit(_call, _repeatAddress);
                body();
                Emit(_pushVar, _end);
            }

            public void PositionLoop(int limit, Action body)
            {
                Emit(_setInstance, _stackPosition).Emit(_pushVar, _stackPositionField).Emit(_pushVar, _label)
                    .Emit(_assign);
                Emit(_pushInt, limit).Emit(_pushVar, _i).Emit(_less);
                var jump = Position;
                Emit(_jumpIfZero, 0);
                body();
                Emit(_pushVar, _label).Emit(_setInstance, _stackPosition).Emit(_pushVar, _stackPositionField)
                    .Emit(_assign);

                var end = Position;
                _stream.Position = jump;
                Emit(_jumpIfZero, end);
                _stream.Position = end;
            }
        }
    }
}
