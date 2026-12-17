using NesRecompiler.Decoding;

namespace NesRecompiler;

internal sealed partial class IndexedSettingsSplit
{
    private (int Start, int End) HandlerRange(int action, int first, int launch)
    {
        var decoder = new InstructionDecoder(cartridge);
        var menu = cartridge.ProgramRom[..Page];
        var pending = new Stack<int>();
        var seen = new HashSet<int>();
        var start = action;
        var end = action;
        pending.Push(action);
        while (pending.TryPop(out var position))
        {
            if (position == launch || !seen.Add(position))
            {
                continue;
            }
            if (position < first || position >= launch)
            {
                throw new InvalidDataException("Selection handler left the launch code.");
            }
            var instruction = decoder.DecodeCopy((ushort)position, position, menu);
            if (instruction is null || instruction.NextAddress > launch)
            {
                throw new InvalidDataException("Invalid selection handler.");
            }
            start = Math.Min(start, position);
            end = Math.Max(end, instruction.NextAddress);
            if (instruction.Opcode is 0x20 or 0x4C)
            {
                var target = instruction.Operand & 0x3FFF;
                if (instruction.Opcode == 0x4C || target < launch)
                {
                    pending.Push(target);
                }
            }
            if (instruction.Mode == AddressMode.Relative)
            {
                pending.Push(instruction.NextAddress + (sbyte)instruction.Operand);
            }
            if (instruction.Opcode is not (0x4C or 0x60))
            {
                pending.Push(instruction.NextAddress);
            }
        }
        return (start, end);
    }

    private byte AddressMask(ReadOnlySpan<byte> code, byte option, byte mask, byte setting)
    {
        for (var offset = 0; offset + 10 <= code.Length; offset++)
        {
            if (code[offset..] is not [0xA5, var source, 0xC9, var threshold, var branch, 4, 0xA9, var value,
                0x85, var destination, ..] || source != option || destination != mask)
            {
                continue;
            }
            if (branch == 0x90 && setting >= threshold || branch == 0xD0 && setting == threshold)
            {
                return value;
            }
        }
        return 0;
    }
}
