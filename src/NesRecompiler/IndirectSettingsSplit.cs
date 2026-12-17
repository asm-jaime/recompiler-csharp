using System.Buffers.Binary;
using NesRecompiler.Decoding;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class IndirectSettingsSplit(NromCartridge cartridge)
{
    private readonly MappedGame mapped = new(cartridge);
    private ReadOnlyMemory<byte> Menu => cartridge.ProgramRom[..32768];

    public byte[][] Extract()
    {
        var menu = Menu.Span;
        for (var position = 0; position + 45 <= menu.Length; position++)
        {
            var code = menu[position..];
            if (code is not [0xA5, var page, 0x8D, _, < 8, 0x0A, 0xAA, 0xCA, 0xCA, 0xBD, _, >= 0x80, 0x85, 2,
                0xBD, _, >= 0x80, 0x85, 3, 0xA5, var row, 0x8D, _, < 8, 0x0A, 0xA8, 0xB1, 2, 0x85, 0, 0xC8, 0xB1, 2,
                0x85, 1, 0xA0, 0, 0xB1, 0, 0x99, 0, 4, 0xC8, 0xD0, 0xF8, ..])
            {
                continue;
            }
            var table = Word(code[10..]);
            if (Word(code[15..]) != table + 1)
            {
                continue;
            }
            var (pages, rows) = Dimensions(menu, page, row);
            var commands = new List<ushort>();
            for (var number = 1; number <= pages; number++)
            {
                var entries = Pointer(table + 2 * (number - 1));
                for (var item = 0; item < rows; item++)
                {
                    var command = Pointer(entries + 2 * item);
                    if (command < 0x8000)
                    {
                        throw new InvalidDataException("Invalid game command.");
                    }
                    commands.Add(command);
                }
            }
            var source = ResolveHelpers(commands);
            var games = new byte[commands.Count][];
            for (var index = 0; index < commands.Count; index++)
            {
                games[index] = Launch(source, commands[index], [0xA9, (byte)(index / rows + 1), 0x8D, code[3], code[4],
                    0xA9, (byte)(index % rows), 0x8D, code[22], code[23]]);
            }
            return games;
        }
        return [];
    }

    private (int Pages, int Rows) Dimensions(ReadOnlySpan<byte> menu, byte page, byte row)
    {
        for (var offset = 0; offset + 22 <= menu.Length; offset++)
        {
            if (menu[offset..] is [0xA5, var selected, 0xC9, var last, 0xD0, _, 0xA5, var number, 0xC9, var pages,
                0xD0, 4, 0xA9, 0, 0x85, var reset, 0xE6, var next, 0xA9, 0xFF, 0x85, var wrap, ..] &&
                selected == row && wrap == row && number == page && reset == page && next == page &&
                pages is > 0 and <= 128 && last < 128)
            {
                return (pages, last + 1);
            }
        }
        throw new InvalidDataException("Missing indirect directory limits.");
    }

    private ushort Word(ReadOnlySpan<byte> code) => BinaryPrimitives.ReadUInt16LittleEndian(code);

    private ushort Pointer(int address)
    {
        if (address is < 0x8000 or > 0xFFFE)
        {
            throw new InvalidDataException("Invalid menu pointer.");
        }
        return Word(Menu.Span[(address - 0x8000)..]);
    }

    private ReadOnlyMemory<byte> ResolveHelpers(List<ushort> commands)
    {
        var source = Menu.ToArray();
        var runs = new Dictionary<(ushort Parameter, ushort Shared, ushort Register, ushort Target), List<int>>();
        foreach (var command in commands)
        {
            var position = command - 0x8000;
            var code = source.AsSpan(position);
            if (code is not [0xA9, _, 0x8D, _, < 8, ..])
            {
                continue;
            }
            var parameter = Word(code[3..]);
            while (code is [0xA9, _, 0x8D, _, < 8, ..])
            {
                position += 5;
                code = code[5..];
            }
            if (code is not [0x20, _, >= 0x80, 0x20, _, >= 0x80, 0x8D, _, >= 0x80, 0x4C, _, >= 0x80, ..])
            {
                continue;
            }
            var key = (parameter, Word(code[4..]), Word(code[7..]), Word(code[10..]));
            if (!runs.TryGetValue(key, out var calls))
            {
                calls = [];
                runs.Add(key, calls);
            }
            calls.Add(position + 1);
        }
        foreach (var calls in runs.Values)
        {
            if (calls.Count < 4 || calls.Count % 2 != 0)
            {
                continue;
            }
            var half = calls.Count / 2;
            var targets = calls.Select(call => Word(source.AsSpan(call))).ToArray();
            if (!CopySequence(targets.AsSpan(0, half), true) || !CopySequence(targets.AsSpan(half), false))
            {
                continue;
            }
            for (var index = 0; index < half; index++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(calls[half + index]), targets[index]);
            }
        }
        return source;
    }

    private bool CopySequence(ReadOnlySpan<ushort> calls, bool valid)
    {
        var previous = 0;
        foreach (var address in calls)
        {
            var code = Menu.Span[(address - 0x8000)..];
            var copy = code is [0xA0, 0, 0xB9, _, _, 0x99, _, < 8, 0xC8, 0xC9, 0x60, 0xD0, 0xF5, 0x60, ..];
            if (copy != valid || address <= previous)
            {
                return false;
            }
            previous = address;
        }
        return true;
    }

    private byte[] Launch(ReadOnlyMemory<byte> menu, ushort entry, ReadOnlySpan<byte> setup)
    {
        var decoder = new InstructionDecoder(cartridge);
        Instruction? write = null;
        var address = entry;
        while (address >= 0x8000 && address - entry < 256)
        {
            var instruction = decoder.DecodeCopy(address, address - 0x8000, menu);
            if (instruction is null)
            {
                break;
            }
            if (instruction.Opcode == 0x8D && instruction.Operand >= 0x8000)
            {
                write = instruction;
            }
            if (instruction.Operation == Operation.JumpAbsolute && write != null)
            {
                var mapper = mapped.CreateMapper();
                mapper.Write(write.Operand, 0, 0);
                var game = mapped.Extract(mapper, instruction.Operand, 4);
                var code = new StartupRoutine(cartridge).MenuLaunch(menu, entry, address, write.Address, setup);
                return new RamLaunch().WithStartup(game, code);
            }
            address = instruction.NextAddress;
        }
        throw new InvalidDataException("Missing bank write or direct entry.");
    }
}
