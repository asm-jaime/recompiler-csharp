namespace NesRecompiler.Runtime;

public sealed partial class RecompiledMachine
{
    public void RunArithmetic(IRecompiledProgram program, ushort pc, int offset, ushort left, ushort right,
        ushort destination, bool subtract, Func<byte, byte, int> calculate, string rule)
    {
        if (!CanContinue(program))
        {
            ReportTimedEntry(program, offset, rule);
            LoadAccumulatorAbsolute(left);
            return;
        }
        LoadAccumulatorAbsolute(left);
        if (CanContinue(program))
        {
            if (subtract)
            {
                SetCarry();
            }
            else
            {
                ClearCarry();
            }
        }
        if (!CanContinue(program))
        {
            var reason = console switch
            {
                _ when InterruptPending => "Interrupt",
                DendyConsole { HasInstructionHooks: true } => "Instruction hook",
                _ => "Frame boundary"
            };
            RuleCompleted?.Invoke(new RuleVisit(pc, offset, rule, reason));
            return;
        }
        if (subtract)
        {
            var value = ReadOperand(Absolute(0xED, right));
            ApplySum(unchecked((byte)~value), calculate(Accumulator, value) + 256);
        }
        else
        {
            var value = ReadOperand(Absolute(0x6D, right));
            ApplySum(value, calculate(Accumulator, value));
        }
        CompleteRule(pc, offset, rule);
        if (CanContinue(program))
        {
            StoreAccumulatorAbsolute(destination);
        }
    }
}
