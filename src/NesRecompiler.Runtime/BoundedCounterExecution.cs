namespace NesRecompiler.Runtime;

public sealed partial class RecompiledMachine
{
    public void RunBoundedCounter(IRecompiledProgram program, ushort pc, int offset, ushort field, byte limit,
        Func<byte, byte, byte?> increment, string rule)
    {
        if (!CanContinue(program) || ProgramCounter != pc || ProgramOffset(0) != offset)
        {
            ReportTimedEntry(program, offset, rule);
            LoadAccumulatorAbsolute(field);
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

        LoadAccumulatorAbsolute(field);
        if (!Ready())
        {
            return;
        }
        CompareAccumulator(Immediate(0xC9, limit));
        if (!Ready())
        {
            return;
        }
        var next = increment(Accumulator, limit);
        Branch(0xB0, 6, next is null);
        if (next is { } value)
        {
            if (!Ready())
            {
                return;
            }
            ClearCarry();
            if (!Ready())
            {
                return;
            }
            AddWithCarry(Immediate(0x69, 1, unchecked((byte)(value - Accumulator))));
            if (!Ready())
            {
                return;
            }
            StoreAccumulatorAbsolute(field);
        }
        CompleteRule(pc, offset, rule);
    }
}
