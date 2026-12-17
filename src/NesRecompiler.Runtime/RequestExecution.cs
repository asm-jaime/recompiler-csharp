namespace NesRecompiler.Runtime;

public sealed partial class RecompiledMachine
{
    public void RunRequest(IRecompiledProgram program, ushort pc, int offset, byte inputField, byte originalMask,
        byte positionField, byte comparisonOpcode, byte boundaryOperand, byte originalValue, byte destination,
        byte mask, Func<byte, byte, byte, byte?> choose, string rule)
    {
        if (ReadRequestInput(program, pc, offset, rule, inputField, originalMask, mask, 10) is not byte buttons)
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
        if (request is byte value)
        {
            CommitRequest(program, originalValue, value, destination);
        }
    }

    public void RunBypassRequest(IRecompiledProgram program, ushort pc, int offset, byte inputField,
        byte originalMask, byte currentField, byte originalBypass, byte positionField, byte originalBoundary,
        byte skip, byte originalValue, byte destination, byte mask, byte bypass, byte boundary,
        Func<byte, byte, byte?, byte?> choose, string rule)
    {
        if (ReadRequestInput(program, pc, offset, rule, inputField, originalMask, mask, (byte)(skip + 12)) is not byte buttons)
        {
            return;
        }
        var current = ReadOperand(ZeroPage(0xA5, currentField));
        LoadAccumulator(current);
        if (!ContinueRule(program, pc, offset, rule))
        {
            return;
        }
        CompareAccumulator(Immediate(0xC9, originalBypass, bypass));
        if (!ContinueRule(program, pc, offset, rule))
        {
            return;
        }
        var bypassed = Zero;
        byte? request = null;
        if (bypassed)
        {
            request = choose(buttons, current, null);
        }
        Branch(0xF0, 6, request.HasValue);
        if (!request.HasValue)
        {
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
            CompareAccumulator(Immediate(0xC9, originalBoundary, boundary));
            if (!ContinueRule(program, pc, offset, rule))
            {
                return;
            }
            if (!bypassed)
            {
                request = choose(buttons, current, position);
            }
            Branch(0xF0, skip, request is null);
        }
        CompleteRule(pc, offset, rule);
        if (request is not byte value)
        {
            return;
        }
        if (skip == 6 && CanContinue(program))
        {
            LoadAccumulator(ReadOperand(ZeroPage(0xA5, currentField)));
        }
        CommitRequest(program, originalValue, value, destination);
    }

    private byte? ReadRequestInput(IRecompiledProgram program, ushort pc, int offset, string rule,
        byte inputField, byte originalMask, byte mask, byte skip)
    {
        if (!CanContinue(program))
        {
            ReportTimedEntry(program, offset, rule);
            LoadAccumulator(ReadOperand(ZeroPage(0xA5, inputField)));
            return null;
        }
        var buttons = ReadOperand(ZeroPage(0xA5, inputField));
        LoadAccumulator(buttons);
        if (!ContinueRule(program, pc, offset, rule))
        {
            return null;
        }
        And(Immediate(0x29, originalMask, mask));
        if (!ContinueRule(program, pc, offset, rule))
        {
            return null;
        }
        var inactive = Zero;
        Branch(0xF0, skip, inactive);
        if (inactive)
        {
            RuleCompleted?.Invoke(new RuleVisit(pc, offset, rule, "Inactive input"));
            return null;
        }
        if (!ContinueRule(program, pc, offset, rule))
        {
            return null;
        }
        return buttons;
    }

    private void CommitRequest(IRecompiledProgram program, byte originalValue, byte value, byte destination)
    {
        if (CanContinue(program))
        {
            LoadAccumulatorImmediate(originalValue, value);
            if (CanContinue(program))
            {
                StoreAccumulatorZeroPage(destination);
            }
        }
    }
}
