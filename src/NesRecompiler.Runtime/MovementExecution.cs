namespace NesRecompiler.Runtime;

public sealed partial class RecompiledMachine
{
    public void RunMovement(IRecompiledProgram program, ushort pc, int offset, ushort request, ushort position,
        byte limit, bool increasing, byte first, byte stride, byte end, Func<byte, Span<byte>, byte?> move, string rule)
    {
        if (!CanContinue(program) || ProgramCounter != pc || ProgramOffset(0) != offset)
        {
            return;
        }
        LoadAccumulatorAbsolute(request);
        if (!ContinueRule(program, pc, offset, rule))
        {
            return;
        }
        BranchIfEqual(27);
        if (Zero)
        {
            RuleCompleted?.Invoke(new RuleVisit(pc, offset, rule, "Inactive input"));
            if (CanContinue(program))
            {
                ReturnFromSubroutine();
            }
            return;
        }
        if (!ContinueRule(program, pc, offset, rule))
        {
            return;
        }
        LoadAccumulatorAbsolute(position);
        if (!ContinueRule(program, pc, offset, rule))
        {
            return;
        }
        CompareAccumulator(Immediate(0xC9, limit));
        if (!ContinueRule(program, pc, offset, rule))
        {
            return;
        }
        var ram = InternalRamFrom(position);
        Span<byte> objects = stackalloc byte[(end - first) / stride];
        for (var index = 0; index < objects.Length; index++)
        {
            objects[index] = ram[first + index * stride];
        }
        var next = move(Accumulator, objects);
        var (branch, step, shift) = increasing switch
        {
            true => (0xB0, 0xEE, 0xDE),
            false => (0x90, 0xCE, 0xFE)
        };
        Branch((byte)branch, 6, next is null);
        CompleteRule(pc, offset, rule);
        if (!CanContinue(program))
        {
            return;
        }
        if (next is byte value)
        {
            ModifyMemory(Absolute((byte)step, position), _ => ApplyUpdate(value));
            if (CanContinue(program))
            {
                JumpAbsolute((ushort)(pc + 32));
            }
        }
        else
        {
            LoadXImmediate(first);
            foreach (var shifted in objects)
            {
                if (!CanContinue(program))
                {
                    return;
                }
                ModifyMemory(AbsoluteX((byte)shift, position, alwaysRead: true), _ => ApplyUpdate(shifted));
                if (!AdvanceMovementIndex(program, stride, end))
                {
                    return;
                }
            }
        }
        if (CanContinue(program))
        {
            ReturnFromSubroutine();
        }
    }

    private bool AdvanceMovementIndex(IRecompiledProgram program, byte stride, byte end)
    {
        if (!CanContinue(program))
        {
            return false;
        }
        TransferXToAccumulator();
        if (!CanContinue(program))
        {
            return false;
        }
        ClearCarry();
        if (!CanContinue(program))
        {
            return false;
        }
        AddWithCarry(Immediate(0x69, stride));
        if (!CanContinue(program))
        {
            return false;
        }
        TransferAccumulatorToX();
        if (!CanContinue(program))
        {
            return false;
        }
        CompareX(Immediate(0xE0, end));
        if (!CanContinue(program))
        {
            return false;
        }
        BranchIfNotEqual(0xF4);
        return true;
    }
}
