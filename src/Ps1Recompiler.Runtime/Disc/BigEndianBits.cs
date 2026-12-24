namespace Ps1Recompiler.Runtime.Disc;

public sealed class BigEndianBits(byte[] data)
{
    private long position;

    public int BytePosition => (int)((position + 7) / 8);

    public uint Read(int count)
    {
        var value = 0u;
        for (; count > 0; count--)
        {
            var index = position >> 3;
            var bit = 0;
            if (index < data.Length)
            {
                bit = data[index] >> (int)(7 - (position & 7)) & 1;
            }

            value = value << 1 | (uint)bit;
            position++;
        }

        return value;
    }

    public int ReadSigned(int count)
    {
        if (count == 0)
        {
            return 0;
        }

        return (int)(Read(count) << 32 - count) >> 32 - count;
    }

    public int ReadUnary()
    {
        var count = 0;
        while (Read(1) == 0)
        {
            count++;
            if (position > data.Length * 8L)
            {
                throw new InvalidDataException("The compressed data ended early.");
            }
        }

        return count;
    }

    public void Align()
    {
        position = position + 7 & ~7L;
    }
}
