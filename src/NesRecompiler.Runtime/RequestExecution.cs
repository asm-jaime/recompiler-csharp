namespace NesRecompiler.Runtime;

public sealed partial class RecompiledMachine
{
    public void RunRequest(IRecompiledProgram program, ushort pc, int offset, byte inputField, byte originalMask,
        byte positionField, byte comparisonOpcode, byte boundaryOperand, byte originalValue, byte destination,
        byte mask, Func<byte, byte, byte, byte?> choose, string rule)
    {
        if (!CanContinue(program))
        {
            ReportTimedEntry(program, offset, rule);
            LoadAccumulator(ReadOperand(ZeroPage(0xA5, inputField)));
            return;
        }
        var buttons = ReadOperand(ZeroPage(0xA5, inputField));
        LoadAccumulator(buttons);
        if (!ContinueRule(program, pc, offset, rule))
        {
            return;
        }
        And(Immediate(0x29, originalMask, mask));
        if (!ContinueRule(program, pc, offset, rule))
        {
            return;
        }
        var inactive = Zero;
        Branch(0xF0, 10, inactive);
        if (inactive)
        {
            RuleCompleted?.Invoke(new RuleVisit(pc, offset, rule, "Inactive input"));
            return;
        }
        if (!ContinueRule(program, pc, offset, rule))
        {
            return;
        }
        var position = ReadOperand(ZeroPage(0xA5, positionField));
        LoadAccumulator(position);
        if (!ContinueRule(program, pc, offset, rule))
        {
            return;
        }
        var boundary = comparisonOpcode switch
        {
            0xC5 => ReadOperand(ZeroPage(0xC5, boundaryOperand)),
            0xC9 => Immediate(0xC9, boundaryOperand),
            _ => throw new ArgumentOutOfRangeException(nameof(comparisonOpcode))
        };
        CompareAccumulator(boundary);
        if (!ContinueRule(program, pc, offset, rule))
        {
            return;
        }
        var request = choose(buttons, position, boundary);
        Branch(0xF0, 4, request is null);
        CompleteRule(pc, offset, rule);
        if (request is byte value && CanContinue(program))
        {
            LoadAccumulatorImmediate(originalValue, value);
            if (CanContinue(program))
            {
                StoreAccumulatorZeroPage(destination);
            }
        }
    }
}
