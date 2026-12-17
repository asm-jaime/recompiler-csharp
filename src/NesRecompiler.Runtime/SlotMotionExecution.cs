namespace NesRecompiler.Runtime;

public readonly record struct SlotMotionLayout(ushort Counter, ushort Position, ushort Age, ushort State,
    ushort Table, byte Interval, byte Stride, byte End, byte Rise, byte Duration, byte Free);

public sealed partial class RecompiledMachine
{
    public void RunSlotMotion(IRecompiledProgram program, ushort pc, int offset, SlotMotionLayout layout,
        Func<byte, Span<(byte Y, byte Age, byte? State)>, ReadOnlySpan<byte>, (byte Counter, bool Moved)> advance,
        string rule)
    {
        if (!CanContinue(program) || ProgramCounter != pc || ProgramOffset(0) != offset ||
            console is not DendyConsole system)
        {
            return;
        }
        bool Ready() => ContinueRule(program, pc, offset, rule);

        var ram = InternalRamFrom(0);
        Span<(byte Y, byte Age, byte? State)> slots =
            stackalloc (byte, byte, byte?)[layout.End / layout.Stride - 1];
        for (var index = 0; index < slots.Length; index++)
        {
            var slot = (index + 1) * layout.Stride;
            slots[index] = (ram[layout.Position + slot], ram[layout.Age + slot], ram[layout.State + slot]);
        }
        var result = advance(ram[layout.Counter], slots, system.TransitionTable(layout.Table).Span);
        var address = Absolute(0xEE, layout.Counter);
        if (result.Moved)
        {
            ModifyMemory(address, Increment);
        }
        else
        {
            ModifyMemory(address, _ => ApplyUpdate(result.Counter));
        }
        if (!Ready())
        {
            return;
        }
        LoadAccumulatorAbsolute(layout.Counter);
        if (!Ready())
        {
            return;
        }
        CompareAccumulator(Immediate(0xC9, layout.Interval));
        if (!Ready())
        {
            return;
        }
        Branch(0x90, 47, !result.Moved);
        if (result.Moved)
        {
            if (!Ready())
            {
                return;
            }
            LoadAccumulatorImmediate(0, result.Counter);
            if (!Ready())
            {
                return;
            }
            StoreAccumulatorAbsolute(layout.Counter);
            if (!Ready())
            {
                return;
            }
            LoadXImmediate(layout.Stride);
            foreach (var slot in slots)
            {
                if (!Ready() || !Move(slot))
                {
                    return;
                }
                if (!AdvanceMovementIndex(program, layout.Stride, layout.End, 0xD8))
                {
                    Ready();
                    return;
                }
            }
        }
        CompleteRule(pc, offset, rule);
        if (CanContinue(program))
        {
            ReturnFromSubroutine();
        }

        bool Move((byte Y, byte Age, byte? State) slot)
        {
            LoadAccumulator(ReadOperand(AbsoluteX(0xBD, layout.Position)));
            if (!Ready())
            {
                return false;
            }
            SetCarry();
            if (!Ready())
            {
                return false;
            }
            SubtractWithCarry(Immediate(0xE9, layout.Rise));
            if (!Ready())
            {
                return false;
            }
            ClearCarry();
            if (!Ready())
            {
                return false;
            }
            LoadY(ReadOperand(AbsoluteX(0xBC, layout.Age)));
            if (!Ready())
            {
                return false;
            }
            ReadOperand(AbsoluteY(0x79, layout.Table));
            AddWithCarry(unchecked((byte)(slot.Y - Accumulator)));
            if (!Ready())
            {
                return false;
            }
            Store(AbsoluteX(0x9D, layout.Position, alwaysRead: true), Accumulator);
            if (!Ready())
            {
                return false;
            }
            ModifyMemory(AbsoluteX(0xFE, layout.Age, alwaysRead: true), _ => ApplyUpdate(slot.Age));
            if (!Ready())
            {
                return false;
            }
            LoadAccumulator(ReadOperand(AbsoluteX(0xBD, layout.Age)));
            if (!Ready())
            {
                return false;
            }
            CompareAccumulator(Immediate(0xC9, layout.Duration));
            if (!Ready())
            {
                return false;
            }
            Branch(0xD0, 5, slot.State is null);
            if (slot.State is byte state)
            {
                if (!Ready())
                {
                    return false;
                }
                LoadAccumulatorImmediate(layout.Free, state);
                if (!Ready())
                {
                    return false;
                }
                Store(AbsoluteX(0x9D, layout.State, alwaysRead: true), Accumulator);
            }
            return true;
        }
    }
}
