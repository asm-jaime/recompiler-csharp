namespace NesRecompiler.Runtime;

public sealed partial class RecompiledMachine
{
    public void RunTransitions(IRecompiledProgram program, ushort pc, int offset, ushort table, byte counter,
        Func<byte, byte, ReadOnlyMemory<byte>, IEnumerable<byte>> steps, string rule)
    {
        if (!CanContinue(program) || console is not DendyConsole system)
        {
            ReportTimedEntry(program, offset, rule);
            TransferAccumulatorToX();
            return;
        }
        using var values = steps(Accumulator, PeekZeroPage(counter), system.TransitionTable(table)).GetEnumerator();
        while (CanContinue(program))
        {
            TransferAccumulatorToX();
            if (!CanContinue(program))
            {
                break;
            }
            ReadOperand(AbsoluteX(0xBD, table));
            if (!values.MoveNext())
            {
                throw new InvalidOperationException($"Missing transition in {rule}.");
            }
            LoadAccumulator(values.Current);
            if (!CanContinue(program))
            {
                break;
            }
            ModifyMemory(ZeroPage(0xC6, counter), Decrement);
            if (!CanContinue(program))
            {
                break;
            }
            BranchIfNotEqual(0xF8);
            if (ProgramCounter != pc)
            {
                CompleteRule(pc, offset, rule);
                return;
            }
        }
        var reason = InterruptPending switch
        {
            true => "Interrupt",
            false => "Frame boundary"
        };
        RuleCompleted?.Invoke(new RuleVisit(pc, offset, rule, reason));
    }
}
