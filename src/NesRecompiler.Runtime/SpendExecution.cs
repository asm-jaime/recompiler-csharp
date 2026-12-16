namespace NesRecompiler.Runtime;

public sealed partial class RecompiledMachine
{
    public void RunSpend(IRecompiledProgram program, ushort pc, int offset, byte field, byte previous, byte costField,
        Func<byte, byte, byte> remaining, string rule)
    {
        if (!CanContinue(program))
        {
            ReportTimedEntry(program, offset, rule);
            LoadAccumulator(ReadOperand(ZeroPage(0xA5, field)));
            return;
        }
        var value = ReadOperand(ZeroPage(0xA5, field));
        LoadAccumulator(value);
        if (!ContinueRule(program, pc, offset, rule))
        {
            return;
        }
        StoreAccumulatorZeroPage(previous);
        if (!ContinueRule(program, pc, offset, rule))
        {
            return;
        }
        SetCarry();
        if (!ContinueRule(program, pc, offset, rule))
        {
            return;
        }
        var cost = ReadOperand(ZeroPage(0xE5, costField));
        SubtractWithCarry(cost);
        if (!ContinueRule(program, pc, offset, rule))
        {
            return;
        }
        BranchIfCarrySet(2);
        if (ProgramCounter == pc + 9)
        {
            if (!ContinueRule(program, pc, offset, rule))
            {
                return;
            }
            Immediate(0xA9, 0);
        }
        LoadAccumulator(remaining(value, cost));
        CompleteRule(pc, offset, rule);
        if (CanContinue(program))
        {
            StoreAccumulatorZeroPage(field);
        }
    }
}
