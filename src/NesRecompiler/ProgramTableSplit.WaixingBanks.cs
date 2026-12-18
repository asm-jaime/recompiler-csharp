namespace NesRecompiler;

internal sealed partial class ProgramTableSplit
{
    private byte[] WaixingCompanions(WaixingGame game, int entry, bool swapped, ReadOnlySpan<byte> service,
        ReadOnlySpan<byte> graphics)
    {
        var banks = new List<int> { game.Bank };
        var resets = new HashSet<int>();
        for (var index = 0; index < banks.Count; index++)
        {
            var bank = WaixingBank(banks[index], swapped);
            var program = Program.Slice(bank * BankSize, BankSize);
            for (var position = 0; position + 5 <= program.Length; position++)
            {
                var code = program[position..];
                if (code is not [0xA9, var selected, ..])
                {
                    continue;
                }
                var call = code[2..];
                if (call is [0x09 or 0x05, _, ..])
                {
                    call = call[2..];
                }
                var next = selected & 31;
                if (call is not [0x20, 0xE8, 1, ..] || next == 0 || next >= Banks)
                {
                    continue;
                }
                if (call[3..] is [0x6C, 0xFC, 0xFF, ..])
                {
                    resets.Add(next);
                }
                if (!banks.Contains(next))
                {
                    banks.Add(next);
                }
            }
        }
        if (banks.Count < 2)
        {
            return [];
        }
        var count = 2;
        while (banks.Select(bank => bank % count).Distinct().Count() != banks.Count ||
            resets.Any(bank => bank % count == 0))
        {
            count *= 2;
        }
        var combined = new byte[count * BankSize];
        foreach (var bank in banks)
        {
            var original = WaixingBank(bank, swapped);
            Program.Slice(original * BankSize, BankSize).CopyTo(combined.AsSpan(bank % count * BankSize));
        }
        var image = new GameImage().Create(178, !game.Horizontal, combined, graphics, entry);
        new GameImage().ConfigureInput(image, combined);
        var setup = game.Startup ?? [];
        var source = 0x7000 + setup.Length + 19;
        return new RamLaunch().WithStartup(image, [.. setup,
            0xA2, 15, 0xBD, (byte)source, (byte)(source >> 8), 0x9D, 0xE8, 1, 0xCA, 0x10, 0xF7,
            0xA9, (byte)game.Bank, 0x20, 0xE8, 1, 0x4C, (byte)entry, (byte)(entry >> 8), .. service]);
    }
}
