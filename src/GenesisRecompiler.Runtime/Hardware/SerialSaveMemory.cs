namespace GenesisRecompiler.Runtime.Hardware;

internal sealed class SerialSaveMemory
{
    private enum Transfer
    {
        Idle,
        Address,
        Write,
        Read
    }

    private const int AddressMask = 127;
    private const int PageMask = 3;
    private readonly byte[] storage;
    private Transfer transfer;
    private byte lines = 3;
    private byte output = 1;
    private int address;
    private int bits;
    private int received;

    public SerialSaveMemory(byte[] storage)
    {
        this.storage = storage;
        Array.Fill(storage, (byte)0xFF, 0, AddressMask + 1);
    }

    public byte Read()
    {
        return (byte)(lines & output);
    }

    public void Write(byte value)
    {
        var previous = lines;
        lines = (byte)(value & 3);
        if (previous == 3 && lines == 2)
        {
            transfer = Transfer.Address;
            bits = 0;
            received = 0;
        }
        else if (previous == 2 && lines == 3)
        {
            transfer = Transfer.Idle;
        }

        if ((lines & 2) == 0)
        {
            output = 1;
        }
        else if ((previous & 2) == 0 && transfer != Transfer.Idle)
        {
            Clock(lines & 1);
        }
    }

    private void Clock(int data)
    {
        if (bits < 8)
        {
            if (transfer == Transfer.Read)
            {
                output = (byte)((storage[address] >> (7 - bits)) & 1);
            }
            else
            {
                received = (received << 1) | data;
            }
            bits++;
            return;
        }

        switch (transfer)
        {
            case Transfer.Address:
                address = received >> 1;
                transfer = (received & 1) switch { 0 => Transfer.Write, _ => Transfer.Read };
                output = 0;
                break;
            case Transfer.Write:
                storage[address] = (byte)received;
                address = (address & ~PageMask) | ((address + 1) & PageMask);
                output = 0;
                break;
            case Transfer.Read:
                address = (address + 1) & AddressMask;
                if (data != 0)
                {
                    transfer = Transfer.Idle;
                }
                break;
        }
        bits = 0;
        received = 0;
    }
}
