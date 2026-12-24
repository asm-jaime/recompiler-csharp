namespace Ps1Recompiler.Runtime.Hardware;

public sealed class Reverb(byte[] memory, ushort[] registers)
{
    private const int First = 0xE0;
    private int start = 0x7FFF8;
    private int current = 0x7FFF8;
    private bool second;
    private int heldLeft;
    private int heldRight;

    public int Left { get; private set; }

    public int Right { get; private set; }

    public void Restart(int address)
    {
        start = address;
        current = address;
    }

    public void Process(int left, int right, bool enabled)
    {
        second = !second;
        if (second)
        {
            heldLeft = left;
            heldRight = right;
            return;
        }

        var inputLeft = (heldLeft + left >> 1) * Volume(0x1E) >> 15;
        var inputRight = (heldRight + right >> 1) * Volume(0x1F) >> 15;
        if (enabled)
        {
            Reflect(0x0A, 0x10, 0x0A, inputLeft);
            Reflect(0x0B, 0x11, 0x0B, inputRight);
            Reflect(0x12, 0x19, 0x12, inputLeft);
            Reflect(0x13, 0x18, 0x13, inputRight);
        }

        Left = Finish(0x0C, 0x0E, 0x14, 0x16, 0x1A, 0x1C, enabled) * (short)registers[0xC2] >> 15;
        Right = Finish(0x0D, 0x0F, 0x15, 0x17, 0x1B, 0x1D, enabled) * (short)registers[0xC3] >> 15;
        current += 2;
        if (current >= memory.Length)
        {
            current = start;
        }
    }

    private int Volume(int register)
    {
        return (short)registers[First + register];
    }

    private int Offset(int register)
    {
        return registers[First + register] * 8;
    }

    private int Address(int offset)
    {
        var address = current + offset;
        var size = memory.Length - start;
        if (address >= memory.Length)
        {
            address = start + (address - start) % size;
        }

        return address & 0x7FFFE;
    }

    private int Load(int offset)
    {
        var address = Address(offset);
        return (short)(memory[address] | memory[address + 1] << 8);
    }

    private void Store(int offset, int value)
    {
        var address = Address(offset);
        value = Math.Clamp(value, -0x8000, 0x7FFF);
        memory[address] = (byte)value;
        memory[address + 1] = (byte)(value >> 8);
    }

    private void Reflect(int target, int source, int previous, int input)
    {
        var last = Load(Math.Max(0, Offset(previous) - 2));
        var value = input + (Load(Offset(source)) * Volume(7) >> 15) - last;
        Store(Offset(target), (value * Volume(2) >> 15) + last);
    }

    private int Finish(int first, int comb, int third, int fourth, int filterOne, int filterTwo, bool enabled)
    {
        var sum = (Load(Offset(first)) * Volume(3) >> 15) + (Load(Offset(comb)) * Volume(4) >> 15)
            + (Load(Offset(third)) * Volume(5) >> 15) + (Load(Offset(fourth)) * Volume(6) >> 15);
        sum = Filter(sum, filterOne, 0, 8, enabled);
        return Filter(sum, filterTwo, 1, 9, enabled);
    }

    private int Filter(int value, int target, int displacement, int volume, bool enabled)
    {
        var offset = Offset(target);
        var delayed = Load(Math.Max(0, offset - Offset(displacement)));
        value = Math.Clamp(value - (delayed * Volume(volume) >> 15), -0x8000, 0x7FFF);
        if (enabled)
        {
            Store(offset, value);
        }

        return Math.Clamp((value * Volume(volume) >> 15) + delayed, -0x8000, 0x7FFF);
    }
}
