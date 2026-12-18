using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed partial class OuterBankSplit(NromCartridge cartridge)
{
    private sealed record Launch(byte[] Registers, bool Vertical, int? Entry, int Vector = 0xFFFC,
        byte[]? Startup = null, int? PatternPage = null);

    public byte[][] Extract()
    {
        var program = cartridge.ProgramRom.Span;
        if (cartridge.MapperNumber == 176 && cartridge.CharacterRom.IsEmpty)
        {
            var graphics = new FkGraphicsMenu().Extract(program);
            if (graphics.Length > 0)
            {
                return graphics;
            }
        }
        var launches = cartridge.MapperNumber switch
        {
            52 => RamSelectors(program),
            45 => RegisterTables(program),
            176 => FkLaunches(program),
            _ => throw new InvalidDataException("Unsupported outer bank layout.")
        };
        if (launches.Count < 2 && cartridge.MapperNumber is 45 or 176)
        {
            launches = PatternLaunches(program);
        }
        if (launches.Count < 2 && cartridge.MapperNumber == 45)
        {
            launches = SizeColumns(program);
        }
        if (cartridge.MapperNumber == 45 && program.Length == 131072 && cartridge.CharacterRom.Length == 65536 &&
            launches is [{ Registers: [_, var outer, 0x1D, 0xF0], Entry: int entry } resident, _, ..] &&
            (outer & 15) == 0 && entry != cartridge.ResetVector && new ResidentGame().StartsGame(program, entry) &&
            MissingGroups(launches, program))
        {
            return [new GameImage().Create(4, resident.Vertical, program, cartridge.CharacterRom.Span, entry)];
        }
        var games = new List<byte[]>();
        foreach (var launch in launches)
        {
            var mapper = new MappedGame(cartridge).CreateMapper();
            for (var index = 0; index < launch.Registers.Length; index++)
            {
                var register = cartridge.MapperNumber switch
                {
                    176 => 0x5FF0 + index,
                    _ => 0x6000
                };
                mapper.WriteLow((ushort)register, launch.Registers[index]);
            }
            if (!launch.Vertical)
            {
                mapper.Write(0xA000, 1, 0);
            }
            var game = new Mmc3Game(cartridge).Extract(mapper, launch.Entry, launch.Vector);
            if (launch.PatternPage is int page)
            {
                var programSize = game[4] * 16384;
                game = new GameImage().Create(0, launch.Vertical, game.AsSpan(16, programSize),
                    program.Slice(page * 8192, 8192));
            }
            var startup = launch.Startup;
            if (cartridge.MapperNumber == 45 && game[6] >> 4 == 4 && startup is null)
            {
                startup = new Mmc3FrameSetup(NromCartridge.FromINes(game)).BeforeReset();
            }
            if (startup is { Length: > 0 })
            {
                var reset = Word(game.AsSpan(16 + game[4] * 16384 - 4));
                game = new RamLaunch().WithStartup(game, [.. startup, 0x4C, (byte)reset, (byte)(reset >> 8)]);
            }
            if (!games.Any(other => other.AsSpan().SequenceEqual(game)))
            {
                games.Add(game);
            }
        }
        if (games.Count < 2)
        {
            return [];
        }
        return games.ToArray();
    }

    private bool MissingGroups(List<Launch> launches, ReadOnlySpan<byte> program)
    {
        var missing = false;
        foreach (var launch in launches.Skip(1))
        {
            if (launch is not { Entry: null, Vector: 0xFFFC, Registers: [_, var outer, _, _] })
            {
                return false;
            }
            var mapper = new MappedGame(cartridge).CreateMapper();
            foreach (var value in launch.Registers)
            {
                mapper.WriteLow(0x6000, value);
            }
            var offset = mapper.ProgramOffset(0xFFFC);
            if (offset == program.Length - 4)
            {
                continue;
            }
            if (outer < program.Length / 8192 || Word(program[offset..]) is not (0 or 0xFFFF))
            {
                return false;
            }
            missing = true;
        }
        return missing;
    }

    private List<Launch> Routines(ReadOnlySpan<byte> program)
    {
        var best = new List<Launch>();
        var indexed = new List<Launch>();
        var group = new List<Launch>();
        var previous = -1;
        for (var position = 0; position + 18 <= program.Length; position++)
        {
            var code = program[position..];
            if (cartridge.MapperNumber == 176 && code is [0x8D, 0xF2, 0x5F, ..])
            {
                var prefix = code[3..] switch
                {
                    [0x4C or 0x6C, ..] => 6,
                    [0xAD, _, _, 0x8D, 0, 0xA0, 0x6C, ..] => 12,
                    _ => 0
                };
                if (prefix != 0)
                {
                    var list = PointerTable(code[prefix..], position + prefix);
                    if (list.Count >= 2 && list.Count >= indexed.Count)
                    {
                        DedicatedLaunchers(program, position & ~8191, list);
                        indexed = list;
                    }
                }
            }
            if (code[0] != 0xA9 || code[2] != 0x8D)
            {
                continue;
            }
            byte[] registers;
            if (cartridge.MapperNumber == 45 && code is
                [_, var first, _, <= 3, 0x60, 0xA9, var second, 0x8D, <= 3, 0x60,
                    0xA9, var third, 0x8D, <= 3, 0x60, 0xA9, var last, 0x8D, <= 3, 0x60, ..] &&
                (last & 0x40) != 0)
            {
                registers = [first, second, third, last];
            }
            else if (cartridge.MapperNumber == 176 && code is
                [_, var mode, _, 0xF0, 0x5F, 0xA9, var programBank, 0x8D, 0xF1, 0x5F,
                    0xA9, var characterBank, 0x8D, 0xF2, 0x5F, ..] && (mode & 7) <= 4 &&
                program[..position] is not [.., 0xA9, 2, 0x8D, 0xF3, 0x5F] and
                    not [.., 0x8D, 0 or 1, 0x20])
            {
                registers = [mode, programBank, characterBank];
            }
            else
            {
                continue;
            }
            var vertical = program[..position] is not [.., 0xA9, 1, 0x8D, 0, 0xA0];
            var launch = Jump(code[(registers.Length * 5)..], registers, vertical);
            if (launch is null)
            {
                continue;
            }
            if (position - previous > 256)
            {
                group = [];
            }
            previous = position;
            if (!group.Any(item => item.Registers.AsSpan().SequenceEqual(registers)))
            {
                group.Add(launch);
            }
            if (group.Count > best.Count)
            {
                best = group;
            }
        }
        if (indexed.Count >= 2)
        {
            return indexed;
        }
        if (best.Count < 2)
        {
            return [];
        }
        return best;
    }

    private void DedicatedLaunchers(ReadOnlySpan<byte> program, int bank, List<Launch> launches)
    {
        var menu = program.Slice(bank, 8192);
        for (var index = 0; index + 40 <= menu.Length; index++)
        {
            if (menu[index..] is not [0xA2, 0, 0xBD, _, >= 0x80, 0x9D, 0, var page, 0xE8, 0xE0, >= 23, 0xD0, 0xF5,
                0x4C, 0, var target, 0x60, 0xA9, 0x44, 0x8D, 0xF3, 0x5F, 0xA9, var mode, 0x8D, 0xF0, 0x5F,
                0xA9, var programBank, 0x8D, 0xF1, 0x5F, 0xA9, var graphics, 0x8D, 0xF2, 0x5F, ..] ||
                page != target || page >= 8 || (Word(menu[(index + 3)..]) & 8191) != index + 17)
            {
                continue;
            }
            var address = Word(menu[(index + 3)..]) - 17;
            if (menu[..index] is [.., 0x8D, 0xF2, 0x5F, 0x6C, _, 0] &&
                !CalledDirectly(menu, address))
            {
                continue;
            }
            var transfer = menu[(index + 37)..];
            var setup = new List<byte>(FrameSetup(menu, index, address));
            if (transfer is [0xA2, var argument, ..] && menu[index + 10] >= 25)
            {
                if (menu[..index] is [.., 0xA9, var value, 0x85, var variable, 0xA0, var y])
                {
                    setup.AddRange([0xA9, value, 0x85, variable, 0xA0, y]);
                }
                setup.AddRange([0xA2, argument]);
                transfer = transfer[2..];
            }
            if (transfer is not [0x4C, _, >= 0x80, ..])
            {
                continue;
            }
            for (var offset = 0; offset + 14 <= menu.Length; offset++)
            {
                if (menu[offset..] is [0xA9, var value, 0x48, 0xA9, _, 0x8D, _, < 8, 0x20, _, _, 0x4C, ..] &&
                    Word(menu[(offset + 12)..]) == address)
                {
                    setup.AddRange([0xA9, value, 0x48]);
                    break;
                }
            }
            for (var slot = 0; slot < launches.Count; slot++)
            {
                var launch = launches[slot];
                if (launch.Registers.AsSpan().SequenceEqual([mode, programBank, graphics]))
                {
                    launches[slot] = launch with { Entry = Word(transfer[1..]), Startup = setup.ToArray() };
                }
            }
        }
    }

    private bool CalledDirectly(ReadOnlySpan<byte> bank, int address)
    {
        for (var offset = 0; offset + 3 <= bank.Length; offset++)
        {
            if (bank[offset] is 0x20 or 0x4C && Word(bank[(offset + 1)..]) == address)
            {
                return true;
            }
        }
        return false;
    }

    private byte[] FrameSetup(ReadOnlySpan<byte> bank, int loader, int address)
    {
        for (var position = 0; position + 3 <= bank.Length; position++)
        {
            if (position != loader && (bank[position] != 0x4C || Word(bank[(position + 1)..]) != address))
            {
                continue;
            }
            var start = Math.Max(0, position - 128);
            var caller = bank[start..position];
            var reset = caller.LastIndexOf((ReadOnlySpan<byte>)[0x78, 0xD8]);
            var stack = caller.LastIndexOf((ReadOnlySpan<byte>)[0x78, 0xA2, 0xFF, 0x9A]);
            if (stack > reset && caller[stack..].Contains((byte)0xD8))
            {
                reset = stack;
            }
            if (reset < 0)
            {
                continue;
            }
            for (var index = reset + 2; index + 5 <= caller.Length; index++)
            {
                if (caller[index..] is [0xA9, 0x40 or 0xC0, 0x8D, 0x17, 0x40, ..])
                {
                    var first = caller.Length;
                    while (first >= index + 9 && caller[..first] is [.., 0xA9, _, 0x85, _])
                    {
                        first -= 4;
                    }
                    return [.. caller.Slice(index, 5), .. caller[first..]];
                }
                if (caller[index..] is [0xA0, 0x40 or 0xC0, 0x8E, 0x10, 0x40, 0x8C, 0x17, 0x40, ..])
                {
                    return [0xA9, caller[index + 1], 0x8D, 0x17, 0x40];
                }
            }
        }
        return [];
    }

    private Launch? Jump(ReadOnlySpan<byte> code, byte[] registers, bool vertical)
    {
        for (var offset = 0; offset <= 32 && offset + 3 <= code.Length;)
        {
            var instruction = code[offset..];
            switch (instruction)
            {
                case [0x4C, _, >= 0x80, ..]:
                    return new Launch(registers, vertical, Word(instruction[1..]));
                case [0x6C, >= 0xE0 and < 0xFF, 0xFF, ..]:
                    return new Launch(registers, vertical, null, Word(instruction[1..]));
                case [0xA9, var value, 0x8D, 0, 0xA0, ..]:
                    vertical = (value & 1) == 0;
                    offset += 5;
                    break;
                case [0xA9, _, 0x8D, 1, 0xA0, ..]:
                case [0xA9, _, 0x8D, 0, 0xE0 or 0x20, ..]:
                    offset += 5;
                    break;
                case [0x8E, 0, 0x80, 0x8C, 1, 0x80, ..]:
                    offset += 6;
                    break;
                case [0x8D, _, < 8, ..]:
                    offset += 3;
                    break;
                case [0xA0 or 0xA2 or 0x84 or 0xD0, _, ..]:
                    offset += 2;
                    break;
                case [0xEA or 0xCA or 0xC8 or 0xE8 or 0x78 or 0xD8 or 0x9A, ..]:
                    offset++;
                    break;
                default:
                    return null;
            }
        }
        return null;
    }

    private List<Launch> PointerTable(ReadOnlySpan<byte> data, int position)
    {
        var first = Word(data);
        var size = (first & 8191) - (position & 8191);
        if (first < 0x8000 || size is < 4 or > 128 || (size & 1) != 0 || size / 2 * 7 > data.Length)
        {
            return [];
        }
        var stride = 6;
        for (var index = 2; index < size; index += 2)
        {
            if (Word(data[index..]) == first + 5)
            {
                stride = 5;
            }
        }
        if (size / 2 * (stride + 2) > data.Length)
        {
            return [];
        }
        var records = data[size..];
        var launches = new List<Launch>();
        var visited = new HashSet<int>();
        for (var index = 0; index < size; index += 2)
        {
            var offset = Word(data[index..]) - first;
            if (offset < 0 || offset >= size / 2 * stride || offset % stride != 0 || !visited.Add(offset))
            {
                return [];
            }
            var row = records[offset..];
            if ((row[0] & 7) > 4 || row[4] < 0x80 || stride == 6 && row[5] > 1)
            {
                return [];
            }
            launches.Add(new Launch(row[..3].ToArray(), stride == 5 || row[5] == 0, Word(row[3..])));
        }
        return launches;
    }

    private ushort Word(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt16LittleEndian(data);
}
