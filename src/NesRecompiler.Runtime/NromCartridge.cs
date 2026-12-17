using System.Buffers.Binary;
using System.Security.Cryptography;

namespace NesRecompiler.Runtime;

public sealed class NromCartridge
{
    private readonly byte[] program;

    public ReadOnlyMemory<byte> ProgramRom => program;
    public int MapperNumber { get; }
    public int Submapper { get; }
    public bool UsesMmc3 => MapperNumber == 4;
    public bool HasBankedProgram => MapperNumber is not (0 or 3);
    public int ProgramRamSize { get; }
    public int CharacterRamSize { get; }
    private readonly CartridgeMapper? initialMapper;
    public string ImageSha256 { get; }
    public ReadOnlyMemory<byte> CharacterRom { get; }
    public bool VerticalMirroring { get; }
    public bool FourScreen { get; }
    public bool BatteryBacked { get; }
    public bool HasSuborKeyboard { get; }
    public ReadOnlyMemory<byte> Trainer { get; }

    private NromCartridge(byte[] program, byte[] characters, ReadOnlySpan<byte> image)
    {
        this.program = program;
        MapperNumber = (image[6] >> 4) | (image[7] & 0xF0);
        var extended = (image[7] & 12) == 8;
        if (extended)
        {
            MapperNumber |= (image[8] & 15) << 8;
            Submapper = image[8] >> 4;
            HasSuborKeyboard = (image[15] & 63) is 0x26 or 0x27 or 0x28;
        }
        ProgramRamSize = (extended, MapperNumber, image[8]) switch
        {
            (_, 5, _) => 65536,
            (true, 4, _) when Submapper == 1 => 1024,
            (true, _, _) when image[10] == 0 => 0,
            (true, _, _) => 64 << ((image[10] & 15) | (image[10] >> 4)),
            (false, 1, 2 or 4) => image[8] * 8192,
            (false, 11, _) => 0,
            (false, 186, _) => 32768,
            _ => 8192
        };
        ImageSha256 = Convert.ToHexString(SHA256.HashData(image));
        CharacterRom = characters;
        var characterRam = (extended, image[11]) switch
        {
            (true, > 0) => 64 << ((image[11] & 15) | (image[11] >> 4)),
            _ => 0
        };
        CharacterRamSize = Math.Max(characterRam, BoardCharacterRam());
        VerticalMirroring = (image[6] & 1) != 0;
        FourScreen = (image[6] & 8) != 0;
        BatteryBacked = (image[6] & 2) != 0 || (extended && image[10] >= 16);
        if ((image[6] & 4) != 0)
        {
            Trainer = image.Slice(16, 512).ToArray();
        }
        initialMapper = CartridgeMapper.Create(this);
    }

    private NromCartridge(ReadOnlySpan<byte> image, CartridgeLayout layout)
    {
        program = image.Slice(layout.HeaderSize, layout.ProgramSize).ToArray();
        CharacterRom = image.Slice(layout.HeaderSize + layout.ProgramSize, layout.CharacterSize).ToArray();
        MapperNumber = layout.Mapper;
        Submapper = layout.Submapper;
        ProgramRamSize = MapperNumber switch
        {
            5 => Math.Max(65536, layout.ProgramRamSize),
            _ => layout.ProgramRamSize
        };
        CharacterRamSize = Math.Max(layout.CharacterRamSize, BoardCharacterRam());
        VerticalMirroring = (layout.Flags & 1) != 0;
        FourScreen = (layout.Flags & 8) != 0;
        BatteryBacked = (layout.Flags & 2) != 0;
        HasSuborKeyboard = layout.HeaderSize == 16 && (image[7] & 12) == 8 && (image[15] & 63) is 0x26 or 0x27 or 0x28;
        ImageSha256 = Convert.ToHexString(SHA256.HashData(image));
        initialMapper = CartridgeMapper.Create(this);
    }

    private int BoardCharacterRam() => MapperNumber switch
    {
        13 => 16384,
        77 => 6144,
        96 => 32768,
        119 or 199 or 512 => 8192,
        168 => 65536,
        191 or 253 => 2048,
        192 or 195 => 4096,
        268 => 262144,
        _ => 0
    };

