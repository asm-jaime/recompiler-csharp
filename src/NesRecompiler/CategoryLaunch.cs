using System.Buffers.Binary;
using NesRecompiler.Decoding;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class CategoryLaunch(NromCartridge cartridge)
{
    public byte[] Extract(ReadOnlySpan<byte> menu, ReadOnlySpan<byte> record)
    {
        var code = record.ToArray();
        var decoder = new InstructionDecoder(cartridge);
        var store = -1;
        var keepRegisters = false;
        var position = 0;
        while (position < code.Length)
        {
            var instruction = decoder.DecodeCopy((ushort)position, position, code);
            if (instruction is null || instruction.NextAddress > code.Length || instruction.Operation == Operation.Break)
            {
                break;
            }
            if (instruction.Opcode == 0x8D && instruction.Operand >= 0x8000)
            {
                store = position;
            }
            if (instruction.Opcode == 0x8D && instruction.Operand is >= 0x5800 and < 0x6000)
            {
                keepRegisters = true;
            }
            if (instruction.Operation == Operation.JumpAbsolute && store >= 0)
            {
                var mapped = new MappedGame(cartridge);
                var mapper = mapped.CreateMapper();
                mapper.Write(BinaryPrimitives.ReadUInt16LittleEndian(record[(store + 1)..]), 0, 0);
                var game = mapped.Extract(mapper, instruction.Operand);
                var startup = record[..instruction.NextAddress];
                if (keepRegisters)
                {
                    game[6] |= (byte)(cartridge.MapperNumber << 4);
                    game[7] = (byte)(cartridge.MapperNumber & 0xF0);
                    return new RamLaunch().WithStartup(game, startup);
                }
                if (startup.Length == 6)
                {
                    return game;
                }
                Span<byte> trainer = stackalloc byte[512];
                startup[..store].CopyTo(trainer);
                startup[(store + 3)..].CopyTo(trainer[store..]);
                var length = startup.Length - 3;
                if (store >= 3 && startup[0] == 0x20)
                {
                    length = RelocateCopy(menu, trainer, length);
                }
                return new RamLaunch().WithStartup(game, trainer[..length]);
            }
            position = instruction.NextAddress;
        }
        throw new InvalidDataException("No bank switch and jump in the selected launcher.");
    }

    private int RelocateCopy(ReadOnlySpan<byte> menu, Span<byte> trainer, int start)
    {
        var address = BinaryPrimitives.ReadUInt16LittleEndian(trainer[1..]);
        if (address < 0xC000)
        {
            throw new InvalidDataException("Invalid startup call.");
        }
        var code = menu[(address & 0x3FFF)..];
        var operand = 3;
        var size = 16;
        var count = 0;
        var sentinel = -1;
        switch (code)
        {
            case [0xA0, 0, 0xB9, _, >= 0xC0, 0x99, _, < 8, 0xC8, 0xC0, > 0, 0x90, 0xF5, 0xA9, _, 0x60, ..]:
                count = code[10];
                break;
            case [0xA0, 0, 0xB9, _, >= 0xC0, 0x99, _, < 8, 0xC9, _, 0xF0, 3, 0xC8, 0xD0, 0xF3, 0x60, ..]:
                sentinel = code[9];
                break;
            case [0x78, 0xD8, 0xA2, 0, 0xBD, _, >= 0xC0, 0x9D, _, < 8, 0xC9, _, 0xF0, 3, 0xE8, 0xD0, 0xF3,
                0xA2, _, 0x60, ..]:
                operand = 5;
                size = 20;
                sentinel = code[11];
                break;
            default:
                throw new InvalidDataException("Unknown startup copy routine.");
        }
        var source = BinaryPrimitives.ReadUInt16LittleEndian(code[operand..]) & 0x3FFF;
        var destination = BinaryPrimitives.ReadUInt16LittleEndian(code[(operand + 3)..]);
        if (sentinel >= 0)
        {
            count = menu.Slice(source, Math.Min(256, menu.Length - source)).IndexOf((byte)sentinel) + 1;
        }
        if (count == 0 || source + count > menu.Length || destination + count > 2048)
        {
            throw new InvalidDataException("Invalid startup copy range.");
        }
        code[..size].CopyTo(trainer[start..]);
        menu.Slice(source, count).CopyTo(trainer[(start + size)..]);
        BinaryPrimitives.WriteUInt16LittleEndian(trainer[1..], (ushort)(0x7000 + start));
        BinaryPrimitives.WriteUInt16LittleEndian(trainer[(start + operand)..], (ushort)(0x7000 + start + size));
        return start + size + count;
    }
}
