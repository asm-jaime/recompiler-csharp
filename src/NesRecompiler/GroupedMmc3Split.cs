using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class GroupedMmc3Split(NromCartridge cartridge)
{
    public byte[][] Extract()
    {
        var program = cartridge.ProgramRom.Span;
        return cartridge.MapperNumber switch
        {
            37 when program.Length == 262144 => InlinePair(program),
            44 => RamSwitch(program),
            47 when program.Length == 262144 && cartridge.CharacterRom.Length == 524288 => HighBitSwitch(program),
            47 when program.Length == 262144 => CrossBankReturns(program),
            _ => []
        };
    }

    private byte[] Block(byte index, int? entry = null)
    {
        var mapper = new MappedGame(cartridge).CreateMapper();
        if (cartridge.MapperNumber == 44)
        {
            mapper.Write(0xA001, index, 0);
        }
        else
        {
            mapper.WriteLow(0x6000, index);
        }
        return new Mmc3Game(cartridge).Extract(mapper, entry);
    }

    private byte[][] InlinePair(ReadOnlySpan<byte> program)
    {
        for (var offset = 0; offset + 65 <= 65536; offset++)
        {
            var loader = program[offset..];
            if (loader is not [0xA0, 0, 0xB9, _, _, 0xC9, 0xEA, 0xF0, 7, 0x99, 0, < 8, 0xC8, 0x4C, _, _,
                0xBD, _, _, 0x8D, 1, var page, 0x4C, 0, var destination, ..] || page != loader[11] ||
                destination != page || !PointsTo(loader[3..], offset + 51) || !PointsTo(loader[17..], offset + 25) ||
                !PointsTo(loader[14..], offset + 2) || loader[51..] is not
                [0xA9, 0, 0x8D, 0, 0x60, 0xA9, 0x80, 0x8D, 1, 0xA0, 0x6C, 0xFC, 0xFF, 0xEA, ..])
            {
                continue;
            }
            var pair = loader.Slice(28, 20);
            if (pair is not [0xA9, 6, 0x8D, 0, 0x80, 0xA9, < 8, 0x8D, 1, 0x80,
                0xA9, 7, 0x8D, 0, 0x80, 0xA9, < 8, 0x8D, 1, 0x80] || loader[48] != 0x4C)
            {
                continue;
            }
            var start = offset & ~8191;
            for (var branch = start; branch + 9 <= offset; branch++)
            {
                if (program[branch..] is not [0xA5, _, 0xC9, < 3, 0xD0, 3, 0x4C, _, _, ..] ||
                    !PointsTo(program[(branch + 7)..], offset + 28) ||
                    program[(branch + 9)..offset].IndexOf(pair) < 0)
                {
                    continue;
                }
                return InlineGames(loader[25..28], pair, program[branch + 3], Word(loader[49..]));
            }
        }
        return [];
    }

    private byte[][] InlineGames(ReadOnlySpan<byte> selectors, ReadOnlySpan<byte> pair, int direct, int target)
    {
        var games = new List<byte[]>();
        for (var index = 0; index < selectors.Length; index++)
        {
            var selector = selectors[index];
            if (selector > 6)
            {
                return [];
            }
            int? entry = null;
            if (index == direct)
            {
                entry = target;
            }
            var game = Block(selector, entry);
            if (selector < 4)
            {
                var reset = Word(game.AsSpan(16 + 65536 - 4));
                game = new RamLaunch().WithStartup(game, [.. pair, 0x4C, (byte)reset, (byte)(reset >> 8)]);
            }
            games.Add(game);
        }
        return games.ToArray();
    }

    private byte[][] RamSwitch(ReadOnlySpan<byte> program)
    {
        var limit = Math.Min(program.Length, 131072);
        for (var offset = 0; offset + 49 <= limit; offset++)
        {
            var code = program[offset..limit];
            if (code is [0xA5, var cursor, 0x18, 0x69, 1, 0xC9, >= 2 and <= 7, 0xD0, 2, 0xA9, 0, 0x85, _, 0x60,
                0xA2, 0, 0xBD, _, _, 0x9D, 0, < 8, 0xE8, 0xD0, 0xF7, 0x4C, 0, _, 0xA9, 0, 0x8D, 0, 0x20,
                0x8D, 1, 0x20, 0xA5, _, 0x8D, 1, 0xA0, 0xF0, 3, 0x6C, 0xFC, 0xFF, 0x4C, _, >= 0x80, ..] &&
                code[12] == cursor && code[37] == cursor && code[21] == code[27] &&
                PointsTo(code[17..], offset + 28) && code[6] * 131072 <= program.Length)
            {
                var games = new List<byte[]> { Block(0, Word(code[47..])) };
                for (byte index = 1; index < code[6]; index++)
                {
                    games.Add(Block(index));
                }
                return games.ToArray();
            }
            if (code is [0xAD, _, < 8, 0xD0, 3, 0xE6, var state, 0x60, 0xA9, >= 5 and < 24, 0x85, _, 0x60,
                0xA2, 0, 0xBD, _, >= 0x80, 0x9D, _, < 8, 0xE8, 0xE0, >= 36, 0x90 or 0xD0, 0xF5, ..] &&
                state == code[11] && program.Length >= 524288)
            {
                var games = StateTable(program, offset);
                if (games.Length > 0)
                {
                    return games;
                }
            }
        }
        return [];
    }

    private byte[][] StateTable(ReadOnlySpan<byte> program, int position)
    {
        var page = position & ~8191;
        var offset = position & 8191;
        var bank = program.Slice(page, 8192);
        var code = program[position..];
        var source = Word(code[16..]) & 8191;
        if (bank[source..] is not [0xA9, _, 0xEA, 0xEA, 0xEA, 0xAE, var low, var high, 0xBD, _, _, 0x8E, 1, 0xA0,
            0xA9, _, 0xEA, 0xEA, 0xEA, 0xA9, _, 0xEA, 0xEA, 0xEA, 0xE0, 3, 0xD0, 5,
            0xA9, 0, 0x8D, 0, 0xA0, 0x6C, 0xFC, 0xFF, ..] || code[1] != low || code[2] != high)
        {
            return [];
        }
        var state = code[9];
        for (var start = 0; start + 5 + (state + 2) * 2 <= offset; start++)
        {
            if (bank[start..] is not [0xA5, var index, 0x20, _, _, ..] || index != code[6])
            {
                continue;
            }
            var table = start + 5;
            var input = Word(bank[(table + (state - 2) * 2)..]) & 8191;
            if (input >= offset || !PointsTo(bank[(table + (state + 1) * 2)..], offset + 13))
            {
                continue;
            }
            var controls = bank[input..offset];
            if (controls.IndexOf((ReadOnlySpan<byte>)[0xAD, low, high, 0x49, 1]) < 0 ||
                controls.IndexOf((ReadOnlySpan<byte>)[0xAD, low, high, 0x49, 2]) < 0)
            {
                continue;
            }
            var first = Block(0);
            var gameTable = first.AsSpan(16 + page + table);
            bank.Slice(table + (state - 1) * 2, 2).CopyTo(gameTable[((state - 4) * 2)..]);
            return [first, Block(1), Block(2), Block(3)];
        }
        return [];
    }

    private byte[][] CrossBankReturns(ReadOnlySpan<byte> program)
    {
        var first = CrossBankReturn(program[..131072]);
        var second = CrossBankReturn(program[131072..]);
        if (first is null || second is null)
        {
            return [];
        }
        var low = Block(0, second.Value.Entry);
        var high = Block(1, first.Value.Entry);
        DisableReturn(low, first.Value.Selector);
        DisableReturn(high, second.Value.Selector);
        return [low, high];
    }

    private (int Selector, int Entry)? CrossBankReturn(ReadOnlySpan<byte> program)
    {
        var bank = program[^8192..];
        for (var offset = 0; offset + 45 <= bank.Length; offset++)
        {
            var code = bank[offset..];
            if (code is [0xA2, 1, 0x4C, _, >= 0xE0, 0xA2, 0, 0xA9, >= 0x80, 0x48, 0xA9, _, 0x48,
                0x86, var selector, 0x20, _, _, 0x4C, 0, < 8, 0xA2, 0, 0xBD, _, _, 0x9D, 0, _, 0xE8,
                0xE0, >= 10, 0x90, 0xF5, 0x60, 0xA9, 0x80, 0x8D, 1, 0xA0, 0xA5, var stored, 0x8D, 0, 0x60, ..] &&
                selector == stored && code[20] == code[28] && PointsTo(code[3..], offset + 7) &&
                PointsTo(code[16..], offset + 21) && PointsTo(code[24..], offset + 35))
            {
                return (0xE000 + offset + 5, (code[8] << 8) + code[11] + 1);
            }
        }
        return null;
    }

    private void DisableReturn(byte[] game, int selector)
    {
        var bank = game.AsSpan(16 + 131072 - 8192, 8192);
        for (var offset = 0; offset + 18 <= bank.Length; offset++)
        {
            var code = bank[offset..];
            if (code is [0xAD, _, >= 0xE0, 0x29, var flag, 0xF0, 11, 0x20, _, _, 0xAD, _, < 8, 0xD0, 3,
                0x4C, _, _, ..] && Word(code[16..]) == selector)
            {
                bank[Word(code[1..]) & 8191] &= (byte)~flag;
                return;
            }
        }
    }

    private byte[][] HighBitSwitch(ReadOnlySpan<byte> program)
    {
        for (var offset = 0; offset + 37 <= 131072; offset++)
        {
            var code = program[offset..];
            if (code is not [0xA9, 0xC0, 0x8D, 0, 0x60, 0xA2, 0xFF, 0x9A, 0xA9, 0, 0x8D, 1, 0x20, 0x8D, 0,
                0x20, 0xA9, 0xC0, 0x8D, 0, 0x60, 0xEA, 0xEA, 0xEA, 0x4C, _, >= 0x80, 0xA9, 0x80, 0x8D,
                0, 0x60, 0xEA, 0xEA, 0x4C, _, >= 0x80, ..])
            {
                continue;
            }
            var bank = program.Slice(offset & ~8191, 8192);
            for (var table = 0; table + 4 <= bank.Length; table++)
            {
                if (PointsTo(bank[table..], offset) && PointsTo(bank[(table + 2)..], offset + 27))
                {
                    var characters = cartridge.CharacterRom.Span;
                    return [
                        new GameImage().Create(4, true, program[..131072], characters[..262144], Word(code[25..])),
                        new GameImage().Create(4, true, program[131072..], characters[262144..], Word(code[35..]))
                    ];
                }
            }
        }
        return [];
    }

    private bool PointsTo(ReadOnlySpan<byte> pointer, int offset) =>
        pointer[1] >= 0x80 && (Word(pointer) & 8191) == (offset & 8191);

    private ushort Word(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt16LittleEndian(bytes);
}
