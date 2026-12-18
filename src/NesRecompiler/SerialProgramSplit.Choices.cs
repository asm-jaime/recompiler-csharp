namespace NesRecompiler;

internal sealed partial class SerialProgramSplit
{
    private byte[][] FixedChoices()
    {
        var menu = Program[^Page..];
        var reset = cartridge.ResetVector - 0xC000;
        for (var position = reset; position < reset + 64 && position + 26 <= menu.Length; position++)
        {
            var launch = menu[position..];
            if (launch is not [0x20, _, >= 0xC0, 0x20, _, >= 0xC0, 0x20, _, >= 0xC0, 0x20, _, >= 0xC0,
                0x20, _, >= 0xC0, 0xA5, var cursor, 0x18, 0x69, 1, 0x20, _, >= 0xC0, 0x4C, 0, 0x80, ..] ||
                !ProgramWriter(menu, Word(launch[21..])))
            {
                continue;
            }
            var select = menu[(Word(launch[4..]) - 0xC000)..];
            var count = LaunchCount(select, cursor);
            if (count == 0)
            {
                return [];
            }
            var games = new List<byte[]>();
            for (byte slot = 0; slot < count; slot++)
            {
                var selected = Program.Slice((slot + 1) * Page, Page);
                if (selected[0] is 0 or 0xFF)
                {
                    return [];
                }
                var code = Program.ToArray();
                code.AsSpan(Page, count * Page).Clear();
                selected.CopyTo(code.AsSpan((slot + 1) * Page));
                byte[] setup = [0xA9, slot, 0x85, cursor, 0xEA, 0xEA];
                setup.CopyTo(code, code.Length - Page + position);
                games.Add(Choice(code));
            }
            return games.ToArray();
        }
        return InterruptChoices(menu, reset);
    }

    private int LaunchCount(ReadOnlySpan<byte> select, byte cursor)
    {
        for (var offset = 0; offset <= 24 && offset + 54 <= select.Length; offset++)
        {
            var code = select[offset..];
            if (code is [0xA9, 0, 0x85, var key, 0xA5, var pad, 0xC9, 8, 0xF0, 0x1D, 0xC9, 4, 0xD0, 0xF6, ..] &&
                code[24..] is [0xA5, var current, 0xC9, var maximum, 0xD0, 4, 0xA9, 0xFF, 0x85, var store,
                    0xE6, var next, 0x4C, _, _, 0xA5, var input, 0xD0, 0xFC, 0xA5, var index, 0xC9,
                    >= 2 and <= 6 and var count, 0xB0, _, 0xA9, 0, 0x85, _, 0x60, ..] &&
                key == cursor && current == cursor && store == cursor && next == cursor &&
                index == cursor && pad == input && count <= maximum + 1)
            {
                return count;
            }
        }
        return 0;
    }

    private byte[][] InterruptChoices(ReadOnlySpan<byte> menu, int reset)
    {
        if (cartridge.NmiVector < 0xC000 ||
            menu[(cartridge.NmiVector - 0xC000)..] is not [0xAD, 0, 1, 0xC9, 10, 0xD0, 7, 0x20, _, >= 0xC0,
                0x20, _, >= 0xC0, 0x40, ..])
        {
            return [];
        }
        var handler = Word(menu[(cartridge.NmiVector - 0xC000 + 8)..]) - 0xC000;
        if (menu[handler..] is not [0xCE, var counter, 1, 0xAD, var source, 1, 0xC9, 0, 0xD0, 8, ..] ||
            counter != source)
        {
            return [];
        }
        ReadOnlySpan<byte> enable = [0xA9, 0x8A, 0x8D, 0, 0x20, 0x85, 0xA5, 0xA9, 0x1E, 0x8D, 1, 0x20,
            0xA2, 0, 0x8E, 5, 0x20];
        var screen = menu[reset..].IndexOf(enable);
        if (screen < 0 || screen > 512)
        {
            return [];
        }
        for (var position = handler + 10; position < handler + 512 && position + 79 <= menu.Length; position++)
        {
            var branch = menu[position..];
            if (branch is not [0xA9, 8, 0x25, _, 0xF0, 0x49, 0xAD, 0, 5, 0xC9, var first, 0xD0, 14,
                0x20, _, _, 0xA9, 0, 0x8D, 0, 1, 0xA9, 1, 0x8D, _, 1, 0x60,
                0xC9, var second, 0xD0, 25, 0xA9, 2, 0x8D, _, 1, 0xA9, 2, 0x20, _, _, ..] ||
                branch[56..] is not [0xC9, var third, 0xD0, 19, 0xA9, 3, 0x20, _, _, ..] ||
                first == second || first == third || second == third ||
                Word(branch[39..]) != Word(branch[63..]) || !ProgramWriter(menu, Word(branch[39..])))
            {
                continue;
            }
            var games = new List<byte[]>();
            foreach (var setting in new byte[] { first, second, third })
            {
                var code = Program.ToArray();
                var address = position + 9 + 0xC000;
                byte[] setup = [0xA9, setting, 0x4C, (byte)address, (byte)(address >> 8)];
                setup.CopyTo(code, code.Length - Page + handler);
                code[code.Length - Page + reset + screen + 8] = 0;
                games.Add(Choice(code));
            }
            return games.ToArray();
        }
        return [];
    }

    private bool ProgramWriter(ReadOnlySpan<byte> menu, ushort address)
    {
        if (address is < 0xC000 or > 0xFFEC)
        {
            return false;
        }
        var writer = menu[(address - 0xC000)..];
        if (writer[2] < 0xE0 || writer[19] != 0x60)
        {
            return false;
        }
        for (var index = 0; index < 20; index += 4)
        {
            var write = writer[index..];
            if (write[0] != 0x8D || write[1] != writer[1] || write[2] != writer[2] ||
                index != 16 && write[3] != 0x4A)
            {
                return false;
            }
        }
        return true;
    }

    private byte[] Choice(ReadOnlySpan<byte> code)
    {
        if (Characters.Length == 131072)
        {
            return new GameImage().Create(1, cartridge.VerticalMirroring, code, Characters);
        }
        var graphics = new byte[131072];
        Characters.CopyTo(graphics);
        return new GameImage().Create(1, cartridge.VerticalMirroring, code, graphics);
    }
}
