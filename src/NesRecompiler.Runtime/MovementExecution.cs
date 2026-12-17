namespace NesRecompiler.Runtime;

public sealed partial class RecompiledMachine
{
    private bool ReadMovement(IRecompiledProgram program, ushort pc, int offset, ushort request, ushort position,
        byte limit, byte skip, string rule)
    {
        if (!CanContinue(program) || ProgramCounter != pc || ProgramOffset(0) != offset)
        {
            return false;
        }
        LoadAccumulatorAbsolute(request);
        if (!ContinueRule(program, pc, offset, rule))
        {
            return false;
        }
        BranchIfEqual(skip);
        if (Zero)
        {
            RuleCompleted?.Invoke(new RuleVisit(pc, offset, rule, "Inactive input"));
            if (CanContinue(program))
            {
                ReturnFromSubroutine();
            }
            return false;
        }
        if (!ContinueRule(program, pc, offset, rule))
        {
            return false;
        }
        LoadAccumulatorAbsolute(position);
        if (!ContinueRule(program, pc, offset, rule))
        {
            return false;
        }
        CompareAccumulator(Immediate(0xC9, limit));
        return ContinueRule(program, pc, offset, rule);
    }

    public void RunBoundaryStep(IRecompiledProgram program, ushort pc, int offset, ushort request, ushort position,
        byte limit, bool increasing, ushort? edgeField, Func<byte, byte, (byte? Position, byte Offset)> move, string rule)
    {
        var (skip, distance) = edgeField switch
        {
            null => (10, 3),
            _ => (16, 6)
        };
        if (!ReadMovement(program, pc, offset, request, position, limit, (byte)skip, rule))
        {
            return;
        }
        var current = edgeField switch
        {
            ushort field => InternalRamFrom(field)[0],
            _ => (byte)0
        };
        var next = move(Accumulator, current);
        var (branch, step) = increasing switch
        {
            true => (0xB0, 0xEE),
            false => (0x90, 0xCE)
        };
        Branch((byte)branch, (byte)distance, next.Position is null);
        CompleteRule(pc, offset, rule);
        if (!CanContinue(program))
        {
            return;
        }
        if (next.Position is byte value)
        {
            ModifyMemory(Absolute((byte)step, position), _ => ApplyUpdate(value));
            if (edgeField.HasValue && CanContinue(program))
            {
                JumpAbsolute((ushort)(pc + 21));
            }
        }
        else if (edgeField is ushort destination)
        {
            ModifyMemory(Absolute((byte)step, destination), _ => ApplyUpdate(next.Offset));
        }
        if (CanContinue(program))
        {
            ReturnFromSubroutine();
        }
    }

    public void RunMovement(IRecompiledProgram program, ushort pc, int offset, ushort request, ushort position,
        byte limit, bool increasing, byte first, byte stride, byte end, Func<byte, Span<byte>, byte?> move, string rule)
    {
        if (!ReadMovement(program, pc, offset, request, position, limit, 27, rule))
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
                if (!AdvanceMovementIndex(program, stride, end, 0xF4))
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

    private bool AdvanceMovementIndex(IRecompiledProgram program, byte stride, byte end, byte displacement)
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
        BranchIfNotEqual(displacement);
        return true;
    }
}
