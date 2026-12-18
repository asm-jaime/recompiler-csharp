using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed class RamAddressSplit
{
    private const int Bank = 16384;
    private const int Group = 8 * Bank;

    public byte[][] Extract(ReadOnlySpan<byte> program)
    {
        if (program.Length % Group != 0)
        {
            return [];
        }
        var menu = program.Slice(Group - Bank, Bank);
        for (var position = 0; position + 16 <= menu.Length; position++)
        {
            if (menu[position..] is not [0xA2, 0, 0xBD, 0, >= 0xC0 and var start, 0x9D, 0, < 8 and var ram,
                0xBD, 0, var next, 0x9D, 0, var destination, ..] || start + 1 != next || ram + 1 != destination)
            {
                continue;
            }
            for (var read = position; read + 27 <= menu.Length; read++)
            {
                var code = menu[read..];
                if (code is not [0xA5, _, 0x0A, 0xA8, 0xB9, _, < 8, 0x85, 1, 0xC8, 0xB9, _, < 8, 0x85, 0,
                    0xA0, 0, 0xB1, 0, 0x99, 0, var page, 0xC8, 0xC0, var size, 0x90, 0xF6, ..] ||
                    page != ram || !code.Slice(5, 2).SequenceEqual(code.Slice(11, 2)))
                {
                    continue;
                }
                var table = BinaryPrimitives.ReadUInt16LittleEndian(code[5..]) + (start - 0xC0 - ram) * 256;
                return Games(program, menu, table, size);
            }
        }
        return [];
    }

    private byte[][] Games(ReadOnlySpan<byte> program, ReadOnlySpan<byte> menu, int table, int size)
    {
        var games = new byte[program.Length / Group][];
        if (table < 0 || table + 2 * games.Length > menu.Length)
        {
            throw new InvalidDataException("Missing RAM launcher directory.");
        }
        var groups = new HashSet<int>();
        for (var index = 0; index < games.Length; index++)
        {
            var address = BinaryPrimitives.ReadUInt16BigEndian(menu[(table + index * 2)..]) - 0xC000;
            if (address < 0 || address + size > menu.Length)
            {
                throw new InvalidDataException("Invalid RAM launcher pointer.");
            }
            var code = menu.Slice(address, size);
            var group = 0;
            var selected = false;
            for (var offset = 0; offset + 3 <= size; offset++)
            {
                if (code[offset..] is [0x8D, var bank, 0xF2, ..])
                {
                    group = bank >> 5;
                    selected = true;
                }
                if (code[offset..] is [0x4C, _, >= 0xC0, ..])
                {
                    if (group >= games.Length || !groups.Add(group))
                    {
                        throw new InvalidDataException("Unexpected RAM program group.");
                    }
                    var entry = BinaryPrimitives.ReadUInt16LittleEndian(code[(offset + 1)..]);
                    var game = new GameImage().Create(242, true, program.Slice(group * Group, Group), [], entry);
                    var launch = code[..(offset + 3)];
                    if (!selected)
                    {
                        launch = new byte[] { 0x8D, 0, 0xF2 }.Concat(launch.ToArray()).ToArray();
                    }
                    games[index] = new RamLaunch().WithStartup(game, launch);
                    break;
                }
            }
            if (games[index] is null)
            {
                throw new InvalidDataException("No transfer from RAM to the game.");
            }
        }
        return games;
    }
}
