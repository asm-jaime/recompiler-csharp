namespace GenesisRecompiler.Runtime.Hardware;

internal sealed class CdProgramMemory
{
    private readonly byte[] program = new byte[0x80000];
    private readonly byte[] registers = new byte[0x30];

    public CdProgramMemory()
    {
        registers[1] = 2;
        registers[3] = 1;
    }

    public byte? Read(uint address)
    {
        if (address is >= 0xA12000 and < 0xA12030)
        {
            return registers[address - 0xA12000];
        }
        if (address is >= 0x20000 and < 0x40000 && (registers[1] & 2) != 0)
        {
            return program[Offset(address)];
        }
        return null;
    }

    public void Write(uint address, byte value)
    {
        switch (address)
        {
            case >= 0x20000 and < 0x40000 when (registers[1] & 2) != 0:
                program[Offset(address)] = value;
                break;
            case 0xA12001:
                registers[1] = (byte)(value & 3);
                if ((value & 1) == 0)
                {
                    registers[1] = 2;
                }
                break;
            case 0xA12002:
                registers[2] = value;
                break;
            case 0xA12003:
                registers[3] = (byte)((value & 0xC0) | (registers[3] & 3));
                if ((value & 2) != 0)
                {
                    registers[3] = (byte)((value & 0xC0) | 2);
                }
                break;
            case 0xA1200E:
            case >= 0xA12010 and < 0xA12020:
                registers[address - 0xA12000] = value;
                break;
        }
    }

    private uint Offset(uint address)
    {
        return ((uint)(registers[3] & 0xC0) << 11) | (address & 0x1FFFF);
    }
}
