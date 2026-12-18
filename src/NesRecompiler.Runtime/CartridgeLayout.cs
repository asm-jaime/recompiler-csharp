namespace NesRecompiler.Runtime;

public sealed record CartridgeLayout(int HeaderSize, int ProgramSize, int CharacterSize,
    int Mapper, int Submapper, int ProgramRamSize, int CharacterRamSize, byte Flags, int FooterSize = 0)
{
    public int? Timing { get; init; }

    public bool ValidHeader(ReadOnlySpan<byte> image)
    {
        if (HeaderSize is 0 or 16)
        {
            return true;
        }
        return HeaderSize == 272 && FooterSize == 0 && image.Length > HeaderSize &&
            image.StartsWith("NES\x1A"u8) && image[6] is 0x60 or 0x61 && image[7] == 0 &&
            image[4] * 16384 + image[5] * 8192 == image.Length - HeaderSize &&
            !image[16..24].ContainsAnyExcept((byte)0) && !image[24..272].ContainsAnyExcept((byte)0xFF);
    }
}
