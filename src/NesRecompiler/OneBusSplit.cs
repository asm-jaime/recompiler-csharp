using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed partial class OneBusSplit
{
    private const int BootSize = 524288;
    private const int FixedBank = 0xC000;
    private sealed record Registers(byte Mirror, byte Outer, byte Program, byte Mode, byte Character, byte Video);
    private sealed record Startup(byte[] Code, byte[] Data);

    public byte[][] Extract(ReadOnlySpan<byte> program)
    {
        var menu = program.Slice(BootSize - 16384, 16384);
        var count = CursorCount(menu);
        if (count < 2)
        {
            return Pair(program, menu);
        }
        for (var offset = 0; offset + 15 <= menu.Length; offset++)
        {
            var code = menu[offset..];
            if (code is [0xA9, var low, 0x8D, 7, 0x41, 0xA9, var high, 0x8D, 8, 0x41,
                0xA5, 0x18, 0x4C, 0, 0x80, ..] && low < 63 && high == low + 1)
            {
                return Pointers(program, program.Slice(low * 8192, 16384), count);
            }
        }
        return Indexed(program, menu, count);
    }

    private int CursorCount(ReadOnlySpan<byte> menu)
    {
        for (var offset = 0; offset + 21 <= menu.Length; offset++)
        {
            var code = menu[offset..];
            if (code is [0xA9, 0, 0x0A, 0x0A, 0x0A, 0xAA, 0xA0, 0, 0xBD, _, >= 0xC0, 0x99, 0xD0, 0,
                0xE8, 0xC8, 0xC0, 6, 0xD0, 0xF4, 0x60, ..])
            {
                var values = Word(code[9..]) - FixedBank;
                if (values + 6 <= menu.Length && menu[values] == 0 && menu[values + 1] == 0)
                {
                    return menu[values + 2];
                }
            }
        }
        return 0;
    }

    private byte[] Game(ReadOnlySpan<byte> program, Registers registers, Startup startup, int? entry = null)
    {
        if (registers.Mirror > 1 || (registers.Mode & 7) > 5)
        {
            return [];
        }
        var programMask = 63 >> (registers.Mode & 7);
        var programBank = ((registers.Outer & 0xF0) << 4) | (registers.Program & ~programMask);
        var start = programBank * 8192;
        var length = (programMask + 1) * 8192;
        ReadOnlySpan<byte> shifts = [0, 1, 2, 0, 3, 4, 5, 0];
        var graphicsMask = 255 >> shifts[registers.Character & 7];
        var graphicsBank = ((registers.Outer & 15) << 11) | ((registers.Video & 0x70) << 4) |
            (registers.Character & ~graphicsMask);
        var graphicsStart = graphicsBank * 1024;
        var graphicsLength = (graphicsMask + 1) * 1024;
        if (start + length > program.Length || graphicsStart + graphicsLength > program.Length)
        {
            return [];
        }
        var code = program.Slice(start, length);
        var reset = entry ?? Word(code[^4..]);
        if (reset is < 0x8000 or >= 0xFFFA)
        {
            return [];
        }
        if (registers.Mode == 0x44 && length == Window && (registers.Program & 3) == 0)
        {
            code = WithServices(program, start, registers.Program);
        }
        var image = new GameImage().Create(256, registers.Mirror == 0, code,
            program.Slice(graphicsStart, graphicsLength), reset);
        var bank = registers.Program;
        var third = (registers.Mode & 15) switch
        {
            4 => (byte)(bank + 2),
            _ => bank
        };
        byte[] setup =
        [
            0xA9, registers.Mirror, 0x8D, 6, 0x41,
            0xA9, registers.Mode, 0x8D, 11, 0x41,
            0xA9, bank, 0x8D, 7, 0x41, 0xA9, (byte)(bank + 1), 0x8D, 8, 0x41,
            0xA9, third, 0x8D, 9, 0x41, 0xA9, (byte)(third + 1), 0x8D, 10, 0x41,
            0xA9, registers.Outer, 0x8D, 0, 0x41,
            0xA9, registers.Video, 0x8D, 0x18, 0x20,
            0xA9, registers.Character, 0x8D, 0x1A, 0x20
        ];
        return Launch(image, startup, setup, reset);
    }

    private byte[] Launch(byte[] image, Startup startup, ReadOnlySpan<byte> setup, int entry)
    {
        byte[] launch =
        [
            .. startup.Code, 0xA2, 0, 0x8E, 0x16, 0x20, 0xA2, 2, 0x8E, 0x17, 0x20,
            0xA2, 4, 0x8E, 0x12, 0x20, 0xE8, 0x8E, 0x13, 0x20, 0xE8, 0x8E, 0x14, 0x20, 0xE8, 0x8E, 0x15, 0x20,
            .. setup, 0x4C, (byte)entry, (byte)(entry >> 8)
        ];
        if (startup.Data.Length == 0)
        {
            return new RamLaunch().WithStartup(image, launch);
        }
        var trainer = new byte[256 + startup.Data.Length];
        launch.CopyTo(trainer, 0);
        startup.Data.CopyTo(trainer, 256);
        return new RamLaunch().WithStartup(image, trainer);
    }

    private Startup Copy(byte[] data, int address) =>
        new([0xA2, 0, 0xBD, 0, 0x71, 0x9D, (byte)address, (byte)(address >> 8), 0xE8,
            0xE0, (byte)data.Length, 0x90, 0xF5], data);

    private byte[][] Unique(List<byte[]> games)
    {
        var distinct = games.DistinctBy(game => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(game))).ToArray();
        if (distinct.Length < 2)
        {
            return [];
        }
        return distinct;
    }

    private int Word(ReadOnlySpan<byte> code) => BinaryPrimitives.ReadUInt16LittleEndian(code);
}
