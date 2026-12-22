using System;
using System.Text;
using Gothic.Core.Domain.Vm;
using Gothic.Core.Models.Vm;
using NUnit.Framework;
using ZenKit.Vobs;

namespace Gothic.Tests.EditMode.Vm
{
    /// <summary>
    /// MEM_SearchVobByName's mover block: Ikarus' zCMover fields moverState, moveSpeed and stayOpenTimeSec read and
    /// write the mover's VOB, the other fields are plain bytes. Offsets are those of The Chronicles Of Myrtana's
    /// zCMover (a Gothic 2 mod).
    /// </summary>
    public class IkarusMoverMemoryTest
    {
        private const int _moverSize = 624;
        private const int _vtable = 0;
        private const int _moverState = 404;
        private const int _moveSpeed = 428;
        private const int _stayOpenTime = 432;

        private VmVirtualMemory _memory;

        [SetUp]
        public void SetUp()
        {
            _memory = new VmVirtualMemory((_, _) => { }, () => Encoding.ASCII);
        }

        private int CreateBlock(Func<IMover> getMover)
        {
            return _memory.AllocMapped(_moverSize,
                new VmMoverMemoryBlock("MG104_MOVER_GATE_SLOW", getMover, _moverState, _moveSpeed, _stayOpenTime));
        }

        [Test]
        public void MoverState_IsReadFromTheMoverEveryTime()
        {
            var mover = new Mover { MoverState = (int)VmGothicEnums.MoverState.Closed };
            var address = CreateBlock(() => mover);

            Assert.AreEqual((int)VmGothicEnums.MoverState.Closed, _memory.ReadInt(address + _moverState));

            mover.MoverState = (int)VmGothicEnums.MoverState.Opening;
            Assert.AreEqual((int)VmGothicEnums.MoverState.Opening, _memory.ReadInt(address + _moverState));
        }

        [Test]
        public void MoverState_WrittenByAScript_StaysTheMovers()
        {
            var mover = new Mover { MoverState = (int)VmGothicEnums.MoverState.Opening };
            var address = CreateBlock(() => mover);

            _memory.WriteInt(address + _moverState, (int)VmGothicEnums.MoverState.Open);

            Assert.AreEqual((int)VmGothicEnums.MoverState.Opening, mover.MoverState);
            Assert.AreEqual((int)VmGothicEnums.MoverState.Opening, _memory.ReadInt(address + _moverState));
        }

        [Test]
        public void MoveSpeed_WrittenAsFloatBits_SlowsTheMover()
        {
            var mover = new Mover { Speed = 0.75f };
            var address = CreateBlock(() => mover);

            Assert.AreEqual(0.75f, BitConverter.Int32BitsToSingle(_memory.ReadInt(address + _moveSpeed)));

            _memory.WriteInt(address + _moveSpeed, BitConverter.SingleToInt32Bits(30f / 1000f));

            Assert.AreEqual(0.03f, mover.Speed, 1e-6f);
            Assert.AreEqual(0.03f, BitConverter.Int32BitsToSingle(_memory.ReadInt(address + _moveSpeed)), 1e-6f);
        }

        [Test]
        public void StayOpenTime_IsTheMoversInSeconds()
        {
            var mover = new Mover { StayOpenTime = TimeSpan.FromSeconds(2) };
            var address = CreateBlock(() => mover);

            Assert.AreEqual(2f, BitConverter.Int32BitsToSingle(_memory.ReadInt(address + _stayOpenTime)), 1e-4f);

            _memory.WriteInt(address + _stayOpenTime, BitConverter.SingleToInt32Bits(5f));

            Assert.AreEqual(5d, mover.StayOpenTime.TotalSeconds, 1e-3);
        }

        [Test]
        public void OtherFields_ArePlainBytes()
        {
            var mover = new Mover { Speed = 0.75f };
            var address = CreateBlock(() => mover);

            _memory.WriteInt(address + _vtable, 8627324);

            Assert.AreEqual(8627324, _memory.ReadInt(address + _vtable));
            Assert.AreEqual(0.75f, mover.Speed);
        }

        [Test]
        public void NoMover_ReadsAndWritesTheBlocksBytes()
        {
            var address = CreateBlock(() => null);

            Assert.AreEqual(0, _memory.ReadInt(address + _moverState), "no mover: not moving (zeros)");

            _memory.WriteInt(address + _moveSpeed, BitConverter.SingleToInt32Bits(0.3f));
            Assert.AreEqual(0.3f, BitConverter.Int32BitsToSingle(_memory.ReadInt(address + _moveSpeed)));
        }

        [Test]
        public void FreedBlock_IsNoLongerMapped()
        {
            var mover = new Mover { MoverState = (int)VmGothicEnums.MoverState.Closing };
            var address = CreateBlock(() => mover);

            Assert.IsTrue(_memory.Free(address));
            var reused = _memory.Alloc(_moverSize);

            Assert.AreEqual(address, reused, "same size: the freed block is handed out again");
            Assert.AreEqual(0, _memory.ReadInt(reused + _moverState));
        }
    }
}
