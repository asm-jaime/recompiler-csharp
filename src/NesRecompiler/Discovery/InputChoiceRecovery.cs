namespace NesRecompiler.Discovery;

internal sealed record InputChoiceRoutine(TraceSite Entry, ushort Buttons, ushort FirstMask, ushort SecondMask,
    ushort First, ushort Second, ushort Latch, ushort Action, byte ActionMask, TraceSite[] Body, TraceSite[] Callers);

internal sealed class InputChoiceRecovery
{
    public IEnumerable<InputChoiceRoutine> Discover(ExecutionMap map)
    {
        var calls = new MovementRecovery();
        foreach (var entry in map.Sites)
        {
            if (entry.Code.Opcode != 0xAD ||
                entry.Next is not { Code.Opcode: 0xD0, Code.Operand: 16 } previous ||
                previous.Next is not { Code.Opcode: 0xAD } buttons ||
                buttons.Next is not { Code.Opcode: 0x2D } firstMask ||
                firstMask.Next is not { Code.Opcode: 0xF0, Code.Operand: 8 } firstTest ||
                firstTest.Next is not { Code.Opcode: 0xA9, Code.Operand: 255 } firstOn ||
                firstOn.Next is not { Code.Opcode: 0x8D } first ||
                first.Next is not { Code.Opcode: 0x4C } skipSecond ||
                firstTest.At(firstTest.TakenPc) is not { Code.Opcode: 0xA9, Code.Operand: 0 } firstOff ||
                previous.At(previous.TakenPc) != firstOff ||
                firstOff.Next is not { Code.Opcode: 0x8D } clearFirst || clearFirst.Code.Operand != first.Code.Operand ||
                clearFirst.Next is not { Code.Opcode: 0xAD } reload || reload.Code.Operand != buttons.Code.Operand ||
                reload.Next is not { Code.Opcode: 0x2D } secondMask ||
                secondMask.Next is not { Code.Opcode: 0xF0, Code.Operand: 8 } secondTest ||
                secondTest.Next is not { Code.Opcode: 0xA9, Code.Operand: 255 } secondOn ||
                secondOn.Next is not { Code.Opcode: 0x8D } second || second.Code.Operand != entry.Code.Operand ||
                second.Next is not { Code.Opcode: 0x4C } skipClear ||
                secondTest.At(secondTest.TakenPc) is not { Code.Opcode: 0xA9, Code.Operand: 0 } secondOff ||
                skipSecond.At(skipSecond.Code.Operand) != secondOff ||
                secondOff.Next is not { Code.Opcode: 0x8D } clearSecond || clearSecond.Code.Operand != entry.Code.Operand ||
                clearSecond.Next is not { Code.Opcode: 0xAD } readAction || readAction.Code.Operand != buttons.Code.Operand ||
                skipClear.At(skipClear.Code.Operand) != readAction ||
                readAction.Next is not { Code.Opcode: 0x29, Code.Operand: > 0 } actionMask ||
                actionMask.Next is not { Code.Opcode: 0xF0, Code.Operand: 16 } pressed ||
                pressed.Next is not { Code.Opcode: 0xAD } latch ||
                latch.Next is not { Code.Opcode: 0xD0, Code.Operand: 19 } held ||
                held.Next is not { Code.Opcode: 0xA9, Code.Operand: 255 } actionOn ||
                actionOn.Next is not { Code.Opcode: 0x8D } setLatch || setLatch.Code.Operand != latch.Code.Operand ||
                setLatch.Next is not { Code.Opcode: 0x8D } action ||
                action.Next is not { Code.Opcode: 0x4C } finish ||
                pressed.At(pressed.TakenPc) is not { Code.Opcode: 0xA9, Code.Operand: 0 } actionOff ||
                actionOff.Next is not { Code.Opcode: 0x8D } clearAction || clearAction.Code.Operand != action.Code.Operand ||
                clearAction.Next is not { Code.Opcode: 0x8D } clearLatch || clearLatch.Code.Operand != latch.Code.Operand ||
                clearLatch.Next is not { Code.Opcode: 0x60 } exit ||
                held.At(held.TakenPc) != exit || finish.At(finish.Code.Operand) != exit ||
                entry.Pc / 8192 != exit.Pc / 8192)
            {
                continue;
            }
            var callers = calls.Callers(entry);
            ushort[] fields = [buttons.Code.Operand, firstMask.Code.Operand, secondMask.Code.Operand,
                first.Code.Operand, second.Code.Operand, latch.Code.Operand, action.Code.Operand];
            if (callers.Length == 0 || fields.Any(field => field is >= 2048 or (>= 256 and < 512)) ||
                fields.Distinct().Count() != fields.Length)
            {
                continue;
            }
            TraceSite[] body = [entry, previous, buttons, firstMask, firstTest, firstOn, first, skipSecond,
                firstOff, clearFirst, reload, secondMask, secondTest, secondOn, second, skipClear, secondOff,
                clearSecond, readAction, actionMask, pressed, latch, held, actionOn, setLatch, action, finish,
                actionOff, clearAction, clearLatch, exit];
            if (body.All(site => site.DeviceAccesses == 0 && map.Visited[site.Code].Count == 1 &&
                site.Code.ProgramOffset == entry.Code.ProgramOffset + site.Pc - entry.Pc &&
                (site.Code.OperandOffset is null || site.Code.OperandOffset == site.Code.ProgramOffset + 1) &&
                (site.Code.HighOffset is null || site.Code.HighOffset == site.Code.ProgramOffset + 2)))
            {
                yield return new InputChoiceRoutine(entry, buttons.Code.Operand, firstMask.Code.Operand,
                    secondMask.Code.Operand, first.Code.Operand, second.Code.Operand, latch.Code.Operand,
                    action.Code.Operand, (byte)actionMask.Code.Operand, body, callers);
            }
        }
    }
}
