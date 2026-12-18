namespace NesRecompiler;

internal sealed partial class ProgramTableSplit
{
    private byte[][] PortablePrograms()
    {
        for (var index = 0; index + 30 <= Menu.Length; index++)
        {
            var select = Menu[index..];
            if (select is not [0xA6, var cursor, 0xE0, var local, 0xD0, 11, 0xA9, 0, 0x8D, 0, 0x20, 0x8D,
                0xFF, 1, 0x4C, _, >= 0x80, 0xBD, _, >= 0x80, 0x85, var bank, 0x30, 3, 0x4C, _, >= 0x80,
                0x4C, _, >= 0x80, ..] || cursor != bank)
            {
                continue;
            }
            var start = Math.Max(0, index - 256);
            var limit = PortableCount(Menu[start..index], cursor);
            var table = Word(select[18..]) & 32767;
            var direct = CopiedHandler(Word(select[25..]));
            if (limit < 2 || table + limit > Menu.Length || direct is not [0xA5, var variable, 0x8D, 0, 0x80,
                0x6C, 0xFC, 0xFF, ..] || variable != cursor)
            {
                continue;
            }
            var games = new List<byte[]>();
            for (var slot = 0; slot < limit; slot++)
            {
                var value = Menu[table + slot];
                var number = (value & 127) % Banks;
                ReadOnlySpan<byte> graphics = [];
                if (slot == local)
                {
                    number = 0;
                }
                else if (value >= 128)
                {
                    graphics = PortableGraphics(Word(select[28..]), value, cursor);
                    if (graphics.IsEmpty)
                    {
                        return [];
                    }
                }
                var program = Program.Slice(number * BankSize, BankSize);
                var entry = slot switch
                {
                    _ when slot == local => Word(select[15..]),
                    _ => Word(program[^4..])
                };
                if (entry is < 0x8000 or >= 0xFFFA)
                {
                    return [];
                }
                var game = PortableGame(program, graphics, number, entry);
                new GameImage().ConfigureInput(game, program);
                games.Add(game);
            }
            return games.ToArray();
        }
        return [];
    }

    private int PortableCount(ReadOnlySpan<byte> code, byte cursor)
    {
        for (var index = 0; index + 12 <= code.Length; index++)
        {
            if (code[index..] is [0xE6, var step, 0xA5, var read, 0xC9, var count, 0xD0, 4, 0xA9, 0, 0x85, var clear, ..]
                && step == cursor && read == cursor && clear == cursor)
            {
                return count;
            }
        }
        return 0;
    }

    private ReadOnlySpan<byte> CopiedHandler(int address)
    {
        var code = Menu[(address & 32767)..];
        if (code is [0xA2, >= 7, 0xBD, _, >= 0x80, 0x9D, 0, < 8 and var page, 0xCA, 0x10, 0xF7,
            0x4C, 0, var destination, ..] && page == destination)
        {
            return Menu[(Word(code[3..]) & 32767)..];
        }
        return [];
    }

    private ReadOnlySpan<byte> PortableGraphics(int address, byte choice, byte cursor)
    {
        var setup = Menu[(address & 32767)..];
        if (setup is not [0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, ..])
        {
            return [];
        }
        var service = CopiedHandler(address + 8);
        if (service is [0xA9, var bank, 0x8D, 0, 0x80, ..] && bank < Banks &&
            service[..Math.Min(48, service.Length)].IndexOf((ReadOnlySpan<byte>)[0xA5, cursor, 0x29, 0xF0, 0x85, 1]) >= 0)
        {
            var offset = (choice & 0x70) << 8;
            if (offset + 8192 <= BankSize)
            {
                return Program.Slice(bank * BankSize + offset, 8192);
            }
        }
        if (setup[8..] is [0xA5, var load, 0x29, 0x7F, 0x4C, _, >= 0x80, ..] && load == cursor)
        {
            var target = Menu[(Word(setup[13..]) & 32767)..];
            if (target is [0x85, var variable, 0xA2, 0, 0xBD, _, >= 0x80, 0x9D, 0, < 8, 0xE8, 0xD0, 0xF7, ..] &&
                variable == cursor && Menu[(Word(target[5..]) & 32767)..] is [0xA9, var source, 0x8D, 0, 0x80, ..] &&
                source < Banks)
            {
                return Program.Slice(source * BankSize, 8192);
            }
        }
        return [];
    }

    private byte[] PortableGame(ReadOnlySpan<byte> program, ReadOnlySpan<byte> graphics, int bank, int entry)
    {
        var reset = program[(entry & 32767)..];
        if (bank > 0 && bank * 2 == Banks && reset is [0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, ..] &&
            reset[..Math.Min(reset.Length, 24)].IndexOf((ReadOnlySpan<byte>)[0xA9, (byte)bank, 0x8D, 0, 0x80]) >= 0)
        {
            var upper = Program[(bank * BankSize)..];
            var common = true;
            for (var offset = BankSize; offset < upper.Length; offset += BankSize)
            {
                common &= Word(upper[(offset + BankSize - 4)..]) == entry;
            }
            if (common)
            {
                return new GameImage().Create(241, Vertical, upper, graphics, entry);
            }
        }
        if (reset is [0xA2, 0, 0xBD, _, >= 0x80, 0x9D, _, < 8, 0xE8, 0xE0, >= 9, 0x90, 0xF5, 0x4C, _, < 8, ..] &&
            Word(reset[6..]) == Word(reset[14..]) &&
            program[(Word(reset[3..]) & 32767)..] is [0xAD, >= 0xF0 and <= 0xF3, 0xFF, 0x8D, 0, 0x80, 0x4C, ..])
        {
            var pages = program.Slice(BankSize - 16, 4).ToArray();
            var size = pages.Distinct().Count();
            if (size >= 2 && bank % size == 0 && bank + size <= Banks &&
                pages.All(page => page >= bank && page < bank + size))
            {
                return new GameImage().Create(241, Vertical, Program.Slice(bank * BankSize, size * BankSize), graphics, entry);
            }
        }
        return new GameImage().Create(0, Vertical, program, graphics, entry);
    }
}
