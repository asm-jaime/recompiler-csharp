namespace NesRecompiler.Runtime;

public sealed partial class RecompiledMachine
{
    public void RunInputChoice(IRecompiledProgram program, ushort pc, int offset, ushort buttons, ushort firstMask,
        ushort secondMask, ushort first, ushort second, ushort latch, ushort action, byte actionMask,
        Func<byte, byte, byte, bool, bool, (bool First, bool Second, bool? Action)> select, string rule)
    {
        if (!CanContinue(program) || ProgramCounter != pc || ProgramOffset(0) != offset)
        {
            return;
        }
        bool Ready() => ContinueRule(program, pc, offset, rule);

        LoadAccumulatorAbsolute(second);
        if (!Ready())
        {
            return;
        }
        var ram = InternalRamFrom(0);
        var previousSecond = Accumulator != 0;
        var choice = select(ram[buttons], ram[firstMask], ram[secondMask], previousSecond, ram[latch] != 0);
        var skipFirst = previousSecond && !choice.First;
        Branch(0xD0, 16, skipFirst);
        if (!Ready() || (!skipFirst && !TestDirection(firstMask, choice.First)))
        {
            return;
        }
        if (!StoreDirection(first, choice.First, 42) ||
            (!choice.First && !TestDirection(secondMask, choice.Second)) ||
            !StoreDirection(second, !choice.First && choice.Second, 47))
        {
            return;
        }
        LoadAccumulatorAbsolute(buttons);
        if (!Ready())
        {
            return;
        }
        And(Immediate(0x29, actionMask));
        if (!Ready())
        {
            return;
        }
        Branch(0xF0, 16, choice.Action is false);
        if (!Ready())
        {
            return;
        }
        if (choice.Action is not false)
        {
            LoadAccumulatorAbsolute(latch);
            if (!Ready())
            {
                return;
            }
            Branch(0xD0, 19, choice.Action is null);
            if (!Ready())
            {
                return;
            }
        }
        if (choice.Action is bool pressed)
        {
            LoadAccumulatorImmediate(pressed switch { true => 255, false => 0 });
            if (!Ready())
            {
                return;
            }
            var (initial, final) = pressed switch
            {
                true => (latch, action),
                false => (action, latch)
            };
            StoreAccumulatorAbsolute(initial);
            if (!Ready())
            {
                return;
            }
            StoreAccumulatorAbsolute(final);
            if (pressed)
            {
                if (!Ready())
                {
                    return;
                }
                JumpAbsolute((ushort)(pc + 78));
            }
        }
        CompleteRule(pc, offset, rule);
        if (CanContinue(program))
        {
            ReturnFromSubroutine();
        }

        bool TestDirection(ushort mask, bool requested)
        {
            LoadAccumulatorAbsolute(buttons);
            if (!Ready())
            {
                return false;
            }
            And(ReadOperand(Absolute(0x2D, mask)));
            if (!Ready())
            {
                return false;
            }
            Branch(0xF0, 8, !requested);
            return Ready();
        }

        bool StoreDirection(ushort field, bool requested, int target)
        {
            LoadAccumulatorImmediate(requested switch { true => 255, false => 0 });
            if (!Ready())
            {
                return false;
            }
            StoreAccumulatorAbsolute(field);
            if (!Ready())
            {
                return false;
            }
            if (requested)
            {
                JumpAbsolute((ushort)(pc + target));
                return Ready();
            }
            return true;
        }
    }
}
