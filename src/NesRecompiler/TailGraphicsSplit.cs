using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class TailGraphicsSplit(NromCartridge cartridge)
{
    private const int Size = 32768;

    public byte[][] Extract()
    {
        var program = cartridge.ProgramRom.Span;
        for (var bank = 0; bank + Size <= program.Length; bank += Size)
        {
            var menu = program.Slice(bank, Size);
            if (cartridge.MapperNumber == 61 && LocalChoices(menu) is { Length: > 0 } choices)
            {
                return choices;
            }
            for (var offset = 0; offset + 77 <= menu.Length; offset++)
            {
                var code = menu[offset..];
                if (code is [0xA6, _, 0xBD, _, _, 0x85, 10, 0xA9, 0x8D, 0x8D, 0, 4, 0xA9, 0x80, 0x8D, 2, 4,
                    0xBD, _, _, 0x8D, 1, 4, 0xBD, _, _, 0x85, 1, 0xBD, _, _, 0x85, 0,
                    0xA0, 15, 0xB1, 0, 0x99, 0, 7, 0x88, 0x10, 0xF8, 0xC8, 0xB9, _, _, 0x99, 3, 4, 0xC8, 0xD0, 0xF7,
                    0xBD, _, _, 0x85, 0, 0xBD, _, _, 0x85, 1, 0xB1, 0, 0x99, 0, 5, 0xC8, 0xD0, 0xF8,
                    0x20, _, _, 0x4C, 0, 4, ..])
                {
                    return ReadGames(menu, code);
                }
            }
        }
        return [];
    }

    private byte[][] LocalChoices(ReadOnlySpan<byte> menu)
    {
        for (var offset = 0; offset + 37 <= menu.Length; offset++)
        {
            if (menu[offset..] is not [0xA5, _, 0xC9, > 0 and <= 32, 0xD0, 3, 0x4C, _, >= 0x80,
                0xC9, _, 0xD0, 3, 0x4C, _, >= 0x80, ..])
            {
                continue;
            }
            var code = menu[(offset + 2)..];
            var switched = code[1];
            var local = new List<ushort>();
            while (code is [0xC9, var choice, 0xD0, 3, 0x4C, _, >= 0x80, ..] && choice == switched + local.Count)
            {
                local.Add(BinaryPrimitives.ReadUInt16LittleEndian(code[5..]));
                code = code[7..];
            }
            if (code is not [0x0A, 0x0A, 0x0A, 0xAA, 0xA0, 0, 0xBD, _, >= 0x80, 0x99, 0x80, 3, 0xE8, 0xC8,
                0xC0, 8, 0x90, 0xF4, 0x4C, 0x80, 3, ..])
            {
                continue;
            }
            var table = Offset(code[7..]);
            if (table < 2 || table + switched * 8 - 2 > menu.Length)
            {
                throw new InvalidDataException("Truncated switched pairs.");
            }
            var games = new List<byte[]>();
            var launch = new RamRoutineSplit(cartridge);
            for (var index = 0; index < switched; index++)
            {
                var address = table + index * 8;
                if (BinaryPrimitives.ReadUInt16LittleEndian(menu[(address - 2)..]) != index + 1)
                {
                    throw new InvalidDataException("Switched pairs are out of sequence.");
                }
                var routine = menu.Slice(address, 6);
                var game = launch.Launch(routine);
                games.Add(WithGraphicsService(game, routine, menu));
            }
            foreach (var target in local)
            {
                games.Add(new GameImage().Create(0, cartridge.VerticalMirroring, menu, [], target));
            }
            return games.ToArray();
        }
        return [];
    }

    private byte[] WithGraphicsService(byte[] game, ReadOnlySpan<byte> routine, ReadOnlySpan<byte> menu)
    {
        if (game[4] != 2 || (game[6] & 4) != 0)
        {
            return game;
        }
        var program = game.AsSpan(16, Size);
        for (var offset = 0; offset + 15 <= program.Length; offset++)
        {
            var load = program[offset..];
            if (load is not [0x8D, _, 0x80, 0xA0, 0x40, 0xB9, _, _, 0x99, _, < 8, 0x88, 0xD0, 0xF7, 0x60, ..])
            {
                continue;
            }
            var source = BinaryPrimitives.ReadUInt16LittleEndian(load[6..]) + 1 - 0x8000;
            if (source < 0 || source + 64 > menu.Length)
            {
                continue;
            }
            var service = menu.Slice(source, 64).ToArray();
            if (service is not [0x8D, _, 0x80, 0xAD, _, < 8, 0x0A, 0x0A, 0x0A, 0x0A, 0x0A, 9, ..] ||
                !service.AsSpan(47, 3).SequenceEqual(routine[..3]))
            {
                continue;
            }
            var graphics = new MappedGame(cartridge);
            var mapper = graphics.CreateMapper();
            mapper.Write(BinaryPrimitives.ReadUInt16LittleEndian(service.AsSpan(1)), 0, 0);
            var pages = graphics.Program(mapper);
            if (pages.Length != Size)
            {
                throw new InvalidDataException("Invalid shared graphics pages.");
            }
            service[1] = 1;
            service[48] = 0;
            var startup = new List<byte>();
            var cache = service.AsSpan(4, 2);
            if (load[15..] is [_, 0xCD, _, _, 0xF0, _, 0x8D, _, _, ..] &&
                load.Slice(17, 2).SequenceEqual(cache) && load.Slice(22, 2).SequenceEqual(cache) &&
                InitializesCache(menu, cache))
            {
                startup.AddRange([0xA9, 0xFF, 0x8D, cache[0], cache[1]]);
            }
            load[..3].Fill(0xEA);
            BinaryPrimitives.WriteUInt16LittleEndian(load[6..], (ushort)(0x7002 + startup.Count));
            var combined = new byte[Size * 2];
            program.CopyTo(combined);
            pages.CopyTo(combined.AsSpan(Size));
            var entry = BinaryPrimitives.ReadUInt16LittleEndian(routine[4..]);
            var banked = new GameImage().Create(61, (game[6] & 1) != 0, combined, [], entry);
            return new RamLaunch().WithStartup(banked, [.. startup, 0x4C, routine[4], routine[5], .. service]);
        }
        return game;
    }

    private bool InitializesCache(ReadOnlySpan<byte> menu, ReadOnlySpan<byte> cache)
    {
        for (var offset = 0; offset + 5 <= menu.Length; offset++)
        {
            if (menu[offset..] is not [0xA9, 0xFF, 0x8D, ..])
            {
                continue;
            }
            var code = menu[(offset + 2)..];
            while (code is [0x8D, _, < 8, ..])
            {
                if (code.Slice(1, 2).SequenceEqual(cache))
                {
                    return true;
                }
                code = code[3..];
            }
        }
        return false;
    }

    private int Offset(ReadOnlySpan<byte> code) => BinaryPrimitives.ReadUInt16LittleEndian(code) & 0x7FFF;

    private byte[][] ReadGames(ReadOnlySpan<byte> menu, ReadOnlySpan<byte> code)
    {
        var pages = Offset(code[3..]);
        var banks = Offset(code[18..]);
        var tileHigh = Offset(code[24..]);
        var tileLow = Offset(code[29..]);
        var routineLow = Offset(code[54..]);
        var routineHigh = Offset(code[59..]);
        var count = tileLow - tileHigh;
        if (count is < 2 or > 256 || count != routineHigh - routineLow || count + tileLow > Size ||
            count + routineHigh > Size || count + banks > Size || count + pages > Size)
        {
            throw new InvalidDataException("Invalid graphics or launch pointer table.");
        }
        var mapper = new MappedGame(cartridge).CreateMapper();
        var launcher = new RamRoutineSplit(cartridge);
        var games = new byte[count][];
        for (var index = 0; index < count; index++)
        {
            var page = menu[pages + index] << 8;
            var tile = menu[tileLow + index] | (menu[tileHigh + index] & 127) << 8;
            var routine = menu[routineLow + index] | (menu[routineHigh + index] & 127) << 8;
            if (page is < 0x8000 or > 0xE000 || page % 16384 > 8192 || tile + 16 > Size)
            {
                throw new InvalidDataException("Invalid graphics source.");
            }
            mapper.Write((ushort)(0x8000 | menu[banks + index]), 0, 0);
            var source = mapper.ProgramOffset((ushort)page);
            var graphics = cartridge.ProgramRom.Slice(source, 8192).ToArray();
            menu.Slice(tile, 16).CopyTo(graphics.AsSpan(^16));
            games[index] = launcher.Launch(menu[routine..], graphics);
        }
        return games;
    }
}
