using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class HpSelectionSplit(NromCartridge cartridge)
{
    private sealed record Choice(byte Control, byte Program, byte Character, byte Mirroring, int? Entry);

    public byte[][] Extract()
    {
        var games = Handlers(cartridge.ProgramRom.Span, false);
        if (games.Length > 0)
        {
            return games;
        }
        return Handlers(cartridge.CharacterRom.Span, true);
    }

    private byte[][] Handlers(ReadOnlySpan<byte> data, bool copied)
    {
        for (var offset = 0; offset + 40 <= data.Length; offset++)
        {
            var code = data[offset..];
            if (code[0] == 0xA9 && code.Length >= 50 && ReadChoice(code) is Choice first &&
                ReadChoice(code[23..]) is Choice second)
            {
                return Ordered(code[46..], offset, 23, copied, first, second);
            }
            if (code is [0xA2, > 0, 0xA0, _, 0xD0, 4, 0xA2, 0, 0xA0, 0, 0xA9, < 2, 0x8D, 0, 0xA0,
                0x8E, 2, 0x50, 0x8C, 1, 0x50, 0xA9, >= 0x80 and <= 0x83, 0x8D, 0, 0x50, 0xE0, 0, 0xD0, 3,
                0x4C, _, >= 0x80, 0x6C, 0xFC, 0xFF, ..])
            {
                var upper = new Choice(code[22], code[3], code[1], code[11], null);
                var lower = new Choice(code[22], 0, 0, code[11], Word(code[31..]));
                return Ordered(code[36..], offset, 6, copied, upper, lower);
            }
        }
        return [];
    }

    private Choice? ReadChoice(ReadOnlySpan<byte> code)
    {
        if (code is not [0xA9, < 2, 0x8D, 0, 0xA0, 0xA9, < 64, 0x8D, 2, 0x50, 0xA9, < 32, 0x8D, 1,
            0x50, 0xA9, >= 0x80 and <= 0x83, 0x8D, 0, 0x50, ..])
        {
            return null;
        }
        int? entry = null;
        if (code[20..] is [0x4C, _, >= 0x80, ..])
        {
            entry = Word(code[21..]);
        }
        else if (code[20..] is not [0x6C, 0xFC, 0xFF, ..])
        {
            return null;
        }
        return new Choice(code[16], code[11], code[6], code[1], entry);
    }

    private byte[][] Ordered(ReadOnlySpan<byte> pointers, int offset, int distance, bool copied,
        Choice first, Choice second)
    {
        var left = Word(pointers);
        var right = Word(pointers[2..]);
        var start = Math.Min(left, right);
        if (Math.Abs(left - right) != distance || copied && Math.Max(left, right) >= 2048 ||
            !copied && (start < 0x8000 || (start & 8191) != (offset & 8191)))
        {
            return [];
        }
        if (left < right)
        {
            return [Select(first), Select(second)];
        }
        return [Select(second), Select(first)];
    }

    private byte[] Select(Choice choice)
    {
        var mapper = new MappedGame(cartridge).CreateMapper();
        mapper.Write(0xA000, choice.Mirroring, 0);
        mapper.WriteLow(0x5002, choice.Character);
        mapper.WriteLow(0x5001, choice.Program);
        mapper.WriteLow(0x5000, choice.Control);
        return new Mmc3Game(cartridge).Extract(mapper, choice.Entry);
    }

    private int Word(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt16LittleEndian(data);
}
