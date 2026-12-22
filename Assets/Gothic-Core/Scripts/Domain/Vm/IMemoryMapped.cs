namespace Gothic.Core.Domain.Vm
{
    /// <summary>
    /// A block of the scripts' memory (VmVirtualMemory.AllocMapped) whose fields are an object of the game: reading or
    /// writing such a field reads or writes the object, like the engine's memory. Fields it doesn't map are plain bytes.
    /// </summary>
    public interface IMemoryMapped
    {
        /// <param name="offset">Bytes from the start of the block.</param>
        /// <returns>False if the field isn't mapped: the block's bytes are read.</returns>
        bool TryRead(int offset, out int value);

        /// <returns>False if the field isn't mapped: the value goes into the block's bytes.</returns>
        bool TryWrite(int offset, int value);
    }
}
