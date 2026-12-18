using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class ChipTextSplit(NromCartridge cartridge)
{
    private const int Chip = 1048576;
    private const int Page = 16384;
    private readonly MappedGame mapped = new(cartridge);

    public byte[][] Extract()
    {
        var program = cartridge.ProgramRom.Span;
        var games = new List<byte[]>();
        for (var chip = 0; chip < program.Length / Chip; chip++)
        {
            var menu = program.Slice(chip * Chip, Page);
            var directory = Directory(menu);
            if (directory < 0 && games.Count == 0)
            {
                return [];
            }
            if (directory < 2 || directory + 2 > menu.Length || menu[directory - 2] != chip)
            {
                throw new InvalidDataException("Missing chip directory.");
            }
            var count = menu[directory - 1];
            if (count is 0 or >= 128 || directory + 2 * (count + 1) > menu.Length)
            {
                throw new InvalidDataException("Invalid chip directory length.");
            }
            var settings = Settings(menu);
            ReadOnlySpan<byte> oddLower = [0xBD, 0, 6, 0x29, 1, 0xD0, 4, 0xA9, 0xA0, 0xD0, 2, 0xA9, 0x80, 0x85, 0x21];
            var lower = menu.IndexOf(oddLower) >= 0;
            ReadOnlySpan<byte> check = [0xC9, 0x41, 0xB0, 4, 0x88, 0x4C];
            var letterAfterRecord = menu.IndexOf(check) >= 0;
            for (var index = 1; index <= count; index++)
            {
                var pointer = Word(menu[(directory + 2 * index)..]) - 0xC000;
                var record = Record(menu, pointer, letterAfterRecord);
                var bank = record[0];
                var flags = record[1];
                if (bank == 0 || flags > 1 || settings.Programs + bank >= settings.Graphics ||
                    settings.Graphics + bank >= menu.Length)
                {
                    throw new InvalidDataException("Invalid chip game selector.");
                }
                var address = (ushort)(((0x84 + chip) << 8) | (menu[settings.Programs + bank] + flags));
                var graphics = (ushort)(((0x80 + chip) << 8) | menu[settings.Graphics + bank]);
                var half = bank & 1;
                if (lower)
                {
                    half ^= 1;
                }
                var game = Game(address, graphics, half, record[2..], menu);
                if (!games.Any(other => other.AsSpan().SequenceEqual(game)))
                {
                    games.Add(game);
                }
            }
        }
        return games.ToArray();
    }

    private int Directory(ReadOnlySpan<byte> menu)
    {
        ReadOnlySpan<byte> copy = [0xB1, 0, 0x9D, 0x40, 7, 0xC9, 0xEA, 0xF0, 4, 0xE8, 0xC8, 0xD0, 0xF3];
        if (menu.IndexOf(copy) < 0)
        {
            return -1;
        }
        for (var index = 0; index + 32 <= menu.Length; index++)
        {
            var code = menu[index..];
            if (code is [0x98, 0x0A, 0xA8, 0xB9, _, >= 0xC0, 0x85, 0, 0xB9, _, >= 0xC0, 0x85, 1, 0xA0, 0,
                0xB1, 0, 0xC9, 0x24, 0xF0, 3, 0xC8, 0xD0, 0xF7, 0xC8, 0x68, 0xAA, 0xB1, 0, 0x9D, 0, 6, ..] &&
                Word(code[4..]) + 1 == Word(code[9..]))
            {
                return Word(code[4..]) - 0xC000;
            }
        }
        return -1;
    }

    private (int Programs, int Graphics) Settings(ReadOnlySpan<byte> menu)
    {
        for (var index = 0; index + 31 <= menu.Length; index++)
        {
            var code = menu[index..];
            if (code is [0xA6, _, 0xBD, 0, 4, 0x18, 0x69, 0x80, 0x85, 1, 0x69, 4, 0x85, 0x2B, 0xBD, 0, 6,
                0xAA, 0xBD, _, >= 0xC0, 0x18, 0x65, _, 0x85, 0x2A, 0xBD, _, >= 0xC0, 0x85, 0, ..])
            {
                return (Word(code[19..]) - 0xC000, Word(code[27..]) - 0xC000);
            }
        }
        throw new InvalidDataException("Missing chip program and graphics selectors.");
    }

    private ReadOnlySpan<byte> Record(ReadOnlySpan<byte> menu, int pointer, bool letterAfterRecord)
    {
        if (pointer >= 0 && pointer + 4 <= menu.Length)
        {
            var label = menu.Slice(pointer, Math.Min(48, menu.Length - pointer - 3)).IndexOf((byte)0x24);
            if (label > 0)
            {
                var record = menu[(pointer + label + 1)..];
                for (var end = 2; end < Math.Min(98, record.Length); end++)
                {
                    if (record[end] == 0xEA && (!letterAfterRecord ||
                        end + 1 < record.Length && record[end + 1] is >= 0x41 and <= 0x5A))
                    {
                        return record[..end];
                    }
                }
            }
        }
        throw new InvalidDataException("Incomplete chip launch record.");
    }

    private byte[] Game(ushort address, ushort graphics, int half, ReadOnlySpan<byte> setup, ReadOnlySpan<byte> menu)
    {
        var mapper = mapped.CreateMapper();
        mapper.Write(graphics, 0, 0);
        var start = mapper.ProgramOffset((ushort)(0x8000 + half * 8192));
        if (start < 0 || start + 8192 > cartridge.ProgramRom.Length)
        {
            throw new InvalidDataException("Missing chip graphics.");
        }
        mapper.Write(address, 0, 0);
        var program = mapped.Program(mapper);
        var entry = Word(program[^4..]);
        var game = new GameImage().Create(0, mapper.Vertical, program, cartridge.ProgramRom.Span.Slice(start, 8192));
        if (setup.IsEmpty)
        {
            return game;
        }
        byte[] code = [0xA9, (byte)address, 0x85, 0x2A, 0xA9, (byte)(address >> 8),
            0x85, 0x2B, .. setup, 0x4C, (byte)entry, (byte)(entry >> 8)];
        if (setup is [0xA2, 0, 0xBD, _, >= 0xC0, 0x9D, _, < 8, 0xE8, 0xE0, > 0 and var count, 0xD0, 0xF5, ..])
        {
            var source = Word(setup[3..]) - 0xC000;
            if (source + count > menu.Length)
            {
                throw new InvalidDataException("Missing chip startup routine.");
            }
            BinaryPrimitives.WriteUInt16LittleEndian(code.AsSpan(11), (ushort)(0x7000 + code.Length));
            code = [.. code, .. menu.Slice(source, count)];
        }
        return new RamLaunch().WithStartup(game, code);
    }

    private ushort Word(ReadOnlySpan<byte> code) => BinaryPrimitives.ReadUInt16LittleEndian(code);
}
