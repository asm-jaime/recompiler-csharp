namespace NesRecompiler.Runtime;

public sealed partial class RecompiledMachine
{
    public byte Immediate(byte opcode, byte value, byte? replacement = null)
    {
        Fetch(opcode);
        PollIrq();
        Fetch(value);
        return replacement ?? value;
    }

    public byte ZeroPage(byte opcode, byte address)
    {
        Fetch(opcode);
        Fetch(address);
        return address;
    }

    public byte ZeroPageX(byte opcode, byte address) => IndexedZeroPage(opcode, address, State.X);
    public byte ZeroPageY(byte opcode, byte address) => IndexedZeroPage(opcode, address, State.Y);

    private byte IndexedZeroPage(byte opcode, byte address, byte index)
    {
        ZeroPage(opcode, address);
        Read(address);
        return (byte)(address + index);
    }

    public ushort Absolute(byte opcode, ushort address)
    {
        Fetch(opcode);
        Fetch((byte)address);
        Fetch((byte)(address >> 8));
        return address;
    }

    public ushort AbsoluteX(byte opcode, ushort address, bool alwaysRead = false)
    {
        return Indexed(Absolute(opcode, address), State.X, alwaysRead);
    }

    public ushort AbsoluteY(byte opcode, ushort address, bool alwaysRead = false)
    {
        return Indexed(Absolute(opcode, address), State.Y, alwaysRead);
    }

    private ushort Indexed(ushort address, byte index, bool alwaysRead)
    {
        var result = (ushort)(address + index);
        if (alwaysRead || (result >> 8) != (address >> 8))
        {
            Read((ushort)((address & 0xFF00) | (result & 0xFF)));
        }
        return result;
    }

    public ushort IndexedIndirect(byte opcode, byte pointer)
    {
        return ReadPointer(ZeroPageX(opcode, pointer));
    }

    public ushort IndirectIndexed(byte opcode, byte pointer, bool alwaysRead = false)
    {
        return Indexed(ReadPointer(ZeroPage(opcode, pointer)), State.Y, alwaysRead);
    }

    private ushort ReadPointer(byte pointer)
    {
        var low = ReadData(pointer);
        var high = ReadData((byte)(pointer + 1));
        return (ushort)(low | (high << 8));
    }

    public byte ReadOperand(ushort address)
    {
        PollIrq();
        return ReadData(address);
    }

    public void Store(ushort address, byte value)
    {
        PollIrq();
        Write(address, value);
    }

    public void ModifyMemory(ushort address, Func<byte, byte> operation)
    {
        var original = ReadData(address);
        Write(address, original);
        PollIrq();
        Write(address, operation(original));
    }

    public void ModifyAccumulator(byte opcode, Func<byte, byte> operation)
    {
        Implied(opcode);
        var value = operation(Accumulator);
        State = State with { Accumulator = value };
    }
}
