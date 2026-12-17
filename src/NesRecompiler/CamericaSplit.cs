using System.Buffers.Binary;
using System.Globalization;

namespace NesRecompiler;

public sealed class CamericaSplit
{
    private const int HeaderSize = 16;
    private const int GroupSize = 16 * 16384;

    public byte[][] Extract(ReadOnlySpan<byte> image, string[] slots)
    {
        if (image.Length < HeaderSize || !image.StartsWith("NES\x1A"u8) ||
            (image[7] & 15) != 0 || ((image[7] & 0xF0) | (image[6] >> 4)) is not (71 or 104) ||
            (image[6] & 14) != 0 || image[5] != 0 || image[4] is < 32 or > 128 || image[4] % 16 != 0 ||
            image.Length != HeaderSize + image[4] * 16384)
        {
            throw new InvalidDataException("Expected a classic mapper 104 or 71 collection of 256 KiB PRG groups " +
                "with CHR RAM, fixed mirroring and no trainer, battery or trailing data.");
        }
        if (slots.Length == 0)
        {
            throw new InvalidDataException("Supply verified zero-based PRG groups in menu order, optionally GROUP@RESET.");
        }
        var games = new byte[slots.Length][];
        for (var index = 0; index < slots.Length; index++)
        {
            var fields = slots[index].Split('@');
            if (fields.Length > 2 || !int.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture,
                out var group) || group >= image[4] / 16)
            {
                throw new InvalidDataException($"Invalid PRG group for slot {index + 1}.");
            }
            var game = new byte[HeaderSize + GroupSize];
            image[..4].CopyTo(game);
            game[4] = 16;
            game[6] = (byte)(0x70 | (image[6] & 1));
            game[7] = 0x40;
            image.Slice(HeaderSize + group * GroupSize, GroupSize).CopyTo(game.AsSpan(HeaderSize));
            var vector = game.AsSpan(game.Length - 4, 2);
            if (fields.Length == 2)
            {
                if (fields[1].Length != 4 || !ushort.TryParse(fields[1], NumberStyles.AllowHexSpecifier,
                    CultureInfo.InvariantCulture, out var reset))
                {
                    throw new InvalidDataException($"Expected a four-digit hexadecimal reset address for slot {index + 1}.");
                }
                BinaryPrimitives.WriteUInt16LittleEndian(vector, reset);
            }
            if (BinaryPrimitives.ReadUInt16LittleEndian(vector) is < 0xC000 or >= 0xFFFA)
            {
                throw new InvalidDataException($"Slot {index + 1} requires a verified reset address in the fixed bank.");
            }
            games[index] = game;
        }
        return games;
    }
}
