namespace NesRecompiler.Runtime;

public readonly record struct SlotActionLayout(ushort Request, ushort State, ushort X, ushort Y, ushort Reset,
    byte Stride, byte Free, byte Active, byte Right, byte Up);

public sealed partial class RecompiledMachine
{
    public void RunSlotAction(IRecompiledProgram program, ushort pc, int offset, SlotActionLayout layout,
        Func<bool, byte, byte, byte, byte, (bool Second, byte State, byte X, byte Y)?> start, string rule)
    {
        if (!CanContinue(program) || ProgramCounter != pc || ProgramOffset(0) != offset)
        {
            return;
        }
        bool Ready() => ContinueRule(program, pc, offset, rule);

        LoadAccumulatorAbsolute(layout.Request);
        if (!Ready())
        {
            return;
        }
        var requested = Accumulator != 0;
        var ram = InternalRamFrom(0);
        var first = (ushort)(layout.State + layout.Stride);
        var second = (ushort)(first + layout.Stride);
        var choice = start(requested, ram[first], ram[second], ram[layout.X], ram[layout.Y]);
        var idle = !requested && choice is null;
        Branch(0xF0, 64, idle);
        if (idle)
        {
            CompleteRule(pc, offset, rule);
            return;
        }
        if (!Ready() || !CheckSlot(first, 5, choice is not { Second: false }))
        {
            return;
        }
        if (choice is { Second: false })
        {
            LoadXImmediate(layout.Stride);
            if (!Ready())
            {
                return;
            }
            JumpAbsolute((ushort)(pc + 26));
        }
        else
        {
            if (!CheckSlot(second, 45, choice is null))
            {
                return;
            }
            if (choice is null)
            {
                CompleteRule(pc, offset, rule);
                return;
            }
            LoadXImmediate((byte)(layout.Stride * 2));
        }
        if (!Ready())
        {
            return;
        }
        var result = choice.Value;
        LoadAccumulatorImmediate(layout.Active, result.State);
        if (!StoreField(layout.State) || !Place(layout.X, result.X, true) || !Place(layout.Y, result.Y, false))
        {
            return;
        }
        LoadAccumulatorImmediate(0);
        if (!StoreField(layout.Reset))
        {
            return;
        }
        LoadAccumulatorImmediate(0);
        if (!Ready())
        {
            return;
        }
        StoreAccumulatorAbsolute(layout.Request);
        CompleteRule(pc, offset, rule);

        bool CheckSlot(ushort field, byte distance, bool skip)
        {
            LoadAccumulatorAbsolute(field);
            if (!Ready())
            {
                return false;
            }
            CompareAccumulator(Immediate(0xC9, layout.Free));
            if (!Ready())
            {
                return false;
            }
            Branch(0xD0, distance, skip);
            return Ready();
        }

        bool StoreField(ushort field)
        {
            if (!Ready())
            {
                return false;
            }
            Store(AbsoluteX(0x9D, field, alwaysRead: true), Accumulator);
            return Ready();
        }

        bool Place(ushort field, byte position, bool increasing)
        {
            LoadAccumulatorAbsolute(field);
            if (!Ready())
            {
                return false;
            }
            if (increasing)
            {
                ClearCarry();
                if (!Ready())
                {
                    return false;
                }
                AddWithCarry(Immediate(0x69, layout.Right, unchecked((byte)(position - Accumulator))));
            }
            else
            {
                SetCarry();
                if (!Ready())
                {
                    return false;
                }
                SubtractWithCarry(Immediate(0xE9, layout.Up, unchecked((byte)(Accumulator - position))));
            }
            return StoreField(field);
        }
    }
}
