namespace NesRecompiler.Runtime;

public sealed partial class RecompiledMachine
{
    public void RunIndexedTransition(IRecompiledProgram program, ushort pc, int offset, ushort field,
        ushort table, Func<byte, ReadOnlySpan<byte>, byte> next, string rule)
    {
        if (!CanContinue(program) || console is not DendyConsole system ||
            ProgramCounter != pc || ProgramOffset(0) != offset)
        {
            ReportTimedEntry(program, offset, rule);
            LoadAccumulator(ReadOperand(AbsoluteX(0xBD, field)));
            return;
        }

        bool Ready()
        {
            if (!ContinueRule(program, pc, offset, rule))
            {
                return false;
            }
            if (ProgramOffset(0) == offset + ProgramCounter - pc)
            {
                return true;
            }
            RuleCompleted?.Invoke(new RuleVisit(pc, offset, rule, "Changed mapping"));
            return false;
        }

        LoadAccumulator(ReadOperand(AbsoluteX(0xBD, field)));
        if (!Ready())
        {
            return;
        }
        TransferAccumulatorToY();
        if (!Ready())
        {
            return;
        }
        var address = AbsoluteY(0xB9, table);
        var values = system.TransitionTable(table).Span;
        var source = values[State.Y];
        var result = next(State.Y, values);
        var actual = ReadOperand(address);
        if (source != actual)
        {
            result = actual;
        }
        LoadAccumulator(result);
        if (!Ready())
        {
            return;
        }
        Store(AbsoluteX(0x9D, field, alwaysRead: true), Accumulator);
        CompleteRule(pc, offset, rule);
    }
}
