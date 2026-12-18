using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed class MixedBoardSplit
{
    private const int Page = 8192;

    public byte[][] Extract(ReadOnlySpan<byte> data, bool vertical)
    {
        var small = data[..(4 * Page)];
        var first = data.Slice(4 * Page, 4 * Page);
        var banked = data.Slice(8 * Page, 32 * Page);
        var second = data.Slice(44 * Page, 4 * Page);
        var graphics = data.Slice(48 * Page, 2 * Page);
        var firstGraphics = data.Slice(40 * Page, 4 * Page);
        var secondGraphics = data.Slice(50 * Page, 4 * Page);
        if (!Program(small[..(2 * Page)]) || !Program(small[(2 * Page)..]) ||
            !Program(first) || !Program(second) || !Program(banked[..(16 * Page)]) || !Program(banked[(16 * Page)..]) ||
            !Graphics(graphics[..Page]) || !Graphics(graphics[Page..]) ||
            !Graphics(firstGraphics) || !Graphics(secondGraphics))
        {
            return [];
        }
        var builder = new GameImage();
        return
        [
            builder.Create(0, vertical, small[..(2 * Page)], graphics[..Page]),
            builder.Create(0, vertical, small[(2 * Page)..], graphics[Page..]),
            builder.Create(3, vertical, first, firstGraphics),
            builder.Create(2, vertical, banked[..(16 * Page)], []),
            builder.Create(2, vertical, banked[(16 * Page)..], []),
            builder.Create(3, vertical, second, secondGraphics)
        ];
    }

    private bool Graphics(ReadOnlySpan<byte> graphics) => graphics.ContainsAnyExcept(graphics[0]);

    private bool Program(ReadOnlySpan<byte> program)
    {
        var nmi = BinaryPrimitives.ReadUInt16LittleEndian(program[^6..]);
        var reset = BinaryPrimitives.ReadUInt16LittleEndian(program[^4..]);
        if (nmi is < 0x8000 or >= 0xFFFA || reset >= 0xFFF0 ||
            program.Length == 4 * Page && reset != 0x8000 || program.Length != 4 * Page && reset < 0xC000)
        {
            return false;
        }
        return program[(program.Length - 65536 + reset)..] is
            [0x78, 0xD8, 0xA2 or 0xA9, ..] or [0xD8, 0x78, 0xA9 or 0x20, ..] or
            [0x78, 0xA2, _, 0x9A, 0xD8, ..] or
            [0xA9, _, 0xAE, _, >= 0xC0, 0xAC, _, >= 0xC0, 0x4C, _, >= 0xC0, ..];
    }
}
