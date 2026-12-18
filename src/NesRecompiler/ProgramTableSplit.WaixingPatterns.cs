namespace NesRecompiler;

internal sealed partial class ProgramTableSplit
{
    private WaixingGame? PatternSelection(ReadOnlySpan<byte> code, byte bank, byte page)
    {
        var helper = Menu[(Word(code[7..]) & 32767)..];
        if (helper is not [0xA2, 0, 0xBD, _, >= 0x80, 0x9D, 0, < 8, 0xE8, 0xE0, _, 0xD0, 0xF5, 0x4C, 0, < 8, ..] ||
            helper[7] != helper[15])
        {
            return null;
        }
        var start = Menu[(Word(helper[3..]) & 32767)..];
        if (start is not [0xB9, _, >= 0x80, 0x85, _, 0xA5, var variable, 0x20, 0xE8, 1, ..] ||
            variable != code[3])
        {
            return null;
        }
        var pointer = (Word(start[1..]) & 32767) + page;
        if (pointer >= BankSize || Menu[pointer] < 0x80)
        {
            return null;
        }
        var offset = code[..Math.Min(32, code.Length)].IndexOf((ReadOnlySpan<byte>)[0xA2, 0, 0xBD]);
        if (offset < 0 || CopiedSelection(code[offset..]) is not { } selected)
        {
            return null;
        }
        return selected with
        {
            Horizontal = code[..offset].IndexOf((ReadOnlySpan<byte>)[0xA9, 1, 0x8D, 0, 0x48]) >= 0,
            Graphics = bank * BankSize + ((Menu[pointer] & 127) << 8)
        };
    }

    private WaixingGame? PatternTransfer(ReadOnlySpan<byte> code, byte bank)
    {
        var high = code[5] switch
        {
            0 => code[9],
            _ => code[5]
        };
        if (high < 128 || code[3] == code[7] || code[3] == code[11])
        {
            return null;
        }
        var graphics = bank * BankSize + ((high & 127) << 8);
        for (var offset = 15; offset + 5 <= Math.Min(code.Length, 64); offset++)
        {
            if (code[offset..] is not [0xA9, var page, 0x4C, _, >= 0x80, ..])
            {
                continue;
            }
            var transfer = Menu[(Word(code[(offset + 3)..]) & 32767)..];
            if (transfer is not [0x85, var variable, 0xA0, 0, 0xB9, _, >= 0x80, 0x99, 0, < 8, ..] ||
                VariableTransfer(Menu[(Word(transfer[5..]) & 32767)..], variable, page) is not { } selection)
            {
                return null;
            }
            var startup = new List<byte>();
            for (var position = 15; position + 5 <= offset; position++)
            {
                if (code[position..] is [0xA9, _, 0x8D, _, < 8 or >= 0x60 and < 0x80, ..])
                {
                    startup.AddRange(code.Slice(position, 5));
                }
            }
            return selection with { Graphics = graphics, Startup = startup.ToArray() };
        }
        return null;
    }

    private WaixingGame? StoredSelection(ReadOnlySpan<byte> code, byte source, byte value)
    {
        var end = code[..Math.Min(code.Length, 128)];
        var load = end.IndexOf((ReadOnlySpan<byte>)[0xAD, code[1], code[2], 0x8D]);
        if (load < 0 || end[load..] is not [_, _, _, 0x8D, _, < 8, 0xA9, _, 0x8D, _, < 8,
            0xA9, _, 0x8D, _, >= 0x60 and < 0x80, 0xA9, var bank, 0x4C, _, >= 0x80, ..])
        {
            return null;
        }
        var transfer = Menu[(Word(end[(load + 19)..]) & 32767)..];
        if (transfer is not [0x85, var variable, 0xA0, 0, 0xB9, _, >= 0x80, ..] ||
            VariableTransfer(Menu[(Word(transfer[5..]) & 32767)..], variable, bank) is not { } selection)
        {
            return null;
        }
        return selection with
        {
            Graphics = source * BankSize,
            Startup = [0xA9, value, .. end.Slice(load + 3, 13)]
        };
    }
}
