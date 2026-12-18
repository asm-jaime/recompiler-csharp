using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed class CopiedSelector
{
    private const int Copy = 0x1800;
    private const int Destination = 0x19B0;
    private const int Register = 0x19CA;
    private const int Entry = 0x19E4;

    public byte[][] Extract(ReadOnlySpan<byte> program, ReadOnlySpan<byte> characters)
    {
        if (characters[31] == 0 || characters[0x1030..] is not
            [0x20, _, >= 0x80, 0xA0, 0, 0xA9, 0x18, 0x8D, 6, 0x20, 0xA9, 0, 0x85, 8,
                0x8D, 6, 0x20, 0xA9, 3, 0x85, 9, 0xAD, 7, 0x20, 0xAD, 7, 0x20, 0x91, 8, 0xC8, 0xD0, 248,
                0xE6, 9, 0xA5, 9, 0xC9, 7, 0xD0, 240, 0x4C, 0x20, 4, ..] ||
            !Dispatch(program, characters[0x1920..], Word(characters[0x1031..])))
        {
            return [];
        }
        var games = new List<byte[]>();
        var seen = new HashSet<(int, int)>();
        var banks = new HashSet<int>();
        for (var index = 0; index < 255; index++)
        {
            var group = characters[Copy - 256 + index] * 2;
            var argument = characters[Copy + index];
            if (group >= Register - Destination)
            {
                return [];
            }
            if (!seen.Add((group, argument)))
            {
                continue;
            }
            var destination = Word(characters[(Destination + group)..]);
            var address = Word(characters[(Register + group)..]);
            var entry = Word(characters[(Entry + group)..]);
            var mode = address & 7;
            if (address < 0x8000 || entry is < 0x8000 or >= 0xFFFA || mode is not (1 or 2 or 7))
            {
                return [];
            }
            var bank = mode & 3;
            var count = mode switch
            {
                7 => 32768,
                _ => 16384
            };
            var selected = program.Slice((bank - 1) * 16384, count);
            if (mode == 2 && SharedInterrupt(program[..16384], selected))
            {
                selected = program[..32768];
            }
            var graphics = characters.Slice(bank * 8192, 8192);
            var startup = Startup(characters, destination, argument, entry);
            if (startup.Length == 0)
            {
                return [];
            }
            var image = new GameImage().Create(0, true, selected, graphics, entry);
            var game = new RamLaunch().WithStartup(image, startup);
            if (!games.Any(previous => previous.AsSpan().SequenceEqual(game)))
            {
                banks.Add(bank);
                games.Add(game);
            }
        }
        if (banks.Count != 3)
        {
            return [];
        }
        return games.ToArray();
    }

    private bool SharedInterrupt(ReadOnlySpan<byte> lower, ReadOnlySpan<byte> upper)
    {
        var interrupt = Word(upper[^6..]) - 0x8000;
        var reset = Word(upper[^4..]) - 0x8000;
        return interrupt is >= 0 and < 16384 && reset is >= 0 and < 16384 &&
            lower[interrupt..] is [0x48, 0xAD, _, < 8, 0xF0, 12, 0xC9, _, 0xF0, 4, 0x68, 0x4C, _, >= 0xC0,
                0x68, 0x4C, _, >= 0x80 and < 0xC0, 0x68, 0x4C, _, >= 0x80 and < 0xC0, ..] &&
            lower[reset..] is [0x78, 0xD8, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, ..];
    }

    private bool Dispatch(ReadOnlySpan<byte> program, ReadOnlySpan<byte> code, int wait)
    {
        if (code is not [0x78, 0xD8, 0x20, _, _, 0xA2, 255, 0xE8, 0xBD, _, >= 0x80, 0x9D, 0, 4,
                0xE0, 15, 0xD0, 245, 0xA9, 0, 0x85, 0, 0xA9, 3, 0x85, 1, 0xA4, var key, 0xB1, 0, 0x8D, 1, 4,
                0xA9, 0, 0x85, 0, 0xA9, 7, 0x85, 1, 0xA4, var cursor, 0xB1, 0, 0x0A, 0xA8,
                0xB9, 0xCA, 4, 0x8D, 6, 4, 0xB9, 0xCB, 4, 0x8D, 7, 4, 0xB9, 0xE4, 4, 0x8D, 9, 4,
                0xB9, 0xE5, 4, 0x8D, 10, 4, 0x98, 0xAA, 0xBC, 0xB0, 4, 0xBD, 0xB1, 4, 0x8C, 3, 4,
                0x8D, 4, 4, 0xC9, 5, 0xF0, 5, 0xA9, 0x8D, 0x8D, 2, 4, ..] ||
            cursor != key || Word(code[3..]) != wait)
        {
            return false;
        }
        var source = Word(code[9..]) - 0x8000;
        return program[source..] is [0xA9, 0, 0x20, 0, 0, 0x8D, 0, 0x80, 0x4C, 0, 0xC0, ..];
    }

    private byte[] Startup(ReadOnlySpan<byte> characters, int destination, byte argument, int entry)
    {
        if (destination == 0x0500)
        {
            return ModifiedCopy(characters[0x1A00..0x1C00], argument, entry);
        }
        if (destination == 0x0518 && characters[0x1A18..] is [9, var mask, 0x8D, var low, < 8 and var high, 0x60, ..])
        {
            argument |= mask;
            destination = high * 256 + low;
        }
        if (destination is >= 0x0500 and < 0x0600 or >= 0x0800)
        {
            return [];
        }
        return [0xA9, argument, 0x8D, (byte)destination, (byte)(destination >> 8), 0x4C, (byte)entry, (byte)(entry >> 8)];
    }

    private byte[] ModifiedCopy(ReadOnlySpan<byte> code, byte argument, int entry)
    {
        if (code is not [0x48, 0xA2, 48, 0xBD, 0xF0, 5, 0x9D, 0x80, 1, 0xCA, 0x10, 247, 0x68, 0xAA,
                0xA9, 5, 0x48, 0xBD, 0x20, 6, 0x48, 0x60, ..] || 0x120 + argument >= code.Length)
        {
            return [];
        }
        var body = code.Slice(0xF0, 49).ToArray();
        var patch = code[(code[0x120 + argument] + 1)..];
        while (patch is [0xA9, var value, 0x8D, >= 0x80 and <= 0xB0 and var low, 1, ..])
        {
            body[low - 0x80] = value;
            patch = patch[5..];
        }
        if (patch is not [0x60, ..])
        {
            return [];
        }
        return [0xA2, 48, 0xBD, 14, 0x70, 0x9D, 0x80, 1, 0xCA, 0x10, 247,
            0x4C, (byte)entry, (byte)(entry >> 8), .. body];
    }

    private int Word(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt16LittleEndian(data);
}
