using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class ChipDirectorySplit(NromCartridge cartridge)
{
    private const int ChipSize = 1024 * 1024;
    private readonly Dictionary<byte, int> offsets = [];
    private ReadOnlyMemory<byte> Program => cartridge.ProgramRom;

    public byte[][] Extract()
    {
        var header = Program.Span.Slice(0x4000, 16);
        if (!Header(header))
        {
            return [];
        }
        for (var offset = 0; offset < Math.Min(3 * ChipSize, Program.Length); offset += ChipSize)
        {
            var other = Program.Span.Slice(offset + 0x4000, 16);
            if (Header(other) && other[8..].SequenceEqual(header[8..]))
            {
                offsets.TryAdd(other[0], offset);
            }
        }
        if (offsets.Count < 2 || !offsets.TryGetValue(3, out var directoryChip))
        {
            return [];
        }
        var menu = Program.Span.Slice(directoryChip, 32768);
        var pointer = offsets.ContainsKey(2) switch { true => 0x4012, false => 0x4010 };
        var directory = At(menu, pointer);
        if (directory.Length < 2 || directory[0] >= 40)
        {
            throw new InvalidDataException("Invalid game directory length.");
        }
        var count = directory[0] + 40 * directory[1] + 1;
        if (count > 1024 || count * 2 + 2 > directory.Length)
        {
            throw new InvalidDataException("Game directory exceeds its chip.");
        }
        var games = new List<byte[]>();
        var visited = new HashSet<ushort>();
        for (var index = 0; index < count; index++)
        {
            var selector = Word(directory, 2 + index * 2);
            if (!visited.Add(selector))
            {
                continue;
            }
            if (!offsets.TryGetValue((byte)(selector >> 12), out var offset))
            {
                throw new InvalidDataException("Missing chip for selected game.");
            }
            var chip = Program.Slice(offset, ChipSize);
            var bank = chip.Span[..32768];
            var table = Word(bank, 0x4004);
            var descriptor = At(bank, (table & 32767) + (selector & 255) * 2);
            if (descriptor.Length < 25)
            {
                throw new InvalidDataException("Truncated chip game record.");
            }
            var length = 25 + 5 * descriptor[16] + 3 * descriptor[17] + 4 * descriptor[18];
            if (length > 80 || length > descriptor.Length)
            {
                throw new InvalidDataException("Chip game record exceeds launch memory.");
            }
            var record = descriptor[..length];
            var setup = bank[0x4000..(table & 32767)];
            var area = new byte[9216];
            Graphics(chip, record, area);
            var option = (selector >> 8) & 15;
            var register = (ushort)((record[20] << 8) | record[19] | ((offset / ChipSize) switch
            {
                0 => 0x8000,
                1 => 0x8200,
                _ => 0x8300
            }));
            if (option == 3)
            {
                register ^= 0x2000;
            }
            else if (option == 4)
            {
                register ^= 0x0400;
            }
            games.Add(new ChipLaunch(cartridge).Extract(register, record, option, setup, area));
        }
        if (games.Count < 2)
        {
            return [];
        }
        return games.ToArray();
    }

    private bool Header(ReadOnlySpan<byte> header) =>
        header is [>= 1 and <= 3, 0x4C, _, >= 0xC0, _, >= 0xC0, _, >= 0xC0, ..] &&
        Word(header, 2) == Word(header, 6) && Word(header, 4) > Word(header, 6);

    private void Graphics(ReadOnlyMemory<byte> chip, ReadOnlySpan<byte> record, byte[] area)
    {
        var offset = 25;
        for (var index = 0; index < record[16]; index++, offset += 5)
        {
            var address = Word(record, offset);
            var source = record[offset + 2] * 32768 + (address & 32767);
            var destination = BinaryPrimitives.ReadUInt16BigEndian(record[(offset + 3)..]);
            if (address < 0x8000 || source >= chip.Length || destination >= area.Length)
            {
                throw new InvalidDataException("Invalid chip pattern transfer.");
            }
            new PatternStreams(chip[source..]).Decode(area.AsSpan(destination));
        }
        if (record[17] > 0)
        {
            var edits = new PatternEdits(Program[..32768]);
            for (var index = 0; index < record[17]; index++, offset += 3)
            {
                edits.Apply(area, Word(record, offset), record[offset + 2]);
            }
        }
    }

    private ReadOnlySpan<byte> At(ReadOnlySpan<byte> bank, int position)
    {
        if (position + 2 > bank.Length || Word(bank, position) < 0x8000)
        {
            throw new InvalidDataException("Invalid chip directory pointer.");
        }
        return bank[(Word(bank, position) & 32767)..];
    }

    private ushort Word(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);
}
