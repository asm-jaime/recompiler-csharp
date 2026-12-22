namespace GenesisRecompiler.Decoding;

public sealed class StartupVectors(IInstructionMemory memory)
{
    public uint StackPointer => Long(0);

    public uint Entry
    {
        get
        {
            var reset = Long(4);
            if (reset == 0 && StackPointer == 0x444E4C44 && Long(12) == 0x200 && Long(16) == 0x200 && Long(20) == 0x200)
            {
                return 0x200;
            }
            return reset & 0xFFFFFF;
        }
    }

    private uint Long(uint address)
    {
        return ((uint)memory.ReadWord(address) << 16) | memory.ReadWord(address + 2);
    }
}