    public static NromCartridge FromImage(ReadOnlySpan<byte> image, CartridgeLayout? layout)
    {
        if (layout is null)
        {
            if (image.Length == 16384 && !image.StartsWith("NES\x1A"u8))
            {
                var vectors = image[^6..];
                var nmi = BinaryPrimitives.ReadUInt16LittleEndian(vectors);
                var reset = BinaryPrimitives.ReadUInt16LittleEndian(vectors[2..]);
                var irq = BinaryPrimitives.ReadUInt16LittleEndian(vectors[4..]);
                var code = image[(reset & 0x3FFF)..];
                if (nmi is >= 0x8000 and < 0xFFFA && reset is >= 0x8000 and < 0xFFFA &&
                    irq is >= 0x8000 and < 0xFFFA && code is [0x78, 0xD8, 0xA2, 0, 0x8E, 0, 0x20, 0x8E, 1, 0x20, ..] &&
                    code[..Math.Min(code.Length, 48)].IndexOf((ReadOnlySpan<byte>)[0xAD, 2, 0x20]) >= 0)
                {
                    return new NromCartridge(image, new CartridgeLayout(0, image.Length, 0, 0, 0, 0, 8192, 0));
                }
            }
            return FromINes(image);
        }
        if (layout.HeaderSize is not (0 or 16) || layout.FooterSize < 0 ||
            (long)layout.HeaderSize + layout.ProgramSize + layout.CharacterSize + layout.FooterSize != image.Length ||
            layout.ProgramSize <= 0 || layout.ProgramSize % 8192 != 0 ||
            layout.CharacterSize < 0 || layout.CharacterSize % 1024 != 0 ||
            layout.ProgramRamSize is < 0 or > 2097152 || layout.CharacterRamSize is < 0 or > 2097152 ||
            layout.Mapper is < 0 or > 4095 || layout.Submapper is < 0 or > 15)
        {
            throw new InvalidDataException("Invalid database cartridge layout or image size.");
        }
        return new NromCartridge(image, layout);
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
        var mapper = (image[6] >> 4) | (image[7] & 0xF0);
        var programBanks = (int)image[4];
        var characterBanks = (int)image[5];
        if ((image[7] & 0x0C) == 8)
        {
            var submapper = image[8] >> 4;
            mapper |= (image[8] & 15) << 8;
            var valid = mapper switch
            {
                2 or 3 or 7 => submapper <= 2,
                4 => submapper <= 5,
                0 or 1 or 5 or 104 or 521 => submapper == 0,
                71 or 200 or 208 or 232 or 256 or 268 or 285 or 338 => submapper <= 1,
                78 => submapper is 0 or 1 or 3,
                108 => submapper <= 4,
                197 => submapper is 0 or 2,
                210 => submapper <= 2,
                432 => submapper is 0 or 4,
                32 => false,
                _ => submapper == 0 && CartridgeMapper.Ported.Contains(mapper)
            };
            var large = mapper == 235 && image[9] < 15;
            var oneBus = mapper == 256 && (image[7] & 3) == 3 && (image[13] & 15) is 6 or 7;
            if (!valid || ((image[7] & 3) != 0 && !oneBus) || (image[9] != 0 && !large))
            {
                throw new NotSupportedException($"Unsupported NES 2.0 mapper {mapper}.{submapper}, console or ROM size extension.");
            }
            programBanks |= (image[9] & 15) << 8;
            characterBanks |= (image[9] >> 4) << 8;
            var memory = (mapper, submapper) switch
            {
                (4, 1) => image[10] is 0 or 4 or 0x40,
                (5, _) => image[10] is 0x99 or 0xA0 or 0x0A,
                (1, _) => image[10] is 0 or 7 or 8 or 9 or 0x70 or 0x80 or 0x90,
                _ => image[10] is 0 or 7 or 0x70
            };
            var validCharacters = (mapper, image[11]) switch
            {
                (_, 0) => true,
                (_, 7) when characterBanks == 0 => true,
                (13, 8) or (96, 9) or (168, 10 or 0xA0) or (268, 12) => characterBanks == 0,
                (74 or 191 or 253, 5) or (192 or 195, 6) or (119 or 199 or 512, 7) => true,
                _ => false
            };
            if (!memory || !validCharacters
                || ((image[6] & 4) != 0 && (image[10] == 0 || mapper == 4 && submapper == 1)))
            {
                throw new NotSupportedException($"Unsupported NES 2.0 RAM layout for mapper {mapper}.{submapper}.");
            }
        }
        else if ((image[7] & 0x0F) != 0)
        {
            throw new NotSupportedException($"Unsupported iNES format or console flags ${image[7]:X2}.");
        }

        var supported = mapper switch
        {
            0 or 4 => true,
            249 => programBanks >= 16 && characterBanks >= 32,
            1 => programBanks is 1 or 2 or 4 or 8 or 16 or 32 && characterBanks is 0 or 1 or 2 or 4 or 8 or 16,
            2 => programBanks is 2 or 4 or 8 or 16 or 32 or 64 or 128 && characterBanks <= 1,
            3 => programBanks is 1 or 2 && characterBanks is 1 or 2 or 4 or 8 or 16 or 32,
            7 => programBanks is 2 or 4 or 8 or 16 or 32 && characterBanks <= 1,
            11 => programBanks is 2 or 4 or 8 && characterBanks is 0 or 1 or 2 or 4 or 8 or 16 &&
                (image[6] & 14) == 0,
            71 => programBanks is 4 or 8 or 16 && characterBanks == 0 && (image[6] & 14) == 0,
            _ => CartridgeMapper.Ported.Contains(mapper) && programBanks > 0
        };
        if (!supported)
        {
            throw new NotSupportedException($"Unsupported iNES mapper {mapper} or bank counts ({programBanks} PRG, {characterBanks} CHR).");
        }
        if (mapper == 4 && (image[4] is not (1 or 2 or 4 or 8 or 16 or 32 or 64 or 128) || image[5] is not (0 or 1 or 2 or 4 or 8 or 16 or 32 or 64)))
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

        var program = TakeSection("PRG", image, offset, programBanks * 16384);
        var characters = TakeSection("CHR", image, offset + program.Length, characterBanks * 8192);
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
            throw new NotSupportedException($"Address ${address:X4} is outside cartridge PRG.");
        }
        if (initialMapper is not null)
        {
            return initialMapper.ProgramOffset(address);
        }
        return (address - 0x8000) % program.Length;
    }

    public byte Read(ushort address) => program[ProgramOffset(address)];
}
