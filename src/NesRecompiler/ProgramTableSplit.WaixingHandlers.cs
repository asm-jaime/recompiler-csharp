namespace NesRecompiler;

internal sealed partial class ProgramTableSplit
{
    private WaixingGame? WaixingHandler(int start)
    {
        var position = start;
        byte accumulator = 0;
        byte index = 0;
        var zero = false;
        for (var step = 0; step < 12 && position >= 0 && position < BankSize; step++)
        {
            var code = Menu[position..];
            switch (code)
            {
                case [0xA2, 0, 0xBD, ..]:
                    return CopiedSelection(code);
                case [0xA9, var bank, 0x85, _, 0xA0, var page, 0x20, _, >= 0x80, ..]:
                    return PatternSelection(code, bank, page);
                case [0xA9, var bank, 0x85, _, 0xA9, _, 0x85, _, 0xA9, _, 0x85, _, 0x20, ..]:
                    return PatternTransfer(code, bank);
                case [0xA9, var value, ..]:
                    accumulator = value;
                    zero = value == 0;
                    position += 2;
                    break;
                case [0xA2, var value, ..]:
                    index = value;
                    zero = value == 0;
                    position += 2;
                    break;
                case [0xF0 or 0xD0, < 128 and var distance, ..]:
                    position += 2;
                    if (zero == (code[0] == 0xF0))
                    {
                        position += distance;
                    }
                    break;
                case [0x20, _, >= 0x80, 0xA9, ..]:
                    position += 3;
                    break;
                case [0x4C, _, >= 0x80, ..]:
                    position = Word(code[1..]) & 32767;
                    break;
                case [0x8D, _, < 8, 0x8D, _, < 8, 0x8E, _, < 8, 0xA9, 0, 0x8D, 0, 0x20, ..]:
                    return ArgumentTransfer(code, accumulator, index);
                case [0x8D, _, < 8, 0x20, _, >= 0x80, 0xA0, 0, 0xB9, ..]:
                    return ModeTransfer(code, accumulator);
                case [0x8D, _, < 8, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, 0x8D, 0x15, 0x40,
                    0xA9, var graphics, 0x85, _, 0xA9, 0, 0x85, _, 0xA9, 0x80, 0x85, _, 0x20, ..]:
                    var end = code[..Math.Min(128, code.Length)];
                    var transfer = end.IndexOf((ReadOnlySpan<byte>)[0xA0, 0, 0xB9]);
                    if (transfer < 0)
                    {
                        return null;
                    }
                    var selected = CopiedSelection(end[transfer..]);
                    return WithMode(selected, accumulator, code[1..], graphics * BankSize);
                case [0x8D, _, >= 0x60 and < 0x80, 0xA9, var source, 0x85, _, 0xA9, 0, 0x85, _,
                    0xA9, 0x80, 0x85, _, 0x20, ..]:
                    return StoredSelection(code, source, accumulator);
                case [0x85, var variable, 0xA0, 0, 0xB9, _, >= 0x80, 0x99, 0, < 8,
                    0xC8, 0xD0, 0xF7, 0x4C, 0, < 8, ..] when code[9] == code[15]:
                    return VariableTransfer(Menu[(Word(code[5..]) & 32767)..], variable, accumulator);
                default:
                    return null;
            }
        }
        return null;
    }

    private WaixingGame? CopiedSelection(ReadOnlySpan<byte> code)
    {
        if (code is not ([0xA2, 0, 0xBD, _, >= 0x80, 0x9D, 0, < 8, 0xE8, 0xE0, >= 8, 0x90 or 0xD0, 0xF5, 0x4C, 0, < 8, ..]
                or [0xA0, 0, 0xB9, _, >= 0x80, 0x99, 0, < 8, 0xC8, 0xC0, >= 8, 0xD0, 0xF5, 0x4C, 0, < 8, ..])
                || code[7] != code[15])
        {
            if (code is not [0xA0, 0, 0xB9, _, >= 0x80, 0x99, 0, < 8, 0xC8, 0xD0, 0xF7, 0x4C, 0, < 8, ..] ||
                code[7] != code[13])
            {
                return null;
            }
        }
        var load = Menu[(Word(code[3..]) & 32767)..];
        if (load is not [0xA9, var bank, 0x20, 0xE8, 1, ..])
        {
            return null;
        }
        return load[5..] switch
        {
            [0x4C, _, >= 0x80, ..] => new WaixingGame(bank, Word(load[6..])),
            [0x6C, 0xFC or 0xFE, 0xFF, ..] => new WaixingGame(bank, Vector: Word(load[6..])),
            _ => null
        };
    }

    private WaixingGame? VariableTransfer(ReadOnlySpan<byte> code, byte variable, byte bank)
    {
        if (code is [0xA5, var source, 0x20, 0xE8, 1, 0x6C, 0xFC or 0xFE, 0xFF, ..] && source == variable)
        {
            return new WaixingGame(bank, Vector: Word(code[6..]));
        }
        if (code is [0xA5, var mode, 0x29, 3, 0x49, 1, 0x8D, 0, 0x48, 0xA9, 0, 0x8D, 1, 0x48,
            0xA5, var group, 0x8D, 2, 0x48, 0x6C, 0xFC, 0xFF, ..] &&
            variable == mode && variable == group && bank < Banks / 4)
        {
            return new WaixingGame(bank, Group: true);
        }
        return null;
    }

    private WaixingGame? ArgumentTransfer(ReadOnlySpan<byte> code, byte value, byte index)
    {
        var offset = code[..Math.Min(code.Length, 64)].IndexOf((ReadOnlySpan<byte>)[0xA2, 0, 0xBD]);
        if (offset < 0 || CopiedSelection(code[offset..]) is not { } selected)
        {
            return null;
        }
        return selected with
        {
            Startup = [0xA9, value, .. code[..6], 0xA2, index, .. code[6..9]]
        };
    }

    private WaixingGame? ModeTransfer(ReadOnlySpan<byte> code, byte value)
    {
        var loader = Menu[(Word(code[4..]) & 32767)..];
        if (loader is not [0xA2, 0, 0xBD, _, >= 0x80, 0x9D, 0, < 8, 0xE8, 0xD0, 0xF7, 0x4C, 0, < 8, ..] ||
            loader[7] != loader[13])
        {
            return null;
        }
        var graphics = Menu[(Word(loader[3..]) & 32767)..];
        if (graphics is not [0x20, _, _, 0xA9, var outer, 0x8D, 2, 0x48, 0xA9, var inner, 0x8D, 1, 0x48,
            0xA9, 0, 0x85, _, 0xA9, >= 0x80 and var high, 0x85, _, 0xA2, 32, 0xA0, 0, ..])
        {
            return null;
        }
        var source = ((outer << 3) | (inner & 7)) * 16384 + ((high & 127) << 8);
        return WithMode(CopiedSelection(code[6..]), value, code[1..], source);
    }

    private WaixingGame? WithMode(WaixingGame? selection, byte value, ReadOnlySpan<byte> address, int offset)
    {
        if (selection is null)
        {
            return null;
        }
        return selection with { Graphics = offset, Startup = [0xA9, value, 0x8D, address[0], address[1]] };
    }
}
