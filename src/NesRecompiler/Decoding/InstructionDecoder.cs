using NesRecompiler.Runtime;

namespace NesRecompiler.Decoding;

public enum Operation
{
    LoadAccumulatorImmediate,
    StoreAccumulatorZeroPage,
    JumpAbsolute
}

public sealed record Instruction(ushort Address, int ProgramOffset, Operation Operation, ushort Operand);

internal sealed class InstructionDecoder(NromCartridge cartridge)
{
    public Instruction Decode(ushort address)
    {
        var opcode = cartridge.Read(address);
        var operation = opcode switch
        {
            0xA9 => Operation.LoadAccumulatorImmediate,
            0x85 => Operation.StoreAccumulatorZeroPage,
            0x4C => Operation.JumpAbsolute,
            _ => throw new NotSupportedException($"Unsupported opcode ${opcode:X2} at CPU ${address:X4}.")
        };

        ushort operand = cartridge.Read((ushort)(address + 1));
        if (operation is Operation.JumpAbsolute)
        {
            operand |= (ushort)(cartridge.Read((ushort)(address + 2)) << 8);
        }

        return new Instruction(address, cartridge.ProgramOffset(address), operation, operand);
    }
}
