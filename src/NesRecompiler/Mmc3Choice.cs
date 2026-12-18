using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed class Mmc3Choice
{
    private const int BankSize = 8192;
    private const int FixedSize = BankSize * 2;

    public byte[][] Extract(ReadOnlySpan<byte> program, ReadOnlySpan<byte> characters, bool vertical)
    {
        var fixedCode = program[^FixedSize..];
        var reset = Word(fixedCode[^4..]);
        if (reset is < 0xC000 or >= 0xFFFA)
        {
            return [];
        }
        for (var position = 0; position + 30 <= fixedCode.Length; position++)
        {
            var code = fixedCode[position..];
            if (code is not [0x20, _, >= 0xC0, 0xAD, var choice, 0, 0xD0, 0x13, 0xA9, 0x88, 0x8D, _, _,
                0x8D, 0, 0x20, 0xA9, 1, 0x8D, _, _, 0x20, _, _, 0x4C, _, _, 0x4C, _, >= 0xC0, ..] ||
                Word(code[25..]) != 0xC000 + position)
            {
                continue;
            }
            var menu = Word(code[1..]) - 0xC000;
            var handler = Word(code[28..]) - 0xC000;
            if (fixedCode[menu..] is not [0xA9, 0, 0x8D, _, _, 0x20, _, >= 0xC0, 0x20, 0, 0x80, 0x60, ..] ||
                fixedCode[handler..] is not [0xAD, var cursor, 0, 0xC9, 1, 0xF0, 8, 0xC9, 2, 0xF0, 15,
                    0xC9, 3, 0xF0, 22, ..] || cursor != choice)
            {
                continue;
            }
            var modules = Modules(program, handler);
            if (modules.Count != 3)
            {
                return [];
            }
            var games = new List<byte[]>();
            for (byte slot = 0; slot <= modules.Count; slot++)
            {
                var selected = program.ToArray();
                for (var index = 0; index < modules.Count; index++)
                {
                    if (index + 1 != slot)
                    {
                        selected.AsSpan(modules[index] * BankSize, 2 * BankSize).Clear();
                    }
                }
                byte[] startup = [0xA9, slot, 0x85, choice, 0x60];
                startup.CopyTo(selected, selected.Length - FixedSize + menu);
                games.Add(new GameImage().Create(4, vertical, selected, characters));
            }
            return games.ToArray();
        }
        return [];
    }

    private List<int> Modules(ReadOnlySpan<byte> program, int handler)
    {
        var fixedCode = program[^FixedSize..];
        if (handler + 45 > FixedSize)
        {
            return [];
        }
        var banks = new List<int>();
        for (var offset = 15; offset <= 37; offset += 11)
        {
            var select = fixedCode[(handler + offset)..];
            if (select is not [0xA9, >= 2 and <= 12 and var bank, 0x8D, 0, 0, 0x20, _, >= 0xC0, ..] ||
                (bank & 1) != 0 || banks.Contains(bank) ||
                program[(bank * BankSize)..] is not [0x4C, _, >= 0x80 and < 0xC0, 0x4C, _, >= 0x80 and < 0xC0, ..])
            {
                return [];
            }
            if (offset != 37 && (select[8] != 0x4C || Word(select[9..]) != 0xC000 + handler + 45))
            {
                return [];
            }
            banks.Add(bank);
        }
        return banks;
    }

    private int Word(ReadOnlySpan<byte> code) => BinaryPrimitives.ReadUInt16LittleEndian(code);
}
