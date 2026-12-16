namespace NesRecompiler.Runtime;

public sealed partial class RecompiledMachine
{
    public void RunCrossing(IRecompiledProgram program, ushort pc, int offset, byte previousField, byte currentField,
        byte originalLimit, byte skip, byte limit, Func<byte, byte, bool> fellBelow, string rule)
    {
        if (!CanContinue(program))
        {
            ReportTimedEntry(program, offset, rule);
            LoadAccumulator(ReadOperand(ZeroPage(0xA5, previousField)));
            return;
        }
        var previous = ReadOperand(ZeroPage(0xA5, previousField));
        LoadAccumulator(previous);
        if (!ContinueRule(program, pc, offset, rule))
        {
            return;
        }
        CompareAccumulator(Immediate(0xC9, originalLimit, limit));
        if (!ContinueRule(program, pc, offset, rule))
        {
            return;
        }
        BranchIfCarryClear((byte)(skip + 6));
        if (previous < limit)
        {
            RuleCompleted?.Invoke(new RuleVisit(pc, offset, rule, "Already below"));
            return;
        }
        if (!ContinueRule(program, pc, offset, rule))
        {
            return;
        }
        var current = ReadOperand(ZeroPage(0xA5, currentField));
        LoadAccumulator(current);
        if (!ContinueRule(program, pc, offset, rule))
        {
            return;
        }
        CompareAccumulator(Immediate(0xC9, originalLimit, limit));
        if (!ContinueRule(program, pc, offset, rule))
        {
            return;
        }
        Branch(0xB0, skip, !fellBelow(previous, current));
        CompleteRule(pc, offset, rule);
    }
}
