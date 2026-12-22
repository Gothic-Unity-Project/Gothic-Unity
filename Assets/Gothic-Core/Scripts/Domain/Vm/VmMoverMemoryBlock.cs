using System;
using Gothic.Core.Logging;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Vm
{
    /// <summary>
    /// The fields of Ikarus' zCMover a script may read or write, mapped to the mover's VOB: moverState (is it moving?),
    /// moveSpeed and stayOpenTimeSec. The Chronicles Of Myrtana (a Gothic 2 mod) waits on moverState for a mover it
    /// triggered to arrive, and slows gates and platforms down with moveSpeed. MoverAdapter keeps the VOB's state up
    /// to date and moves at its speed. With no mover behind the block (another world), the block's bytes are read.
    /// </summary>
    public class VmMoverMemoryBlock : IMemoryMapped
    {
        private readonly string _name;
        private readonly Func<IMover> _getMover;
        private readonly int _moverStateOffset;
        private readonly int _moveSpeedOffset;
        private readonly int _stayOpenTimeOffset;

        /// <param name="name">The mover's name, for the log.</param>
        /// <param name="getMover">The mover now, null if there is none.</param>
        /// <param name="moverStateOffset">zCMover.moverState in the scripts' class, -1 if it has none.</param>
        /// <param name="moveSpeedOffset">zCMover.moveSpeed, -1 if none.</param>
        /// <param name="stayOpenTimeOffset">zCMover.stayOpenTimeSec, -1 if none.</param>
        public VmMoverMemoryBlock(string name, Func<IMover> getMover, int moverStateOffset, int moveSpeedOffset,
            int stayOpenTimeOffset)
        {
            _name = name;
            _getMover = getMover;
            _moverStateOffset = moverStateOffset;
            _moveSpeedOffset = moveSpeedOffset;
            _stayOpenTimeOffset = stayOpenTimeOffset;
        }

        public bool TryRead(int offset, out int value)
        {
            value = 0;
            if (!IsMapped(offset))
                return false;

            var mover = _getMover();
            if (mover == null)
                return false;

            if (offset == _moverStateOffset)
                value = mover.MoverState;
            else if (offset == _moveSpeedOffset)
                value = BitConverter.SingleToInt32Bits(mover.Speed);
            else
                value = BitConverter.SingleToInt32Bits((float)mover.StayOpenTime.TotalSeconds);
            return true;
        }

        /// <summary>
        /// moveSpeed and stayOpenTimeSec go into the mover. moverState is the engine's to keep - written, it stays
        /// in the block's bytes, but reads still show the mover's state.
        /// </summary>
        public bool TryWrite(int offset, int value)
        {
            if (offset != _moveSpeedOffset && offset != _stayOpenTimeOffset)
                return false;

            var mover = _getMover();
            if (mover == null)
                return false;

            var number = BitConverter.Int32BitsToSingle(value);
            if (offset == _moveSpeedOffset)
            {
                Logger.Log($"[Ikarus] Mover {_name}: moveSpeed {mover.Speed} -> {number} (script).", LogCat.Vob);
                mover.Speed = number;
            }
            else
            {
                Logger.Log($"[Ikarus] Mover {_name}: stayOpenTimeSec {mover.StayOpenTime.TotalSeconds} -> " +
                           $"{number} (script).", LogCat.Vob);
                mover.StayOpenTime = TimeSpan.FromSeconds(Math.Max(0f, number));
            }
            return true;
        }

        private bool IsMapped(int offset)
        {
            return offset >= 0 &&
                   (offset == _moverStateOffset || offset == _moveSpeedOffset || offset == _stayOpenTimeOffset);
        }
    }
}
