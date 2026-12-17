namespace NesRecompiler.Discovery;

internal sealed record DecimalAwardRoutine(TraceSite Entry, TraceSite[] Callers, TraceSite[] Body,
    ushort Mode, byte Disabled, byte BonusIndex, ushort Digits, ushort Lives, byte Limit, byte Sound, ushort SoundCall);

public sealed partial class ExecutionMap
{
    internal TraceSite? ContiguousSite(TraceSite entry, int displacement)
    {
        var pc = (ushort)(entry.Pc + displacement);
        var offset = entry.Code.ProgramOffset + displacement;
        if (!candidates.TryGetValue(offset, out var choices))
        {
            return null;
        }
        var code = choices.FirstOrDefault(candidate =>
            (cartridge.HasBankedProgram || candidate.Address == pc) &&
            (candidate.OperandOffset is null || candidate.OperandOffset == offset + 1) &&
            (candidate.HighOffset is null || candidate.HighOffset == offset + 2));
        if (code is null || Visited.TryGetValue(code, out var addresses) &&
            (addresses.Count != 1 || !addresses.Contains(pc)))
        {
            return null;
        }
        return sites.GetValueOrDefault((code.Location, pc)) ?? new TraceSite(code, pc);
    }
}

internal sealed class DecimalAwardRecovery
{
    public IEnumerable<DecimalAwardRoutine> Discover(ExecutionMap map)
    {
        foreach (var entry in map.Sites)
        {
            if (entry.Code.Opcode != 0xAC || entry.Next?.Code.Opcode != 0xC0 ||
                entry.Pc / 8192 != (entry.Pc + 62) / 8192)
            {
                continue;
            }
            var callers = new MovementRecovery().Callers(entry);
            if (callers.Length != 0 && Match(map, entry, callers) is { } routine)
            {
                yield return routine;
            }
        }
    }

    private DecimalAwardRoutine? Match(ExecutionMap map, TraceSite entry, TraceSite[] callers)
    {
        var body = new List<TraceSite>();
        TraceSite? At(int displacement, byte opcode, ushort? operand = null)
        {
            var site = map.ContiguousSite(entry, displacement);
            if (site is not { DeviceAccesses: 0 } || site.Code.Opcode != opcode ||
                operand is not null && site.Code.Operand != operand ||
                site.Visits == 0 && displacement is < 11 or > 34)
            {
                return null;
            }
            body.Add(site);
            return site;
        }

        if (At(0, 0xAC) != entry || At(3, 0xC0) is not { } disabled || At(5, 0xF0, 55) is not { } guard ||
            At(7, 0xE0) is not { } index || guard.Next != index || At(9, 0xD0, 24) is null ||
            At(11, 0x48) is null || At(12, 0xBD) is not { } load || At(15, 0x29, 1) is null ||
            At(17, 0xF0, 15) is null || At(19, 0xAD) is not { } lives || At(22, 0xC9) is not { } limit ||
            At(24, 0xF0, 8) is null || At(26, 0xEE, lives.Code.Operand) is null ||
            At(29, 0xA9) is not { } sound || At(31, 0x20) is not { } call || At(34, 0x68) is null)
        {
            return null;
        }
        var digits = load.Code.Operand;
        if (At(35, 0x18) is null || At(36, 0x7D, digits) is null || At(39, 0xC9, 10) is null ||
            At(41, 0x90, 16) is not { } carry || At(43, 0x38) is not { } subtract || carry.Next != subtract ||
            At(44, 0xE9, 10) is null || At(46, 0x9D, digits) is null || At(49, 0xA9, 1) is null ||
            At(51, 0xE0, 0) is null || At(53, 0xF0, 7) is null || At(55, 0xCA) is null ||
            At(56, 0x4C, index.Pc) is not { } repeat || repeat.At(index.Pc) != index ||
            At(59, 0x9D, digits) is not { } store || carry.At(carry.TakenPc) != store ||
            At(62, 0x60) is not { } exit || store.Next != exit)
        {
            return null;
        }
        var mode = entry.Code.Operand;
        var field = lives.Code.Operand;
        var target = call.Code.Operand;
        if (digits is < 0x200 or > 0x700 || mode is < 0x200 or >= 0x800 || field is < 0x200 or >= 0x800 ||
            field == mode || field >= digits && field < digits + 256 ||
            target < 0x8000 || target >= entry.Pc && target <= exit.Pc)
        {
            return null;
        }
        return new DecimalAwardRoutine(entry, callers, body.ToArray(), mode, (byte)disabled.Code.Operand,
            (byte)index.Code.Operand, digits, field, (byte)limit.Code.Operand, (byte)sound.Code.Operand, target);
    }
}
