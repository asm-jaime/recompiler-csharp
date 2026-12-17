namespace NesRecompiler.Discovery;

internal sealed record SteeringRoutine(TraceSite Entry, ushort Heading, byte Left, byte Right, byte Mask,
    (string Role, TraceSite Site)[] Body, TraceSite Exit);

internal sealed class SteeringRecovery
{
    public IEnumerable<SteeringRoutine> Discover(ExecutionMap map)
    {
        foreach (var entry in map.Sites)
        {
            if (entry.Code is { Opcode: 0xBD, Operand: >= 0x200 and <= 0x700 } &&
                entry.Next?.Code.Opcode == 0x29 && entry.Pc / 8192 == (entry.Pc + 43) / 8192 &&
                Match(map, entry) is { } routine)
            {
                yield return routine;
            }
        }
    }

    private SteeringRoutine? Match(ExecutionMap map, TraceSite entry)
    {
        var body = new List<(string Role, TraceSite Site)>();
        TraceSite? At(string role, int displacement, byte opcode, ushort? operand = null)
        {
            var site = map.ContiguousSite(entry, displacement);
            if (site is not { Visits: > 0, DeviceAccesses: 0 } || site.Code.Opcode != opcode ||
                operand is not null && site.Code.Operand != operand)
            {
                return null;
            }
            body.Add((role, site));
            return site;
        }

        var buttons = entry.Code.Operand;
        if (At("Buttons", 0, 0xBD) != entry ||
            At("LeftMask", 3, 0x29) is not { } left ||
            At("CheckLeft", 5, 0xF0, 12) is not { } checkLeft ||
            At("LeftHeading", 7, 0xBD) is not { Code.Operand: >= 0x200 and <= 0x700 } heading ||
            heading.Code.Operand == buttons || checkLeft.Next != heading ||
            At("SetCarry", 10, 0x38) is null || At("Subtract", 11, 0xE9, 1) is null ||
            At("StoreLeft", 13, 0x9D, heading.Code.Operand) is null ||
            At("Join", 16, 0x4C, (ushort)(entry.Pc + 35)) is not { } jump ||
            At("ReadAgain", 19, 0xBD, buttons) is not { } second || checkLeft.At(checkLeft.TakenPc) != second ||
            At("RightMask", 22, 0x29) is not { } right ||
            At("CheckRight", 24, 0xF0, 9) is not { } checkRight ||
            At("RightHeading", 26, 0xBD, heading.Code.Operand) is not { } add || checkRight.Next != add ||
            At("ClearCarry", 29, 0x18) is null || At("Add", 30, 0x69, 1) is null ||
            At("StoreRight", 32, 0x9D, heading.Code.Operand) is not { } store ||
            At("Reload", 35, 0xBD, heading.Code.Operand) is not { } reload ||
            jump.At(reload.Pc) != reload || store.Next != reload ||
            At("Wrap", 38, 0x29) is not { } wrap ||
            At("Store", 40, 0x9D, heading.Code.Operand) is not { } final ||
            map.ContiguousSite(entry, 43) is not { Code.Opcode: 0x60, Visits: > 0 } exit || final.Next != exit)
        {
            return null;
        }
        var minus = left.Code.Operand;
        var plus = right.Code.Operand;
        var mask = wrap.Code.Operand;
        if (minus == plus || minus == 0 || plus == 0 || (minus & (minus - 1)) != 0 ||
            (plus & (plus - 1)) != 0 || mask == 0 || (mask & (mask + 1)) != 0)
        {
            return null;
        }
        return new SteeringRoutine(entry, heading.Code.Operand, (byte)minus, (byte)plus, (byte)mask, [.. body], exit);
    }
}
