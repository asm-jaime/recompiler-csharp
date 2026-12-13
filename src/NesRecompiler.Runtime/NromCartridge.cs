using System.Security.Cryptography;

namespace NesRecompiler.Runtime;

public sealed class NromCartridge
{
    private readonly byte[] program;

    public ReadOnlyMemory<byte> ProgramRom => program;
    public bool UsesMmc3 { get; }
    public string ImageSha256 { get; }
    public ReadOnlyMemory<byte> CharacterRom { get; }
    public bool VerticalMirroring { get; }
    public bool FourScreen { get; }
    public bool BatteryBacked { get; }
    public ReadOnlyMemory<byte> Trainer { get; }

    private NromCartridge(byte[] program, byte[] characters, ReadOnlySpan<byte> image)
    {
        this.program = program;
        UsesMmc3 = (image[6] >> 4) == 4;
        ImageSha256 = Convert.ToHexString(SHA256.HashData(image));
        CharacterRom = characters;
        VerticalMirroring = (image[6] & 1) != 0;
        FourScreen = (image[6] & 8) != 0;
        BatteryBacked = (image[6] & 2) != 0;
        if ((image[6] & 4) != 0)
        {
            Trainer = image.Slice(16, 512).ToArray();
        }
    }

    public static NromCartridge FromINes(ReadOnlySpan<byte> image)
    {
        if (image.Length < 16)
        {
            throw new InvalidDataException($"iNES header requires 16 bytes, found {image.Length}.");
        }
        if (!image.StartsWith("NES\x1A"u8))
        {
            throw new InvalidDataException("Invalid iNES signature.");
        }
        if ((image[7] & 0x0C) == 0x08)
        {
            throw new NotSupportedException("NES 2.0 images are unsupported.");
        }
        if ((image[7] & 0x0F) != 0)
        {
            throw new NotSupportedException($"Unsupported iNES format or console flags ${image[7]:X2}.");
        }

        var mapper = (image[6] >> 4) | (image[7] & 0xF0);
        if (mapper is not (0 or 4))
        {
            throw new NotSupportedException($"Unsupported iNES mapper {mapper}.");
        }
        if (mapper == 4 && (image[4] is not (2 or 4 or 8 or 16 or 32) || image[5] is not (1 or 2 or 4 or 8 or 16 or 32)))
        {
            throw new NotSupportedException($"Unsupported MMC3 size, {image[4]} PRG and {image[5]} CHR banks.");
        }
        if (mapper == 0 && (image[4] is not (1 or 2) || image[5] > 1))
        {
            throw new NotSupportedException($"Unsupported NROM size, {image[4]} PRG and {image[5]} CHR banks.");
        }

        var offset = 16;
        if ((image[6] & 4) != 0)
        {
            TakeSection("trainer", image, offset, 512);
            offset += 512;
        }

        var program = TakeSection("PRG", image, offset, image[4] * 16384);
        var characters = TakeSection("CHR", image, offset + program.Length, image[5] * 8192);
        return new NromCartridge(program.ToArray(), characters.ToArray(), image);

        ReadOnlySpan<byte> TakeSection(string name, ReadOnlySpan<byte> data, int start, int length)
        {
            if (data.Length - start < length)
            {
                throw new InvalidDataException($"iNES {name} requires {length} bytes, found {data.Length - start}.");
            }
            return data.Slice(start, length);
        }
    }

    public ushort NmiVector => ReadVector(0xFFFA);
    public ushort ResetVector => ReadVector(0xFFFC);
    public ushort IrqVector => ReadVector(0xFFFE);

    private ushort ReadVector(ushort address) => (ushort)(Read(address) | (Read((ushort)(address + 1)) << 8));

    public int ProgramOffset(ushort address)
    {
        if (address < 0x8000)
        {
            throw new NotSupportedException($"Address ${address:X4} is outside NROM PRG.");
        }
        if (UsesMmc3)
        {
            return new Mmc3(this).ProgramOffset(address);
        }
        return (address - 0x8000) % program.Length;
    }

    public byte Read(ushort address) => program[ProgramOffset(address)];
}
