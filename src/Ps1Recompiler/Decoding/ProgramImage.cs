using System.Buffers.Binary;

namespace Ps1Recompiler;

public sealed class ProgramImage : ICodeImage
{
    private const int HeaderSize = 0x800;
    private readonly byte[] data;

    public ProgramImage(byte[] file)
    {
        if (file.Length < HeaderSize || !file.AsSpan().StartsWith("PS-X EXE"u8))
        {
            throw new InvalidDataException("The disc boot file is not a PlayStation executable.");
        }

        Entry = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(16));
        Start = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(24));
        var size = Math.Min(BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(28)), file.Length - HeaderSize);
        data = file.AsSpan(HeaderSize, size & ~3).ToArray();
        if (!Contains(Entry))
        {
            throw new InvalidDataException($"The entry point {Entry:X8} is outside the executable.");
        }
    }

    public uint Entry { get; }

    public uint Start { get; }

    public uint End => Start + (uint)data.Length;

    public bool Contains(uint address)
    {
        return (address & 3) == 0 && address >= Start && address < End;
    }

    public uint? ReadWord(uint address)
    {
        if (!Contains(address))
        {
            return null;
        }

        return BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan((int)(address - Start)));
    }
}
