namespace NesRecompiler;

internal sealed partial class OneBusSplit
{
    private const int Window = 32768;

    private ReadOnlySpan<byte> WithServices(ReadOnlySpan<byte> program, int start, int bank)
    {
        var selected = program.Slice(start, Window);
        var services = new Dictionary<int, byte[]>();
        for (var offset = 0; offset + 8 <= Window; offset++)
        {
            var length = BankWrite(selected[offset..]);
            if (length == 0)
            {
                continue;
            }
            var other = selected[offset + 1] & 0xFC;
            var address = start + (other - bank) * 8192;
            if (bank == other || address < 0 || address + Window > program.Length)
            {
                continue;
            }
            var source = program.Slice(address, Window);
            var write = selected.Slice(offset, length);
            if (!source[offset..].StartsWith(write))
            {
                continue;
            }
            var restore = write.ToArray();
            restore[1] = (byte)(bank + 2);
            restore[length / 2 + 1] = (byte)(bank + 3);
            var fragments = ServicePath(source, selected, offset, restore);
            if (fragments.Count == 0)
            {
                continue;
            }
            if (!services.TryGetValue(other, out var page))
            {
                page = new byte[Window];
                services.Add(other, page);
            }
            foreach (var fragment in fragments)
            {
                source.Slice(fragment.Offset, fragment.Length).CopyTo(page.AsSpan(fragment.Offset));
            }
        }
        if (services.Count == 0)
        {
            return selected;
        }
        var pages = 8;
        while (services.Keys.Append(bank).DistinctBy(number => number % pages).Count() != services.Count + 1)
        {
            pages *= 2;
        }
        var combined = new byte[pages * 8192];
        selected.CopyTo(combined.AsSpan(bank % pages * 8192));
        foreach (var (number, data) in services)
        {
            data.CopyTo(combined, number % pages * 8192);
        }
        return combined;
    }

    private int BankWrite(ReadOnlySpan<byte> code)
    {
        if (code[0] != 0xA9 || (code[1] & 3) != 2)
        {
            return 0;
        }
        return code switch
        {
            [_, var first, 0x8D, 9, 0x41, 0xA9, var second, 0x8D, 10, 0x41, ..] when second == first + 1 => 10,
            [_, var first, 0x91, var low, 0xA9, var second, 0x91, var high, ..]
                when second == first + 1 && high == low + 2 => 8,
            _ => 0
        };
    }

    private List<(int Offset, int Length)> ServicePath(ReadOnlySpan<byte> source, ReadOnlySpan<byte> selected,
        int offset, ReadOnlySpan<byte> restore)
    {
        var fragments = new List<(int, int)> { (offset, restore.Length) };
        var position = offset + restore.Length;
        var resume = -1;
        for (var step = 0; step < 80 && position < Window; step++)
        {
            var code = source[position..];
            if (resume < 0 && code.StartsWith(restore) && selected[position..].StartsWith(restore))
            {
                fragments.Add((position, restore.Length));
                return fragments;
            }
            if (code is [0x4C or 0x20, _, >= 0x80, ..])
            {
                if (code[0] == 0x20)
                {
                    if (resume >= 0)
                    {
                        return [];
                    }
                    resume = position + 3;
                }
                fragments.Add((position, 3));
                position = Word(code[1..]) - 0x8000;
                continue;
            }
            if (code[0] == 0x60 && resume >= 0)
            {
                fragments.Add((position, 1));
                position = resume;
                resume = -1;
                continue;
            }
            var length = code[0] switch
            {
                0xEA or 0x48 => 1,
                0xA9 or 0xA0 or 0xA2 or 0x85 => 2,
                _ => 0
            };
            if (length == 0)
            {
                return [];
            }
            fragments.Add((position, length));
            position += length;
        }
        return [];
    }
}
