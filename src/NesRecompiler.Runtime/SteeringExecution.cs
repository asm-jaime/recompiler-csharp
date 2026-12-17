namespace NesRecompiler.Runtime;

public readonly record struct SteeringLayout(ushort Buttons, ushort Heading, byte Left, byte Right, byte Mask);

public sealed partial class RecompiledMachine
{
    public void RunSteering(IRecompiledProgram program, ushort pc, int offset, SteeringLayout layout,
        Func<byte, int> direction, Func<byte, int, (byte Intermediate, byte Heading)> turn,
        Func<byte, byte> wrap, string rule)
    {
        if (!CanContinue(program) || ProgramCounter != pc || ProgramOffset(0) != offset)
        {
            ReportTimedEntry(program, offset, rule);
            LoadAccumulator(ReadOperand(AbsoluteX(0xBD, layout.Buttons)));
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

        LoadAccumulator(ReadOperand(AbsoluteX(0xBD, layout.Buttons)));
        if (!Ready())
        {
            return;
        }
        var buttons = Accumulator;
        And(Immediate(0x29, layout.Left));
        if (!Ready())
        {
            return;
        }
        var change = direction(buttons);
        Branch(0xF0, 12, change >= 0);
        if (change >= 0)
        {
            if (!Ready())
            {
                return;
            }
            LoadAccumulator(ReadOperand(AbsoluteX(0xBD, layout.Buttons)));
            if (!Ready())
            {
                return;
            }
            And(Immediate(0x29, layout.Right));
            if (!Ready())
            {
                return;
            }
            change = direction(Accumulator);
            Branch(0xF0, 9, change == 0);
        }

        (byte Intermediate, byte Heading)? result = null;
        if (change != 0)
        {
            if (!Ready())
            {
                return;
            }
            LoadAccumulator(ReadOperand(AbsoluteX(0xBD, layout.Heading)));
            if (!Ready())
            {
                return;
            }
            if (change < 0)
            {
                SetCarry();
            }
            else
            {
                ClearCarry();
            }
            if (!Ready())
            {
                return;
            }
            var next = turn(Accumulator, change);
            result = next;
            if (change < 0)
            {
                SubtractWithCarry(Immediate(0xE9, 1, unchecked((byte)(Accumulator - next.Intermediate))));
            }
            else
            {
                AddWithCarry(Immediate(0x69, 1, unchecked((byte)(next.Intermediate - Accumulator))));
            }
            if (!Ready())
            {
                return;
            }
            Store(AbsoluteX(0x9D, layout.Heading, alwaysRead: true), Accumulator);
            if (change < 0)
            {
                if (!Ready())
                {
                    return;
                }
                JumpAbsolute((ushort)(pc + 35));
            }
        }
        if (!Ready())
        {
            return;
        }
        LoadAccumulator(ReadOperand(AbsoluteX(0xBD, layout.Heading)));
        if (!Ready())
        {
            return;
        }
        var heading = result switch
        {
            null => turn(Accumulator, 0).Heading,
            { } saved when saved.Intermediate == Accumulator => saved.Heading,
            _ => wrap(Accumulator)
        };
        Immediate(0x29, layout.Mask);
        LoadAccumulator(heading);
        if (!Ready())
        {
            return;
        }
        Store(AbsoluteX(0x9D, layout.Heading, alwaysRead: true), Accumulator);
        CompleteRule(pc, offset, rule);
    }
}
