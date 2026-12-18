using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed class VrcSelectionSplit
{
    public byte[][] Extract(ReadOnlySpan<byte> program, bool vertical)
    {
        var half = program.Length / 2;
        var menu = program[^16384..];
        for (var cursor = 0; cursor + 16 <= menu.Length; cursor++)
        {
            var choices = menu[cursor..];
            if (choices is not [0x8A, 0x29, 1, 0xF0, 3, 0x4C, _, < 8, 0x8A, 0x29, 2, 0xF0, 3, 0x4C, _, >= 0x80, ..])
            {
                continue;
            }
            var ram = BinaryPrimitives.ReadUInt16LittleEndian(choices[6..]);
            var second = BinaryPrimitives.ReadUInt16LittleEndian(choices[14..]);
            for (var offset = 16; offset + 57 <= choices.Length && offset < 128; offset++)
            {
                var routine = choices[offset..];
                if (routine is not [0xA2, var lower, 0x20, _, _, 0x4C, _, >= 0x80, 0xA2, var test, 0x20, _, _,
                    0xAD, 0xFA, 0xFF, 0x8D, _, < 8, 0xA2, var upper, 0x20, _, _, 0x60, ..] ||
                    test != lower || (lower & 8) != 0 || upper != lower + 8 ||
                    BinaryPrimitives.ReadUInt16LittleEndian(routine[3..]) != ram + 25 ||
                    !routine.Slice(3, 2).SequenceEqual(routine.Slice(11, 2)) ||
                    !routine.Slice(3, 2).SequenceEqual(routine.Slice(22, 2)) || !SwitchesCharacters(routine[25..]))
                {
                    continue;
                }
                var first = BinaryPrimitives.ReadUInt16LittleEndian(routine[6..]);
                var writer = new GameImage();
                return [writer.Create(520, vertical, program[..half], [], first),
                    writer.Create(520, vertical, program[half..], [], second)];
            }
        }
        return [];
    }

    private bool SwitchesCharacters(ReadOnlySpan<byte> code)
    {
        for (var index = 0; index < 8; index++)
        {
            var write = code[(index * 4)..];
            if (write[0] != 0x8E || write[1] != (index & 1) * 8 || write[2] != 0xB4 + (index / 2) * 16 ||
                (index < 7 && write[3] != 0xE8))
            {
                return false;
            }
        }
        return code[31] == 0x60;
    }
}
