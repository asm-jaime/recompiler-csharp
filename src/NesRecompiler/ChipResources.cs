using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class ChipResources(NromCartridge cartridge, ushort register)
{
    private const int BankSize = 32768;
    private readonly Dictionary<int, byte[]> banks = [];
    private int Outer => ((register >> 8) & 3) * 32;
    private int Selected => Outer | (register & 31);

    public bool NeedsBanks(ReadOnlySpan<byte> game) =>
        UsesDecoder(game) || HasPair(game);

    private bool HasPair(ReadOnlySpan<byte> game)
    {
        ReadOnlySpan<byte> select = [0x4A, 0x4A, 0x29, 1, 9, (byte)(register & 30), 0xAA, 0x9D, 0, 0, 0x60];
        return game.Length == BankSize && (register & 30) != 0 && game.IndexOf(select) >= 0 &&
            game.IndexOf((ReadOnlySpan<byte>)[0xAE, 0xAE, 1, 0x8E]) >= 0;
    }

    private bool UsesDecoder(ReadOnlySpan<byte> game) =>
        game.Length == BankSize && (register & 31) != 0 &&
        (game.IndexOf((ReadOnlySpan<byte>)[0x8D, 0, 0x80, 0x20, 0xF0, 0xFF, 0x8D]) >= 0 ||
        game.IndexOf((ReadOnlySpan<byte>)[0x8D, 0, 0x80, 0x20, 0x59, 0xDF, 0x8D]) >= 0);

    public byte[] Pack(ReadOnlySpan<byte> startup, ReadOnlySpan<byte> game)
    {
        banks.Add(0, startup.ToArray());
        banks.Add(Selected, game.ToArray());
        var mapper = new MappedGame(cartridge).CreateMapper();
        mapper.Write((ushort)(register & 0x8300), 0, 0);
        var chip = cartridge.ProgramRom.Slice(mapper.ProgramOffset(0x8000), BankSize * 32);
        if (HasPair(game))
        {
            var partner = Selected ^ 1;
            banks.Add(partner, chip.Slice((partner & 31) * BankSize, BankSize).ToArray());
        }
        if (UsesDecoder(game))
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
