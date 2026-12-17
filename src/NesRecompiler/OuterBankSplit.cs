using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed partial class OuterBankSplit(NromCartridge cartridge)
{
    private sealed record Launch(byte[] Registers, bool Vertical, int? Entry, int Vector = 0xFFFC);

    public byte[][] Extract()
    {
        var program = cartridge.ProgramRom.Span;
        var launches = cartridge.MapperNumber switch
        {
            52 => RamSelectors(program),
            45 => RegisterTables(program),
            176 => Routines(program),
            _ => throw new InvalidDataException("Unsupported outer bank layout.")
        };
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
                    if (list.Count >= indexed.Count)
                    {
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
