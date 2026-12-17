namespace NesRecompiler.Runtime;

public sealed partial class RecompiledMachine
{
    public void RunContact(IRecompiledProgram program, ushort pc, int offset, ushort x, ushort y,
        ushort otherX, ushort otherY, ushort limitX, ushort limitY, ushort result, byte hit,
        Func<byte, byte, byte, byte, byte, byte, (bool WithinX, bool Hit)> test, string rule)
    {
        if (!CanContinue(program) || ProgramCounter != pc || ProgramOffset(0) != offset)
        {
            return;
        }
        bool Ready() => ContinueRule(program, pc, offset, rule);

        LoadAccumulatorImmediate(0);
        if (!Ready())
        {
            return;
        }
        StoreAccumulatorAbsolute(result);
        if (!Ready())
        {
            return;
        }
        var ram = InternalRamFrom(0);
        var contact = test(ram[x], ram[y], ram[otherX], ram[otherY], ram[limitX], ram[limitY]);
        if (!CheckAxis(x, otherX, limitX, 32, contact.WithinX))
        {
            return;
        }
        if (contact.WithinX)
        {
            if (!Ready() || !CheckAxis(y, otherY, limitY, 5, contact.Hit))
            {
                return;
            }
            if (contact.Hit)
            {
                if (!Ready())
                {
                    return;
                }
                LoadAccumulatorImmediate(hit);
                if (!Ready())
                {
                    return;
                }
                StoreAccumulatorAbsolute(result);
            }
        }
        CompleteRule(pc, offset, rule);
        if (CanContinue(program))
        {
            ReturnFromSubroutine();
        }

        bool CheckAxis(ushort first, ushort second, ushort limit, byte skip, bool within)
        {
            LoadAccumulatorAbsolute(first);
            if (!Ready())
            {
                return false;
            }
            CompareAccumulator(ReadOperand(Absolute(0xCD, second)));
            if (!Ready())
            {
                return false;
            }
            var reverse = (State.Status & Carry) == 0;
            BranchIfCarryClear(7);
            if (!Ready())
            {
                return false;
            }
            if (reverse)
            {
                LoadAccumulatorAbsolute(second);
                if (!Ready())
                {
                    return false;
                }
                second = first;
            }
            SetCarry();
            if (!Ready())
            {
                return false;
            }
            SubtractWithCarry(ReadOperand(Absolute(0xED, second)));
            if (!Ready())
            {
                return false;
            }
            if (!reverse)
            {
                JumpAbsolute((ushort)(ProgramCounter + 10));
                if (!Ready())
                {
                    return false;
                }
            }
            CompareAccumulator(ReadOperand(Absolute(0xCD, limit)));
            if (!Ready())
            {
                return false;
            }
            Branch(0xB0, skip, !within);
            return true;
        }
    }
}
