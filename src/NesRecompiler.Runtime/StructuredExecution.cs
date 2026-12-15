namespace NesRecompiler.Runtime;

public sealed partial class RecompiledMachine
{
    private (long Cycle, ushort Next, byte Value, byte Target)? comparison;
    public long StructuredBranches { get; private set; }
    public long ResumedBranches { get; private set; }

    public void CompareForBranch(byte target)
    {
        CompareAccumulator(target);
        comparison = (Cycles, ProgramCounter, Accumulator, target);
    }

    public void CompareYForBranch(byte target)
    {
        CompareY(target);
        comparison = (Cycles, ProgramCounter, State.Y, target);
    }

    public void BranchOnComparison(byte opcode, byte displacement, Func<byte, byte, bool> choose)
    {
        if (comparison is { } operands && operands.Cycle == Cycles && operands.Next == ProgramCounter)
        {
            comparison = null;
            StructuredBranches++;
            Branch(opcode, displacement, choose(operands.Value, operands.Target));
            return;
        }

        ResumedBranches++;
        var taken = opcode switch
        {
            0x90 => (State.Status & Carry) == 0,
            0xB0 => (State.Status & Carry) != 0,
            0xF0 => Zero,
            0xD0 => !Zero,
            _ => throw new ArgumentOutOfRangeException(nameof(opcode))
        };
        Branch(opcode, displacement, taken);
    }

    public void Advance(byte step, Func<byte, byte, byte> advance)
    {
        if ((State.Status & Carry) != 0)
        {
            AddWithCarry(step);
            return;
        }
        var result = advance(Accumulator, step);
        SetFlag(Carry, Accumulator + step > 255);
        SetFlag(Overflow, (~(Accumulator ^ step) & (Accumulator ^ result) & 0x80) != 0);
        LoadAccumulator(result);
    }
}
