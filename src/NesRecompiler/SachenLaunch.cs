using System.Buffers.Binary;
using NesRecompiler.Decoding;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class SachenLaunch(NromCartridge cartridge, byte cursor, byte index)
{
    private ReadOnlySpan<byte> Menu => cartridge.ProgramRom.Span[..32768];

    public (byte[] Code, ushort Entry) Banked(ReadOnlySpan<byte> prefix, ReadOnlySpan<byte> setup,
        ReadOnlySpan<byte> program)
    {
        var code = new List<byte> { 0xA9, index, 0x85, cursor };
        var staged = prefix.ToArray();
        Patch(staged, false);
        code.AddRange(staged);
        var launcher = setup.ToArray();
        var jump = Patch(launcher, true);
        if (jump < 0)
        {
            throw new InvalidDataException("Missing launch vector.");
        }
        var vector = Word(launcher.AsSpan(jump + 1));
        if (vector is not (0xFFFC or 0xFFFE))
        {
            throw new InvalidDataException("Invalid launch vector.");
        }
        var entry = Word(program[(vector - 0x8000)..]);
        code.AddRange(launcher[..jump]);
        code.AddRange([0x4C, (byte)entry, (byte)(entry >> 8)]);
        return (code.ToArray(), entry);
    }

    public (byte[] Code, ushort Entry) Embedded(ReadOnlySpan<byte> prefix)
    {
        var staged = prefix.ToArray();
        var end = Patch(staged, false, true);
        if (end < 0)
        {
            throw new InvalidDataException("No embedded game selection.");
        }
        for (var position = 0; position + 3 <= end; position++)
        {
            if (staged[position] is not (0x8D or 0x8E or 0xEE) || staged[position + 2] is < 3 or >= 8)
            {
                continue;
            }
            var flag = Word(staged.AsSpan(position + 1));
            if (Entry(flag) is not { } entry)
            {
                continue;
            }
            var code = new List<byte> { 0xA9, index, 0x85, cursor, 0x20, 10, 0x70, 0x4C, (byte)entry, (byte)(entry >> 8) };
            code.AddRange(staged[..(end + 1)]);
            return (code.ToArray(), entry);
        }
        throw new InvalidDataException("Missing embedded game entry.");
    }

    private ushort? Entry(ushort flag)
    {
        for (var position = 0; position + 8 <= Menu.Length; position++)
        {
            var code = Menu[position..];
            if (code[0] != 0xAD || Word(code[1..]) != flag)
            {
                continue;
            }
            if (code[3..] is [0xF0, 3, 0x4C, _, >= 0x80, ..])
            {
                return Word(code[6..]);
            }
            if (code[3..] is [0xC9, _, 0xF0, 6, 0xA2, _, 0x9A, 0x4C, _, >= 0x80, ..])
            {
                return Word(code[11..]);
            }
        }
        return null;
    }

    private int Patch(byte[] code, bool findJump, bool findReturn = false)
    {
        var decoder = new InstructionDecoder(cartridge);
        var position = 0;
        while (position < code.Length)
        {
            var instruction = decoder.DecodeCopy((ushort)position, position, code)
                ?? throw new InvalidDataException("Incomplete register setup.");
            if (findJump && instruction.Operation == Operation.JumpIndirect ||
                findReturn && instruction.Operation == Operation.ReturnFromSubroutine)
            {
                return position;
            }
            if (instruction.Operand >= 0x8000 && instruction.Mode is AddressMode.AbsoluteX or AddressMode.AbsoluteY)
            {
                var table = instruction.Operand - 0x8000;
                if (table + index >= Menu.Length)
                {
                    throw new InvalidDataException("Game selection outside register table.");
                }
                code[position] = instruction.Opcode switch
                {
                    0xB9 or 0xBD => 0xA9,
                    0x19 => 0x09,
                    _ => throw new InvalidDataException("Unsupported register table access.")
                };
                code[position + 1] = Menu[table + index];
                code[position + 2] = 0xEA;
            }
            position = instruction.NextAddress;
        }
        return -1;
    }

    private ushort Word(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt16LittleEndian(data);
}
