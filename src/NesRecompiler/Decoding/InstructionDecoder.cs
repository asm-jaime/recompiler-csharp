using NesRecompiler.Runtime;

namespace NesRecompiler.Decoding;

public enum Operation
{
    LoadAccumulatorImmediate,
    StoreAccumulatorZeroPage,
    JumpAbsolute,
    SetInterruptDisable
}

public readonly record struct CodeLocation(ushort Address, int ProgramOffset, int? OperandOffset, int? HighOffset);

public sealed record Instruction(CodeLocation Location, Operation Operation, ushort Operand)
{
    public ushort Address => Location.Address;
    public int ProgramOffset => Location.ProgramOffset;
    public int? OperandOffset => Location.OperandOffset;
    public int? HighOffset => Location.HighOffset;
}

internal sealed class InstructionDecoder(NromCartridge cartridge)
{
    public Instruction Decode(ushort address)
    {
        var opcode = cartridge.Read(address);
        var operation = opcode switch
        {
            0x78 => Operation.SetInterruptDisable,
            0xA9 => Operation.LoadAccumulatorImmediate,
            0x85 => Operation.StoreAccumulatorZeroPage,
            0x4C => Operation.JumpAbsolute,
            _ => throw new NotSupportedException($"Unsupported opcode ${opcode:X2} at CPU ${address:X4}.")
        };

        if (operation is Operation.SetInterruptDisable)
        {
            var implied = new CodeLocation(address, cartridge.ProgramOffset(address), null, null);
            return new Instruction(implied, operation, 0);
        }

        var operandAddress = (ushort)(address + 1);
        ushort operand = cartridge.Read(operandAddress);
        int? highOffset = null;
        if (operation is Operation.JumpAbsolute)
        {
            var highAddress = (ushort)(address + 2);
            operand |= (ushort)(cartridge.Read(highAddress) << 8);
            highOffset = cartridge.ProgramOffset(highAddress);
        }

        var location = new CodeLocation(address, cartridge.ProgramOffset(address),
            cartridge.ProgramOffset(operandAddress), highOffset);
        return new Instruction(location, operation, operand);
    }
}
