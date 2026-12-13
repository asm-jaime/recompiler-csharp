namespace NesRecompiler;

public sealed record Mmc3Selection(int FirstProgramBank, int ProgramBanks, int FirstCharacterBank, int CharacterBanks)
{
    public byte[] Extract(ReadOnlySpan<byte> image)
    {
        if (image.Length < 16 || !image.StartsWith("NES\x1A"u8) || (image[7] & 0x0F) != 0)
        {
            throw new InvalidDataException("Bank selection requires a classic iNES cartridge.");
        }
        var start = 16;
        if ((image[6] & 4) != 0)
        {
            start += 512;
        }
        var program = Select("PRG", image, start, image[4], 16384, FirstProgramBank, ProgramBanks);
        var characters = Select("CHR", image, start + image[4] * 16384, image[5], 8192, FirstCharacterBank, CharacterBanks);

        var result = new byte[16 + program.Length + characters.Length];
        image[..4].CopyTo(result);
        result[4] = (byte)ProgramBanks;
        result[5] = (byte)CharacterBanks;
        result[6] = (byte)(0x40 | (image[6] & 1));
        program.CopyTo(result.AsSpan(16));
        characters.CopyTo(result.AsSpan(16 + program.Length));
        return result;
    }

    private ReadOnlySpan<byte> Select(string name, ReadOnlySpan<byte> image, int start, int available, int size, int first, int count)
    {
        if (image.Length - start < available * size)
        {
            throw new InvalidDataException($"Truncated iNES {name} section.");
        }
        if (first < 0 || count <= 0 || first > available - count)
        {
            throw new InvalidDataException($"Invalid {name} selection, first bank {first}, count {count}, available {available}.");
        }
        return image.Slice(start + first * size, count * size);
    }
}
