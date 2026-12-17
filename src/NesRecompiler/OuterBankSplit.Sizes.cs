using System.Numerics;

namespace NesRecompiler;

internal sealed partial class OuterBankSplit
{
    private List<Launch> SizeColumns(ReadOnlySpan<byte> program)
    {
        for (var position = 0; position + 8192 <= program.Length; position += 8192)
        {
            var bank = program.Slice(position, 8192);
            for (var index = 0; index + 50 <= bank.Length; index++)
            {
                var selection = bank[index..];
                if (selection is not [0xAE, _, < 8, 0xE0, >= 2 and <= 32, 0x90, 1, 0xE8, 0xBD, _, >= 0x80,
                    0x20, _, >= 0x80, 0xA5, var cursor, 0x4C, 0, < 8, 0xA2, 0, 0xA5, _, 0x8D, 0, 0x60,
                    0xA5, _, 0x0A, 0x8D, 0, 0x60, 0xA5, _, 0x0A, 0x0A, 0x0A, 0x0A, 5, _, 0x8D, 0, 0x60,
                    0xA5, _, 9, 0xC0, 0x8D, 0, 0x60, ..])
                {
                    continue;
                }
                var setup = bank[(Word(selection[12..]) & 8191)..];
                if (setup is not [0x85, _, 0x20, _, _, 0x20, _, _, 0x20, _, _, 0x20, _, _, 0xA6, _,
                    0xBD, _, >= 0x80, 0x85, _, 0x60, ..] || setup[1] != cursor || setup[15] != cursor)
                {
                    continue;
                }
                var programSize = bank[(Word(setup[3..]) & 8191)..];
                var characterSize = bank[(Word(setup[6..]) & 8191)..];
                if (programSize is not [0xA9, 0, 0x85, _, 0xA5, _, 0xF0, _, 0xA2, 0, 0xA5, _, 0x18,
                        0x7D, _, >= 0x80, ..] ||
                    characterSize is not [0xA9, 0, 0x85, _, 0x85, _, 0xA5, _, 0xF0, _, 0xA2, 0, 0xA5, _, 0x18,
                        0x7D, _, >= 0x80, ..] ||
                    programSize[3] != selection[27] || characterSize[3] != selection[22] ||
                    programSize[5] != cursor || characterSize[7] != cursor)
                {
                    continue;
                }
                var columns = bank[(Word(programSize[14..]) & 8191)..];
                var stride = Word(characterSize[16..]) - Word(programSize[14..]);
                if (stride != selection[4] + 1 || Word(setup[17..]) != Word(programSize[14..]) + 2 * stride ||
                    Word(selection[9..]) != Word(programSize[14..]) + 3 * stride || columns.Length < stride * 4)
                {
                    continue;
                }
                return CumulativeBanks(columns, stride);
            }
        }
        return [];
    }

    private List<Launch> CumulativeBanks(ReadOnlySpan<byte> columns, int stride)
    {
        var games = new List<Launch>();
        for (var index = 0; index < stride - 1; index++)
        {
            var slot = columns[3 * stride + index];
            if (slot >= stride - 1 || columns[2 * stride + slot] > 1)
            {
                return [];
            }
            var program = 0;
            var character = 0;
            for (var previous = 0; previous < slot; previous++)
            {
                program += columns[previous] * 2;
                character += columns[stride + previous] * 8;
            }
            var programs = columns[slot] * 2;
            var characters = columns[stride + slot] * 8;
            if (!BitOperations.IsPow2(programs) || !BitOperations.IsPow2(characters) ||
                programs > 64 || characters > 256 || (program + programs) * 8192 > cartridge.ProgramRom.Length ||
                (character + characters) * 1024 > cartridge.CharacterRom.Length)
            {
                return [];
            }
            var mask = (character >> 8 << 4) | (7 + BitOperations.Log2((uint)characters));
            byte[] registers = [(byte)character, (byte)program, (byte)mask, (byte)(256 - programs)];
            games.Add(new Launch(registers, columns[2 * stride + slot] == 0, null));
        }
        return games;
    }
}
