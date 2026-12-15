namespace NesRecompiler.Runtime;

public readonly record struct RuleLocation(ushort Pc, int Offset, string Rule, string Source);

public interface IRuleMap
{
    RuleLocation[] RuleLocations { get; }
}

public readonly record struct RuleVisit(ushort Pc, int Offset, string Rule, string Execution);

public sealed partial class RecompiledMachine
{
    private (long Cycle, ushort Next, byte Value, byte Target)? comparison;
    private (long Cycle, ushort Next, byte Value)? branchInput;
    public long StructuredBranches { get; private set; }
    public long ResumedBranches { get; private set; }

    public event Action<RuleVisit>? RuleCompleted;
    private string? fallback;

    public void CompleteRule(ushort pc, int offset, string rule)
    {
        RuleCompleted?.Invoke(new RuleVisit(pc, offset, rule, fallback ?? "Called"));
        fallback = null;
    }

    public void UseFallback(string reason)
    {
        fallback = reason;
    }

    public void LoadForBranches(byte value)
    {
        LoadAccumulator(value);
        branchInput = (Cycles, ProgramCounter, value);
    }

    public void LoadYForBranch(byte value)
    {
        LoadY(value);
        branchInput = (Cycles, ProgramCounter, value);
    }

    public void DecrementForBranch(ushort address)
    {
        byte result = 0;
        ModifyMemory(address, value => result = Decrement(value));
        branchInput = (Cycles, ProgramCounter, result);
    }

    public void BranchOnLoad(byte opcode, byte displacement, Func<byte, bool> choose)
    {
        if (branchInput is { } input && input.Cycle == Cycles && input.Next == ProgramCounter)
        {
            branchInput = null;
            var taken = choose(input.Value);
            StructuredBranches++;
            Branch(opcode, displacement, taken);
            if (!taken && opcode == 0x30)
            {
                branchInput = (Cycles, ProgramCounter, input.Value);
            }
            return;
        }

        ResumedBranches++;
        UseFallback("Live flags");
        var resume = opcode switch
        {
            0x10 => !Negative,
            0x30 => Negative,
            0xF0 => Zero,
            _ => throw new ArgumentOutOfRangeException(nameof(opcode))
        };
        Branch(opcode, displacement, resume);
    }

    public void CompareForBranch(byte target)
    {
        CompareAccumulator(target);
        comparison = (Cycles, ProgramCounter, Accumulator, target);
    }

    public void CompareXForBranch(byte target)
    {
        CompareX(target);
        comparison = (Cycles, ProgramCounter, State.X, target);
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
        UseFallback("Live flags");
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

    public void ApplyRegisterUpdate(byte opcode, byte expected, Func<byte, byte> update)
    {
        var operand = Immediate(opcode, expected);
        var carry = (State.Status & Carry) != 0;
        switch (opcode)
        {
            case 0x69:
                if (!carry)
                {
                    operand = unchecked((byte)(update(Accumulator) - Accumulator));
                }
                else
                {
                    UseFallback("Live carry");
                }
                AddWithCarry(operand);
                break;
            case 0xE9:
                if (carry)
                {
                    operand = unchecked((byte)(Accumulator - update(Accumulator)));
                }
                else
                {
                    UseFallback("Live borrow");
                }
                SubtractWithCarry(operand);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(opcode));
        }
    }

    public void AddDisplacement(byte coordinate, Func<byte, int, byte> propose)
    {
        if ((State.Status & Carry) != 0)
        {
            UseFallback("Live carry");
            AddWithCarry(coordinate);
            return;
        }
        var result = propose(coordinate, unchecked((sbyte)Accumulator));
        var displacement = unchecked((byte)(result - coordinate));
        SetFlag(Carry, coordinate + displacement > 255);
        SetFlag(Overflow, (~(coordinate ^ displacement) & (coordinate ^ result) & 0x80) != 0);
        LoadAccumulator(result);
    }

    public void Advance(byte step, Func<byte, byte, byte> advance)
    {
        if ((State.Status & Carry) != 0)
        {
            UseFallback("Live carry");
            AddWithCarry(step);
            return;
        }
        var result = advance(Accumulator, step);
        SetFlag(Carry, Accumulator + step > 255);
        SetFlag(Overflow, (~(Accumulator ^ step) & (Accumulator ^ result) & 0x80) != 0);
        LoadAccumulator(result);
    }
}
