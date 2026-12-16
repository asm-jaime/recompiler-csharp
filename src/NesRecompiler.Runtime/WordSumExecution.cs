namespace NesRecompiler.Runtime;

public sealed partial class RecompiledMachine
{
    public void RunWordSum(IRecompiledProgram program, ushort pc, int offset, byte field, byte increment,
        Func<ushort, ushort, int> add, string rule)
    {
        if (!CanContinue(program))
        {
            ReportTimedEntry(program, offset, rule);
            LoadAccumulator(ReadOperand(ZeroPage(0xA5, field)));
            return;
        }

        LoadAccumulator(ReadOperand(ZeroPage(0xA5, field)));
        if (!ContinueRule(program, pc, offset, rule))
        {
            return;
        }
        ClearCarry();
        if (!ContinueRule(program, pc, offset, rule))
        {
            return;
        }
        var lowAmount = ReadOperand(ZeroPage(0x65, increment));
        var highField = (byte)(field + 1);
        var highIncrement = (byte)(increment + 1);
        var value = (ushort)(Accumulator | (PeekZeroPage(highField) << 8));
        var amount = (ushort)(lowAmount | (PeekZeroPage(highIncrement) << 8));
        var result = add(value, amount);
        ApplySum(lowAmount, (result & 255) | ((Accumulator + lowAmount) & 256));
        if (!ContinueRule(program, pc, offset, rule))
        {
            return;
        }
        StoreAccumulatorZeroPage(field);
        if (!ContinueRule(program, pc, offset, rule))
        {
            return;
        }
        LoadAccumulator(ReadOperand(ZeroPage(0xA5, highField)));
        if (!ContinueRule(program, pc, offset, rule))
        {
            return;
        }
        var highAmount = ReadOperand(ZeroPage(0x65, highIncrement));
        if (Accumulator == (value >> 8) && highAmount == (amount >> 8))
        {
            ApplySum(highAmount, result >> 8);
        }
        else
        {
            AddWithCarry(highAmount);
            UseFallback("Changed high byte");
        }
        CompleteRule(pc, offset, rule);
        if (CanContinue(program))
        {
            StoreAccumulatorZeroPage(highField);
        }
    }
}
