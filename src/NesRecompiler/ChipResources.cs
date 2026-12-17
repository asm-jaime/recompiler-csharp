using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class ChipResources(NromCartridge cartridge, ushort register)
{
    private const int BankSize = 32768;
    private readonly Dictionary<int, byte[]> banks = [];
    private int Outer => ((register >> 8) & 3) * 32;
    private int Selected => Outer | (register & 31);

    private readonly HashSet<int> companions = [];
    private bool setupDecoder;

    public bool NeedsBanks(ReadOnlySpan<byte> game, ReadOnlySpan<byte> setup)
    {
        if (Selected == 0)
        {
            return false;
        }
        if (HasPair(game))
        {
            companions.Add(Selected ^ 1);
        }
        CompanionBanks(game, setup);
        setupDecoder = Outer != 0 && Selected != Outer &&
            game.IndexOf((ReadOnlySpan<byte>)[0x20, 0x16, 1]) >= 0 &&
            setup[..Math.Min(64, setup.Length)].IndexOf((ReadOnlySpan<byte>)[0xAD, 0x1E, 1, 0x29, 0xF7, 0x8D, 0x18, 1, 0x8D, 9, 1]) >= 0 &&
            setup.IndexOf((ReadOnlySpan<byte>)[0x8D, 0, 0x80, 0x20, 0xF0, 0xFF, 0x8D, 0, 0x80, 0x60]) >= 0;
        return setupDecoder || UsesDecoder(game) || companions.Count > 0;
    }

    private void CompanionBanks(ReadOnlySpan<byte> game, ReadOnlySpan<byte> setup)
    {
        for (var offset = 0; offset + 10 <= game.Length; offset++)
        {
            var code = game[offset..];
            if (code is [0x8D, > 0 and < 32, 0x80 or 0xA0, 0x20, _, >= 0x80, 0x8D, var target, 0x80 or 0xA0, 0x60, ..] &&
                target == (register & 31) && code[1] != Selected)
            {
                companions.Add(code[1]);
            }
            if (code is [0xA9, _, 0x8D, 5, 1, 0xA9, >= 0x80, 0x8D, 6, 1, 0xA9, > 0 and < 32, 0x8D, 2, 1,
                0xBA, 0x8E, 11, 1, 0xA2, 0xFF, 0x9A, 0x20, 1, 1, ..] && code[11] != (register & 31))
            {
                companions.Add(Outer | code[11]);
            }
        }
        for (var index = 0; index < 48 && index < setup.Length; index++)
        {
            var code = setup[index..];
            if (code[0] == 0x60)
            {
                break;
            }
            if (code is [0xA9, > 0 and < 32, 0x8D, var address, 1, 0xA9, _, 0x8D, var low, 1,
                0xA9, >= 0x80, 0x8D, var high, 1, ..] && low == address + 3 && high == low + 1 &&
                code[1] != (register & 31))
            {
                ReadOnlySpan<byte> call = [0x20, (byte)(address - 1), 1];
                if (game.IndexOf(call) >= 0)
                {
                    companions.Add(Outer | code[1]);
                }
            }
        }
    }

    private bool HasPair(ReadOnlySpan<byte> game)
    {
        ReadOnlySpan<byte> select = [0x4A, 0x4A, 0x29, 1, 9, (byte)(register & 30), 0xAA, 0x9D, 0, 0, 0x60];
        return game.Length == BankSize && (register & 30) != 0 && game.IndexOf(select) >= 0 &&
            game.IndexOf((ReadOnlySpan<byte>)[0xAE, 0xAE, 1, 0x8E]) >= 0;
    }

    private bool UsesDecoder(ReadOnlySpan<byte> game) =>
        game.Length == BankSize && (register & 31) != 0 &&
        (game.IndexOf((ReadOnlySpan<byte>)[0x8D, 0, 0x80, 0x20, 0xF0, 0xFF, 0x8D]) >= 0 ||
        game.IndexOf((ReadOnlySpan<byte>)[0x8D, 0, 0x80, 0x20, 0x59, 0xDF, 0x8D]) >= 0 ||
        PatchesDecoder(game));

    private bool PatchesDecoder(ReadOnlySpan<byte> game)
    {
        for (var index = 0; index + 8 < game.Length; index++)
        {
            if (game[index..] is [0xA9, 0xF0 or 0xF3, 0x8D, 0x1A or 0x4A or 0x7A or 0xAA, 1, ..])
            {
                ReadOnlySpan<byte> call = [0x20, (byte)(game[index + 3] - 4), 1];
                if (game.Slice(index, Math.Min(64, game.Length - index)).IndexOf(call) >= 0)
                {
                    return true;
                }
            }
        }
        return false;
    }

    public byte[] Pack(ReadOnlySpan<byte> startup, ReadOnlySpan<byte> game)
    {
        banks.Add(0, startup.ToArray());
        var selected = new byte[BankSize];
        var half = (register & 0x1800) switch { 0x1800 => 16384, _ => 0 };
        game.CopyTo(selected.AsSpan(half));
        banks.Add(Selected, selected);
        var mapper = new MappedGame(cartridge).CreateMapper();
        mapper.Write((ushort)(register & 0x8300), 0, 0);
        var chip = cartridge.ProgramRom.Slice(mapper.ProgramOffset(0x8000), BankSize * 32);
        foreach (var partner in companions)
        {
            var source = chip;
            if (partner < 32)
            {
                source = cartridge.ProgramRom;
            }
            banks.Add(partner, source.Slice((partner & 31) * BankSize, BankSize).ToArray());
        }
        if (setupDecoder)
        {
            banks.Add(Outer, new byte[BankSize]);
            startup[0x4000..0x5000].CopyTo(banks[Outer].AsSpan(0x4000));
            CopyPatterns(startup[0x4000..0x5000], chip);
        }
        var decoder = setupDecoder || UsesDecoder(game);
        foreach (var partner in companions)
        {
            if (UsesDecoder(banks[partner]))
            {
                decoder = true;
                CopyPatterns(banks[partner], chip);
            }
        }
        if (decoder)
        {
            CopyDecoder(banks[0]);
            CopyPatterns(game, chip);
        }
        return Place();
    }

    private void CopyPatterns(ReadOnlySpan<byte> game, ReadOnlyMemory<byte> chip)
    {
        var seen = new HashSet<int>();
        var scratch = new byte[9216];
        for (var position = 0; position + 5 <= game.Length; position++)
        {
            var row = game[position..];
            if (row[1] < 0x80 || row[2] >= 32 || row[3] >= 36 || (row[4] & 7) != 0)
            {
                continue;
            }
            var source = row[2] * BankSize + (Word(row) & 32767);
            if (!seen.Add(source) || source + 10 > chip.Length)
            {
                continue;
            }
            var data = chip[source..];
            var length = Word(data.Span[8..]);
            if (length == 0 || length > scratch.Length || (length & 15) != 0 || Word(data.Span) != (length + 127) / 128)
            {
                continue;
            }
            int size;
            try
            {
                var patterns = new PatternStreams(data);
                patterns.Decode(scratch);
                size = patterns.EncodedSize;
            }
            catch (InvalidDataException)
            {
                continue;
            }
            Copy(source, data.Span[..size]);
        }
    }

    private byte[] Place()
    {
        for (var count = banks.Count; count < 32; count++)
        {
            if (banks.Keys.Select(bank => bank % count).Distinct().Count() != banks.Count)
            {
                continue;
            }
            var image = new byte[count * BankSize];
            foreach (var (bank, data) in banks)
            {
                data.CopyTo(image, bank % count * BankSize);
            }
            return image;
        }
        throw new InvalidDataException("Shared graphic banks cannot be isolated.");
    }

    private void Copy(int source, ReadOnlySpan<byte> bytes)
    {
        while (!bytes.IsEmpty)
        {
            var logical = Outer + source / BankSize;
            var start = source % BankSize;
            var length = Math.Min(BankSize - start, bytes.Length);
            if (logical != 0 && logical != Selected)
            {
                if (!banks.TryGetValue(logical, out var bank))
                {
                    bank = new byte[BankSize];
                    banks.Add(logical, bank);
                }
                bytes[..length].CopyTo(bank.AsSpan(start));
            }
            source += length;
            bytes = bytes[length..];
        }
    }

    private void CopyDecoder(Span<byte> startup)
    {
        var menu = cartridge.ProgramRom.Span[..BankSize];
        var vectors = menu.Slice(0x7FF0, 6);
        ReadOnlySpan<byte> prefix = [0x60, 7, 3, 15, 4, 255, 8, 0x60, 0xA2, 0, 0xC6, 0x11];
        var start = menu.IndexOf(prefix);
        var entry = Word(vectors[1..]) & 32767;
        var edit = Word(vectors[4..]) & 32767;
        if (vectors is not [0x4C, _, >= 0x80, 0x4C, _, >= 0x80] || start < 0x5000 || entry <= start ||
            edit <= entry || edit >= 0x7000 || menu[entry..] is not [0x48, 0x8A, 0x48, 0x98, 0x48, 0xBA, ..])
        {
            throw new InvalidDataException("Missing shared chip graphics routine.");
        }
        ReadOnlySpan<byte> returns = [0x68, 0xA8, 0x68, 0xAA, 0x68, 0x60];
        var end = menu[edit..0x7000].IndexOf(returns);
        if (end < 0)
        {
            throw new InvalidDataException("Truncated chip graphics routine.");
        }
        menu[start..(edit + end + returns.Length)].CopyTo(startup[start..]);
        vectors.CopyTo(startup[0x7FF0..]);
    }

    private int Word(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt16LittleEndian(data);
}
