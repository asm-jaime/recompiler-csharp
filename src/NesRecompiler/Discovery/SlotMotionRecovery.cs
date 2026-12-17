namespace NesRecompiler.Discovery;

internal sealed record SlotMotionRoutine(TraceSite Entry, TraceSite[] Body, TraceSite[] Callers,
    ushort Position, ushort Age, ushort State, ushort Table, byte Interval, byte Stride, byte End,
    byte Rise, byte Duration, byte Free);

internal sealed class SlotMotionRecovery
{
    public IEnumerable<SlotMotionRoutine> Discover(ExecutionMap map)
    {
        var calls = new MovementRecovery();
        foreach (var entry in map.Sites)
        {
            if (entry.Code.Opcode != 0xEE ||
                entry.Next is not { Code.Opcode: 0xAD } counter || counter.Code.Operand != entry.Code.Operand ||
                counter.Next is not { Code.Opcode: 0xC9, Code.Operand: > 0 } interval ||
                interval.Next is not { Code.Opcode: 0x90, Code.Operand: 47 } wait ||
                wait.At(wait.TakenPc) is not { Code.Opcode: 0x60 } exit ||
                wait.Next is not { Code.Opcode: 0xA9, Code.Operand: 0 } zero ||
                zero.Next is not { Code.Opcode: 0x8D } reset || reset.Code.Operand != entry.Code.Operand ||
                reset.Next is not { Code.Opcode: 0xA2, Code.Operand: > 0 } first ||
                first.Next is not { Code.Opcode: 0xBD } position ||
                position.Next is not { Code.Opcode: 0x38 } carry ||
                carry.Next is not { Code.Opcode: 0xE9 } rise ||
                rise.Next is not { Code.Opcode: 0x18 } clear ||
                clear.Next is not { Code.Opcode: 0xBC } age ||
                age.Next is not { Code.Opcode: 0x79, Code.Operand: >= 0x8000 } table ||
                table.Code.Operand / 8192 != (table.Code.Operand + 255) / 8192 ||
                table.Next is not { Code.Opcode: 0x9D } move || move.Code.Operand != position.Code.Operand ||
                move.Next is not { Code.Opcode: 0xFE } count || count.Code.Operand != age.Code.Operand ||
                count.Next is not { Code.Opcode: 0xBD } load || load.Code.Operand != age.Code.Operand ||
                load.Next is not { Code.Opcode: 0xC9, Code.Operand: > 0 } duration ||
                duration.Next is not { Code.Opcode: 0xD0, Code.Operand: 5 } keep ||
                keep.Next is not { Code.Opcode: 0xA9 } free ||
                free.Next is not { Code.Opcode: 0x9D } state ||
                state.Next is not { Code.Opcode: 0x8A } index || keep.At(keep.TakenPc) != index ||
                index.Next is not { Code.Opcode: 0x18 } prepare ||
                prepare.Next is not { Code.Opcode: 0x69 } stride || stride.Code.Operand != first.Code.Operand ||
                stride.Next is not { Code.Opcode: 0xAA } advance ||
                advance.Next is not { Code.Opcode: 0xE0 } end || end.Code.Operand <= stride.Code.Operand ||
                end.Code.Operand % stride.Code.Operand != 0 ||
                end.Next is not { Code.Opcode: 0xD0, Code.Operand: 0xD8 } repeat ||
                repeat.At(repeat.TakenPc) != position || repeat.Next != exit || entry.Pc / 8192 != exit.Pc / 8192)
            {
                continue;
            }
            var callers = calls.Callers(entry);
            var fields = new HashSet<int> { entry.Code.Operand };
            for (var slot = (int)first.Code.Operand; slot < end.Code.Operand; slot += stride.Code.Operand)
            {
                fields.Add(position.Code.Operand + slot);
                fields.Add(age.Code.Operand + slot);
                fields.Add(state.Code.Operand + slot);
            }
            if (callers.Length == 0 || fields.Count != 1 + 3 * (end.Code.Operand / stride.Code.Operand - 1) ||
                fields.Any(field => field is >= 2048 or (>= 256 and < 512)))
            {
                continue;
            }
            TraceSite[] body = [entry, counter, interval, wait, zero, reset, first, position, carry, rise,
                clear, age, table, move, count, load, duration, keep, free, state, index, prepare, stride,
                advance, end, repeat, exit];
            if (body.All(site => site.DeviceAccesses == 0 && map.Visited[site.Code].Count == 1 &&
                site.Code.ProgramOffset == entry.Code.ProgramOffset + site.Pc - entry.Pc &&
                (site.Code.OperandOffset is null || site.Code.OperandOffset == site.Code.ProgramOffset + 1) &&
                (site.Code.HighOffset is null || site.Code.HighOffset == site.Code.ProgramOffset + 2)))
            {
                yield return new SlotMotionRoutine(entry, body, callers, position.Code.Operand, age.Code.Operand,
                    state.Code.Operand, table.Code.Operand, (byte)interval.Code.Operand, (byte)stride.Code.Operand,
                    (byte)end.Code.Operand, (byte)rise.Code.Operand, (byte)duration.Code.Operand, (byte)free.Code.Operand);
            }
        }
    }
}
