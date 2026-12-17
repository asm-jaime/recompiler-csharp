using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed class PatternStreams
{
    private sealed class Bits(ReadOnlyMemory<byte> stream)
    {
        private int offset;
        public int BytesUsed => (offset + 7) / 8;

        public int Read(int count = 1)
        {
            if (offset + count > stream.Length * 8)
            {
                throw new InvalidDataException("Truncated pattern bit stream.");
            }
            var result = 0;
            for (var index = 0; index < count; index++)
            {
                result = (result << 1) | ((stream.Span[offset >> 3] >> (7 - (offset & 7))) & 1);
                offset++;
            }
            return result;
        }

        public int Length()
        {
            for (var ones = 0; ones < 7; ones++)
            {
                if (Read() == 0)
                {
                    return ones switch
                    {
                        2 => 2 + Read(),
                        3 => 4,
                        4 => 5 + Read(),
                        5 => 7,
                        6 => 8,
                        _ => ones
                    };
                }
            }
            var result = 9;
            ReadOnlySpan<int> widths = [3, 4, 8, 16];
            foreach (var width in widths)
            {
                var part = Read(width);
                result += part;
                if (part != (1 << width) - 1)
                {
                    break;
                }
            }
            return result;
        }
    }

    private readonly Bits transpose;
    private readonly Bits reuse;
    private readonly Bits counts;
    private readonly Bits packed;
    private readonly Bits literals;
    private readonly int length;
    private readonly int literalStart;
    private int literalCount;
    private int repeats;
    private int type;
    private int mode;
    private int value;

    public PatternStreams(ReadOnlyMemory<byte> source)
    {
        if (source.Length < 10)
        {
            throw new InvalidDataException("Incomplete pattern header.");
        }
        var streams = new Bits[4];
        var offset = 10;
        for (var index = 0; index < streams.Length; index++)
        {
            var size = BinaryPrimitives.ReadUInt16LittleEndian(source.Span[(index * 2)..]);
            if (offset + size > source.Length)
            {
                throw new InvalidDataException("Invalid pattern stream size.");
            }
            streams[index] = new Bits(source.Slice(offset, size));
            offset += size;
        }
        transpose = streams[0];
        reuse = streams[1];
        counts = streams[2];
        packed = streams[3];
        literalStart = offset;
        literals = new Bits(source[offset..]);
        length = BinaryPrimitives.ReadUInt16LittleEndian(source.Span[8..]);
    }

    public int EncodedSize => literalStart + literals.BytesUsed;

    public void Decode(Span<byte> output)
    {
        if (length <= 0 || length > output.Length || (length & 15) != 0)
        {
            throw new InvalidDataException("Invalid pattern output length.");
        }
        literalCount = counts.Length();
        Span<byte> block = stackalloc byte[8];
        var rotate = false;
        for (var offset = 0; offset < length; offset += 8)
        {
            var mask = 0;
            if ((offset & 8) == 0)
            {
                rotate = transpose.Read() != 0;
            }
            else if (reuse.Read() != 0)
            {
                mask = reuse.Read(8);
            }
            for (var row = 0; row < 8; row++)
            {
                if ((mask & (0x80 >> row)) == 0)
                {
                    block[row] = Next();
                }
            }
            if (rotate)
            {
                Transpose(block, output[offset..]);
            }
            else
            {
                block.CopyTo(output[offset..]);
            }
        }
    }

    private byte Next()
    {
        if (repeats == 0 && literalCount == 0)
        {
            type = counts.Read(2);
            if (type == 3)
            {
                mode = counts.Read(2);
            }
            value = type switch
            {
                1 => 255,
                2 => literals.Read(8),
                _ => 0
            };
            repeats = counts.Length() + 1;
            if (type >= 2)
            {
                repeats++;
            }
            literalCount = counts.Length();
        }
        if (repeats == 0)
        {
            literalCount--;
            return (byte)literals.Read(8);
        }
        repeats--;
        if (type != 3)
        {
            return (byte)value;
        }
        var next = packed.Read(4);
        if ((mode & 1) != 0)
        {
            next |= 0xF0;
        }
        if ((mode & 2) != 0)
        {
            next = (next << 4) | (next >> 4);
        }
        return (byte)next;
    }

    private void Transpose(ReadOnlySpan<byte> block, Span<byte> output)
    {
        for (var column = 0; column < 8; column++)
        {
            var value = 0;
            foreach (var row in block)
            {
                value = (value << 1) | ((row >> (7 - column)) & 1);
            }
            output[column] = (byte)value;
        }
    }
}
