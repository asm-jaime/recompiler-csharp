namespace Ps1Recompiler.Runtime.Hardware;

public sealed class MemoryCard : ISerialDevice
{
    public const int Size = 0x20000;
    private const int BlockSize = 128;
    private readonly byte[] data;
    private readonly byte[] incoming = new byte[BlockSize];
    private int step;
    private int block;
    private byte command;
    private byte checksum;
    private byte previous;
    private byte flag = 8;

    public MemoryCard(byte[]? contents = null)
    {
        if (contents is { Length: Size })
        {
            data = contents;
            return;
        }

        data = new byte[Size];
        Format();
    }

    public bool Changed { get; set; }

    public ReadOnlySpan<byte> Data => data;

    public void Deselect()
    {
        step = 0;
    }

    public (byte Reply, bool Acknowledged) Exchange(byte value)
    {
        var current = step++;
        var last = previous;
        previous = value;
        switch (current)
        {
            case 0:
                return (0xFF, value == 0x81);
            case 1:
                command = value;
                return (flag, value is 0x52 or 0x57 or 0x53);
            case 2:
                return (0x5A, true);
            case 3:
                return (0x5D, true);
        }

        return command switch
        {
            0x52 => ReadStep(current, value, last),
            0x57 => WriteStep(current, value, last),
            _ => IdentifyStep(current)
        };
    }

    private (byte, bool) IdentifyStep(int current)
    {
        return current switch
        {
            4 => (0x5C, true),
            5 => (0x5D, true),
            6 => (4, true),
            7 or 8 => (0, true),
            9 => (0x80, false),
            _ => (0xFF, false)
        };
    }

    private (byte, bool) ReadStep(int current, byte value, byte last)
    {
        switch (current)
        {
            case 4:
                block = value << 8;
                return (0, true);
            case 5:
                block |= value;
                checksum = (byte)(block >> 8 ^ block);
                return (last, true);
            case 6:
                return (0x5C, true);
            case 7:
                return (0x5D, true);
            case 8:
                return ((byte)(block >> 8), true);
            case 9:
                return ((byte)block, block < 1024);
            case < 10 + BlockSize:
                var stored = data[block * BlockSize + current - 10];
                checksum ^= stored;
                return (stored, true);
            case 10 + BlockSize:
                return (checksum, true);
            case 11 + BlockSize:
                return (0x47, false);
            default:
                return (0xFF, false);
        }
    }

    private (byte, bool) WriteStep(int current, byte value, byte last)
    {
        switch (current)
        {
            case 4:
                block = value << 8;
                return (0, true);
            case 5:
                block |= value;
                checksum = (byte)(block >> 8 ^ block);
                return (last, true);
            case < 6 + BlockSize:
                incoming[current - 6] = value;
                checksum ^= value;
                return (last, true);
            case 6 + BlockSize:
                checksum ^= value;
                return (last, true);
            case 7 + BlockSize:
                return (0x5C, true);
            case 8 + BlockSize:
                return (0x5D, true);
            case 9 + BlockSize:
                return (FinishWrite(), false);
            default:
                return (0xFF, false);
        }
    }

    private byte FinishWrite()
    {
        if (block >= 1024)
        {
            return 0xFF;
        }

        if (checksum != 0)
        {
            return 0x4E;
        }

        incoming.CopyTo(data, block * BlockSize);
        flag = 0;
        Changed = true;
        return 0x47;
    }

    private void Format()
    {
        data[0] = (byte)'M';
        data[1] = (byte)'C';
        data[127] = 0x0E;
        for (var entry = 1; entry <= 15; entry++)
        {
            var frame = data.AsSpan(entry * BlockSize, BlockSize);
            frame[0] = 0xA0;
            frame[8] = 0xFF;
            frame[9] = 0xFF;
            frame[127] = 0xA0;
        }

        for (var entry = 16; entry < 36; entry++)
        {
            var frame = data.AsSpan(entry * BlockSize, BlockSize);
            frame[..4].Fill(0xFF);
            frame[8] = 0xFF;
            frame[9] = 0xFF;
        }

        data.AsSpan(0, BlockSize).CopyTo(data.AsSpan(63 * BlockSize));
    }
}
