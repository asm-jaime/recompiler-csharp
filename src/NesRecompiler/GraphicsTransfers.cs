using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class GraphicsTransfers(NromCartridge cartridge, int cursor, int availableProgram)
{
    private ReadOnlySpan<byte> Menu => cartridge.ProgramRom.Span[..32768];

    public byte[]? Select(int index, byte bank)
    {
        if (bank == 0x60)
        {
            return [];
        }
        var characters = Bank(bank).ToArray();
        if (characters.Length == 0)
        {
            return null;
        }
        for (var position = 0; position + 55 <= Menu.Length; position++)
        {
            var selection = Menu[position..];
            if (selection is not [0xA5, _, 0xC9, 0xFF, 0xF0, _, 0xA5, var variable, 0xC9, var first,
                0x90, _, 0xC9, var end, 0xB0, 8, 0x38, 0xE9, _, 0x85, _, 0x4C, _, _, 0xA5, _, 0xC9,
                var second, 0x90, 8, 0x38, 0xE9, _, 0x85, _, 0x4C, _, _, 0x4C, _, _, 0xA5, _, 0x0A,
                0xAA, 0xBD, _, >= 0x80, 0x85, _, 0xBD, _, >= 0x80, 0x85, _, ..] || variable != cursor)
            {
                continue;
            }
            var row = -1;
            if (index >= first && index < end)
            {
                row = index - selection[18];
            }
            else if (index >= second)
            {
                row = index - selection[32];
            }
            if (row >= 0)
            {
                var table = Word(selection[46..]) - 0x8000;
                var pointer = table + row * 2;
                if (pointer + 2 > Menu.Length)
                {
                    throw new InvalidDataException("Graphics transfer table outside menu.");
                }
                if (!Apply(characters, bank, Word(Menu[pointer..]) - 0x8000))
                {
                    return null;
                }
            }
            break;
        }
        return characters;
    }

    private bool Apply(Span<byte> characters, byte bank, int offset)
    {
        var position = offset;
        while (position >= 0 && position < Menu.Length && position - offset < 256)
        {
            var command = Menu[position..];
            if (command[0] == 0xFF)
            {
                return true;
            }
            if (command is [0xFE, var selection, ..])
            {
                bank = selection;
                position += 2;
                continue;
            }
            if (command is not [_, _, _, _, _, _, 0xFC, ..])
            {
                break;
            }
            var destination = Word(command);
            var start = Word(command[2..]) - 0x8000;
            var end = Word(command[4..]) - 0x8000;
            var size = end - start;
            if (size <= 0 || start < 0 || end > 8192 || destination + size > characters.Length)
            {
                throw new InvalidDataException("Invalid graphics transfer range.");
            }
            var source = Bank(bank);
            if (source.IsEmpty)
            {
                return false;
            }
            source.Slice(start, size).CopyTo(characters[destination..]);
            position += 7;
        }
        throw new InvalidDataException("Invalid graphics transfer list.");
    }

    private ReadOnlySpan<byte> Bank(byte bank)
    {
        var mapper = new MappedGame(cartridge).CreateMapper();
        mapper.Write(0x8002, bank, 0);
        var offset = mapper.ProgramOffset(0x8000);
        if (offset + 8192 > availableProgram)
        {
            return [];
        }
        return cartridge.ProgramRom.Span.Slice(offset, 8192);
    }

    private ushort Word(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt16LittleEndian(data);
}
