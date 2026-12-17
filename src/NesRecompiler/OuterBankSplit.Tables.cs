using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed partial class OuterBankSplit
{
    private List<Launch> RegisterTables(ReadOnlySpan<byte> program)
    {
        var chosen = new List<Launch>();
        for (var position = 0; position + 32 <= program.Length; position++)
        {
            var code = program[position..];
            int stride;
            int address;
            byte buffer;
            byte page = 0;
            if (code is [0xA5, _, 0x0A, 0x0A, 0x0A, 0xAA, 0xA0, 0, 0xBD, _, >= 0x80, 0x99, var destination,
                < 8, 0xE8, 0xC8, 0xC0, 8, 0xD0, 0xF4, ..])
            {
                stride = 8;
                address = Word(code[9..]);
                buffer = destination;
                page = code[13];
            }
            else if (code is [0xAD, _, _, 0x18, 0x69, var low, 0x85, var pointer, 0xAD, _, _, 0x69, >= 0x80,
                0x85, var high, 0xA0, 0, 0xB1, var source, 0x99, var target, 0, 0xB9, _, _, 0x99, _, 0,
                0xC8, 0xC0, 10, 0xD0, 0xF0, ..] && high == pointer + 1 && source == pointer)
            {
                stride = 10;
                address = (code[12] << 8) | low;
                buffer = target;
            }
            else
            {
                continue;
            }
            ReadOnlySpan<byte> transfer = page switch
            {
                0 => [0xB5, buffer, 0x8D, 0, 0x60, 0xE8, 0xE0, 5, 0xD0, 0xF6],
                _ => [0xBD, buffer, page, 0x8D, 0, 0x60, 0xE8, 0xE0, 5, 0xD0, 0xF5]
            };
            if (code[..Math.Min(code.Length, 160)].IndexOf(transfer) < 0)
            {
                continue;
            }
            var offset = (position & ~8191) | (address & 8191);
            var launches = new List<Launch>();
            for (; offset + stride <= program.Length; offset += stride)
            {
                var row = program.Slice(offset, stride);
                if (row[4] is not (0xB0 or 0xE0 or 0xF0 or 0xF8 or 0xFC or 0xFE or 0xFF))
                {
                    break;
                }
                var jump = BinaryPrimitives.ReadUInt16BigEndian(row[5..]);
                int? entry = jump;
                var vector = 0xFFFC;
                if (stride == 8 && row[7] == 1)
                {
                    if (jump is < 0xE000 or 0xFFFF)
                    {
                        break;
                    }
                    vector = jump;
                    entry = null;
                }
                else if (stride == 10 && jump == 0)
                {
                    entry = null;
                }
                else if (jump < 0x8000 || stride == 8 && row[7] != 0)
                {
                    break;
                }
                launches.Add(new Launch(row.Slice(1, 4).ToArray(), (row[0] & 1) == 0, entry, vector));
            }
            if (launches.Count >= 2)
            {
                chosen = launches;
            }
        }
        if (chosen.Count == 0)
        {
            chosen = IndexedTables(program);
        }
        if (chosen.Count == 0)
        {
            return Routines(program);
        }
        return chosen;
    }
}
