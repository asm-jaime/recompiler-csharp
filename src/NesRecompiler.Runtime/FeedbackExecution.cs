namespace NesRecompiler.Runtime;

public sealed partial class RecompiledMachine
{
    internal IRecompiledProgram? FrameProgram { get; set; }
    internal int RunningFrame { get; set; }

    private bool CanContinue(IRecompiledProgram program) =>
        ReferenceEquals(FrameProgram, program) && !InterruptPending &&
        console is DendyConsole system && system.Frame == RunningFrame && !system.HasInstructionHooks;

    private bool ContinueRule(IRecompiledProgram program, ushort pc, int offset, string rule)
    {
        if (CanContinue(program))
        {
            return true;
        }
        var reason = console switch
        {
            _ when InterruptPending => "Interrupt",
            DendyConsole { HasInstructionHooks: true } => "Instruction hook",
            _ => "Frame boundary"
        };
        RuleCompleted?.Invoke(new RuleVisit(pc, offset, rule, reason));
        return false;
    }

    public void ReportTimedEntry(IRecompiledProgram program, int offset, string rule)
    {
        var reason = console switch
        {
            DendyConsole { HasInstructionHooks: true } => "Instruction hook",
            _ when !ReferenceEquals(FrameProgram, program) => "Single step",
            _ => "Unlinked entry"
        };
        RuleCompleted?.Invoke(new RuleVisit(ProgramCounter, offset, rule, reason));
    }

    public void RunFeedback(IRecompiledProgram program, ushort pc, int offset, byte field, byte mask,
        Func<byte, byte> advance, string rule)
    {
        if (!CanContinue(program) || ProgramCounter != pc || ProgramOffset(0) != offset)
        {
            return;
        }

        var input = ReadOperand(ZeroPage(0xA5, field));
        LoadAccumulator(input);
        if (CanContinue(program))
        {
            ModifyAccumulator(0x0A, ShiftLeft);
        }
        if (CanContinue(program))
        {
            BranchIfCarryClear(2);
        }
        if (CanContinue(program) && ProgramCounter == pc + 5)
        {
            Immediate(0x49, mask);
        }
        if (ProgramCounter != pc + 7)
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

        LoadAccumulator(advance(input));
        CompleteRule(pc, offset, rule);
        if (CanContinue(program))
        {
            StoreAccumulatorZeroPage(field);
        }
        if (CanContinue(program))
        {
            ReturnFromSubroutine();
        }
    }
}
