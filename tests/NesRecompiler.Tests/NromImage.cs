namespace NesRecompiler.Tests;

internal sealed class NromImage
{
    public byte[] Bytes { get; }
    public int ProgramStart { get; } = 16;

    public NromImage(byte banks = 1, bool trainer = false)
    {
        if (trainer)
        {
            ProgramStart += 512;
        }

        Bytes = new byte[ProgramStart + banks * 16384 + 8192];
        "NES\x1A"u8.CopyTo(Bytes);
        Bytes[4] = banks;
        Bytes[5] = 1;
        if (trainer)
        {
            Bytes[6] = 4;
        }
    }
}
