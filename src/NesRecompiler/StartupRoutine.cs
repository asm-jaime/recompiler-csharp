using System.Buffers.Binary;
using NesRecompiler.Decoding;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class StartupRoutine(NromCartridge cartridge, ReadOnlyMemory<byte> mappedMenu = default)
{
    private const int Base = 0x7000;
    private const int Switch = 0x0400;
    private readonly byte[] trainer = new byte[512];
    private readonly Dictionary<int, int> targets = [];
    private readonly Dictionary<int, int> data = [];
    private int size;
    private ReadOnlySpan<byte> Menu => mappedMenu.IsEmpty switch
    {
        true => cartridge.ProgramRom.Span[..32768],
        false => mappedMenu.Span
    };

    public byte[] MenuLaunch(ReadOnlyMemory<byte> menu, ushort entry, int jump, int write, ReadOnlySpan<byte> setup)
    {
        var instructions = FindCode(entry, menu, true, jump);
        Append(setup);
        foreach (var instruction in instructions.Values.OrderBy(item => item.Address < entry))
        {
            var address = instruction.Address;
            var length = instruction.NextAddress - address;
            targets.Add(address, Append(menu.Span.Slice(address - 0x8000, length)));
        }
        foreach (var instruction in instructions.Values)
        {
            if (instruction.Address != jump && instruction.Address != write)
            {
                Rebase(instruction);
            }
        }
        return trainer[..size];
    }

    public byte[] Relocate(int offset, byte cursor, byte index, ReadOnlySpan<byte> record, byte? stackPointer)
    {
        var entry = offset + 0x8000;
        var instructions = FindCode(entry, cartridge.ProgramRom[..32768], true);
        if (stackPointer is byte stack)
        {
            Append([0xA2, stack, 0x9A]);
        }
        if (instructions.Values.Any(item => item.Mode == AddressMode.ZeroPage && item.Operand == cursor))
        {
            Append([0xA9, index, 0x85, cursor]);
        }
        var jump = Append([0x4C, 0, 0]);
        foreach (var (address, instruction) in instructions)
        {
            var length = instruction.NextAddress - address;
            targets.Add(address, Append(Menu.Slice(address - 0x8000, length)));
        }
        targets.Add(Switch, size);
        if (record[3] == 1)
        {
            Append(record);
        }
        else
        {
            Append(record[..2]);
            Append(record[5..]);
        }
        Write(jump + 1, targets[entry]);
        foreach (var instruction in instructions.Values)
        {
            Rebase(instruction);
        }
        return trainer[..size];
    }

    public byte[] Subroutine(ReadOnlyMemory<byte> menu, ushort entry, byte cursor, byte index, byte bank, ushort target)
    {
        var instructions = FindCode(entry, menu, false);
        var origin = 0x10000 - menu.Length;
        Append([0xA9, index, 0x85, cursor]);
        var call = Append([0x20, 0, 0]);
        Append([0xA2, bank, 0x4C, (byte)target, (byte)(target >> 8)]);
        foreach (var (address, instruction) in instructions)
        {
            var length = instruction.NextAddress - address;
            targets.Add(address, Append(menu.Span.Slice(address - origin, length)));
        }
        Write(call + 1, targets[entry]);
        foreach (var instruction in instructions.Values)
        {
            Rebase(instruction);
        }
        return trainer[..size];
    }

    private SortedDictionary<int, Instruction> FindCode(int entry, ReadOnlyMemory<byte> source, bool requireLaunch,
        int exit = -1)
    {
        var origin = 0x10000 - source.Length;
        var decoder = new InstructionDecoder(cartridge);
        var instructions = new SortedDictionary<int, Instruction>();
        var pending = new Stack<int>([entry]);
        var launches = false;
        var returns = false;
        while (pending.TryPop(out var address))
        {
            if (requireLaunch && address == Switch)
            {
                launches = true;
                continue;
            }
            if (instructions.ContainsKey(address))
            {
                continue;
            }
            if (address < origin || address >= 0xFFFA || instructions.Count >= trainer.Length)
            {
                throw new InvalidDataException("Invalid game initialization path.");
            }
            var instruction = decoder.DecodeCopy((ushort)address, address - origin, source);
            if (instruction is null || instruction.Operation is Operation.JumpIndirect or Operation.Break or
                Operation.ReturnFromInterrupt)
            {
                throw new InvalidDataException("Unsupported game initialization instruction.");
            }
            instructions.Add(address, instruction);
            if (address == exit)
            {
                launches = true;
                continue;
            }
            returns |= instruction.Operation == Operation.ReturnFromSubroutine;
            if (instruction.Mode == AddressMode.Relative)
            {
                pending.Push(instruction.NextAddress + (sbyte)instruction.Operand);
            }
            if (instruction.Operation is Operation.JumpAbsolute or Operation.JumpToSubroutine)
            {
                pending.Push(instruction.Operand);
            }
            if (instruction.Operation is not (Operation.JumpAbsolute or Operation.ReturnFromSubroutine))
            {
                pending.Push(instruction.NextAddress);
            }
        }
        if (requireLaunch && !launches || !requireLaunch && !returns)
        {
            throw new InvalidDataException("Initialization does not transfer to the game.");
        }
        return instructions;
    }

    private void Rebase(Instruction instruction)
    {
        var position = targets[instruction.Address];
        var operand = instruction.Operand;
        if (instruction.Operation is Operation.JumpToSubroutine or Operation.JumpAbsolute)
        {
            Write(position + 1, targets[operand]);
        }
        else if (instruction.Mode == AddressMode.Relative)
        {
            var destination = instruction.NextAddress + (sbyte)operand;
            var displacement = targets[destination] - position - 2;
            if (displacement is < -128 or > 127)
            {
                throw new InvalidDataException("Startup branch outside range.");
            }
            trainer[position + 1] = (byte)displacement;
        }
        else if (operand >= 0x8000)
        {
            if (instruction.Opcode is not (0xBD or 0xB9))
            {
                throw new InvalidDataException("Unsupported reference into menu ROM.");
            }
            if (!data.TryGetValue(operand, out var relocated))
            {
                relocated = CopyData(instruction.Address - 0x8000, operand);
            }
            Write(position + 1, relocated);
        }
    }

    private int CopyData(int offset, int address)
    {
        var copy = Menu[offset..];
        var bytes = Menu[(address - 0x8000)..];
        if (copy is [0xBD, _, _, 0x9D, _, < 8, 0xC9, var stop, 0xF0, 3, 0xE8, 0xD0, 0xF3, ..])
        {
            var end = bytes[..Math.Min(256, bytes.Length)].IndexOf(stop);
            if (end >= 0)
            {
                return Append(bytes[..(end + 1)]);
            }
        }
        if (copy is [0xB9, _, _, 0x99, _, < 8, 0xC8, 0xC9, var terminator, 0xD0, 0xF5, ..])
        {
            var end = bytes[..Math.Min(256, bytes.Length)].IndexOf(terminator);
            if (end >= 0)
            {
                return Append(bytes[..(end + 1)]);
            }
        }
        if (copy is [0xBD, _, _, 0x85, _, 0xBD, _, _, 0x85, _, 0xA0, 0, 0xB1, _, 0x99, _, < 8, 0xC8, 0xC9,
            var marker, 0xD0, 0xF6, 0x60, ..] && BinaryPrimitives.ReadUInt16LittleEndian(copy[6..]) == address + 1 &&
            bytes.Length >= 2)
        {
            var source = BinaryPrimitives.ReadUInt16LittleEndian(bytes) - 0x8000;
            if (source >= 0)
            {
                var range = Menu.Slice(source, Math.Min(256, Menu.Length - source));
                var end = range.IndexOf(marker);
                if (end >= 0)
                {
                    var pointer = Append([0, 0]);
                    Write(pointer, Append(range[..(end + 1)]));
                    data.Add(address + 1, pointer + 1);
                    return pointer;
                }
            }
        }
        var length = copy switch
        {
            [0xB9, _, _, 0x99, _, < 8, 0xC8, 0xC0, var count, 0xD0 or 0x90, 0xF5, ..] => count,
            [0xBD, _, _, 0x9D, _, < 8, 0xE8, 0xE0, var count, 0xD0, 0xF5, ..] => count,
            [0xBD, _, _, 0x95, _, 0xE8, 0xE0, var count, 0xD0, 0xF6, ..] => count,
            _ => 0
        };
        if (length == 0 || length > bytes.Length)
        {
            throw new InvalidDataException("Invalid menu data reference.");
        }
        return Append(bytes[..length]);
    }

    private void Write(int offset, int target) =>
        BinaryPrimitives.WriteUInt16LittleEndian(trainer.AsSpan(offset), (ushort)(Base + target));

    private int Append(ReadOnlySpan<byte> bytes)
    {
        var position = size;
        size += bytes.Length;
        if (size > trainer.Length)
        {
            throw new InvalidDataException("Startup exceeds trainer capacity.");
        }
        bytes.CopyTo(trainer.AsSpan(position));
        return position;
    }
}
