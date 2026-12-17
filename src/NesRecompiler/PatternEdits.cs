using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed class PatternEdits
{
    private readonly ReadOnlyMemory<byte> counts;
    private readonly ReadOnlyMemory<byte> positions;
    private readonly ReadOnlyMemory<byte> glyphs;

    public PatternEdits(ReadOnlyMemory<byte> bank)
    {
        ReadOnlySpan<byte> select = [0x4A, 0x4A, 0x4A, 0x4A, 0x4A, 0x4A, 0xA8, 0xBE];
        var start = bank.Span.IndexOf(select);
        if (start >= 0)
        {
            var code = bank.Span[(start + select.Length)..];
            if (code is [_, >= 0x80, 0xB9, _, >= 0x80, 0xA8, 0x8A, 0x29, 1, ..])
            {
                ReadOnlySpan<byte> draw = [0xA5, 4, 0xD0, 0x3B, 0xB9];
                var source = code[..Math.Min(code.Length, 128)].IndexOf(draw);
                if (source >= 0 && source + draw.Length + 2 <= code.Length)
                {
                    counts = Table(bank, code);
                    positions = Table(bank, code[3..]);
                    glyphs = Table(bank, code[(source + draw.Length)..]);
                    return;
                }
            }
        }
        throw new InvalidDataException("Missing tile replacement tables.");
    }

    public void Apply(Span<byte> area, int destination, byte flags)
    {
        var group = flags >> 6;
        if (group >= 3 || group >= counts.Length || group >= positions.Length)
        {
            throw new InvalidDataException("Missing tile replacement group.");
        }
        var size = counts.Span[group];
        var position = positions.Span[group];
        if (size == 0 || destination + size * 8 > 8192)
        {
            throw new InvalidDataException("Tile replacement outside pattern memory.");
        }
        for (var plane = size; plane > 0; plane--)
        {
            var bit = 1;
            if ((plane & 1) == 0)
            {
                bit = 2;
                position = (byte)(position + 7);
            }
            var background = (flags & (bit << 2)) switch { 0 => (byte)0, _ => (byte)255 };
            var block = area.Slice(destination, 8);
            block.Fill(background);
            if ((flags & bit) != 0)
            {
                if (position + 7 > glyphs.Length)
                {
                    throw new InvalidDataException("Truncated tile replacement.");
                }
                var row = (flags >> 5) & 1;
                for (var index = 0; index < 7; index++)
                {
                    block[row + index] = (byte)((glyphs.Span[position + index] >> ((flags >> 4) & 1)) ^ background);
                }
            }
            destination += 8;
        }
    }

    private ReadOnlyMemory<byte> Table(ReadOnlyMemory<byte> bank, ReadOnlySpan<byte> pointer) =>
        bank[(BinaryPrimitives.ReadUInt16LittleEndian(pointer) & 32767)..];
}
