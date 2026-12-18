using NesRecompiler.Runtime;

namespace NesRecompiler.Splitting;

internal sealed class LegacySplitter
{
    public byte[][] Split(ReadOnlySpan<byte> image, CartridgeLayout? layout = null)
    {
        if (image.Length >= 16 && image.StartsWith("NES\x1A"u8) &&
            image[6] is 0x64 or 0x65 && image[7] == 0 && layout is null or { Mapper: 6, HeaderSize: 16 })
        {
            return new DoctorDirectory().Extract(image);
        }
        if (layout is null && image.Length is 49168 or 57360 or 65552 &&
            image.StartsWith("NES\x1A"u8) && image[4..8] is [2, 4, 0x30 or 0x31, 0])
        {
            return new TxcSelection().Extract(image.Slice(16, 32768), image[(16 + 32768)..], (image[6] & 1) != 0);
        }
        if (image.Length == 16 + 65536 + 32768 && image.StartsWith("NES\x1A"u8) &&
            image[4..8] is [4, 4, 0xC0 or 0xC1, 0xC0 or 0xC1] or [4, 4, 0x90 or 0x91, 0xD0 or 0xD8] &&
            layout is null or { Mapper: 204 or 217, Submapper: 0, HeaderSize: 16, ProgramSize: 65536, CharacterSize: 32768 })
        {
            var games = new CopiedSelector().Extract(image.Slice(16, 65536), image[(16 + 65536)..]);
            if (games.Length > 0)
            {
                return games;
            }
        }
        if (layout is null)
        {
            if (image.Length < 16 || !image.StartsWith("NES\x1A"u8))
            {
                return [];
            }
            var mapper = (image[6] >> 4) | (image[7] & 0xF0);
            var submapper = 0;
            if ((image[7] & 12) == 8)
            {
                mapper |= (image[8] & 15) << 8;
                submapper = image[8] >> 4;
            }
            var programBanks = (int)image[4];
            var oneBus = mapper == 256 && image[9] is 1 or 2;
            if (oneBus)
            {
                programBanks |= image[9] << 8;
            }
            var large = mapper == 235 && (image[7] & 12) == 8 && image[9] == 1;
            var largeGraphics = mapper == 90 && (image[7] & 12) == 8 && image[9] == 0x10 && image[5] == 0;
            if (large || mapper == 235 && (image[7] & 15) == 0 && programBanks == 0 &&
                image[5] == 0 && image.Length == 16 + 4194304)
            {
                programBanks += 256;
            }
            if (!Collection(mapper, programBanks * 16384))
            {
                return [];
            }
            var vtConsole = mapper == 256 && (image[7] & 15) == 11 && (image[13] & 15) is 6 or 7;
            if ((image[7] & 15) is not (0 or 8) && !vtConsole ||
                (image[7] & 8) != 0 && image[9] != 0 && !large && !oneBus && !largeGraphics)
            {
                throw new InvalidDataException("Unsupported collection header.");
            }
            var characterSize = image[5] * 8192;
            if (largeGraphics)
            {
                characterSize = 2097152;
            }
            layout = new CartridgeLayout(16, programBanks * 16384, characterSize, mapper, submapper, 0, 0, image[6],
                image.Length - 16 - programBanks * 16384 - characterSize);
            if (layout.FooterSize < 0 && mapper is 15 or 228 && submapper == 0 && (image[6] & 14) == 0)
            {
                return PartialCollection(image, layout);
            }
        }
        if (!Collection(layout.Mapper, layout.ProgramSize))
        {
            return [];
        }
        var unsupported = layout.Flags & 14;
        if (layout.Mapper is 1 or 4 or 83)
        {
            unsupported &= ~2;
        }
        if (layout.Mapper is 0 or 1 or 2 or 4 or 15 or 34 or 36 or 37 or 44 or 45 or 47 or 49 or 52 or 53 or 61 or 62 or 63 or 66 or
            83 or 90 or 113 or 121 or 126 or 133 or 134 or 141 or 150 or 176 or 178 or 205 or 211 or 214 or 215 or 219 or
            221 or 226 or 227 or 229 or 230 or 231 or 233 or 241 or 242 or 243 or 256 or 261 or 265 or 281 or 283 or 285 or 287 or 289 or 290 or 291 or 314 or 331 or
            348 or 366 or 432 or 520 &&
            unsupported != 0)
        {
            return [];
        }
        if (!layout.ValidHeader(image) || layout.FooterSize < 0 || layout.ProgramSize <= 0 ||
            layout.CharacterSize < 0 || unsupported != 0 ||
            (long)layout.HeaderSize + layout.ProgramSize + layout.CharacterSize + layout.FooterSize != image.Length)
        {
            throw new InvalidDataException("Invalid collection layout.");
        }
        var program = image.Slice(layout.HeaderSize, layout.ProgramSize);
        var characters = image.Slice(layout.HeaderSize + layout.ProgramSize, layout.CharacterSize);
        var vertical = (layout.Flags & 1) != 0;
        return layout.Mapper switch
        {
            0 when program.Length == 32768 && characters.Length == 8192 =>
                new KeyboardDirectory().Extract(program, characters, vertical),
            0 when program.Length == 32768 => [],
            0 or 265 when characters.IsEmpty && layout.Submapper == 0 =>
                new LockedProgramSplit(NromCartridge.FromImage(image, layout with { Mapper = 265 })).Extract(),
            0 or 265 => [],
            1 when program.Length == 294912 && characters.Length == 147456 && layout.Submapper == 0 &&
                (layout.Flags & 2) == 0 => new MixedBoardSplit().Extract(image.Slice(layout.HeaderSize, 442368), vertical),
            1 when program.Length == 294912 => [],
            1 or 66 => new SerialProgramSplit(NromCartridge.FromImage(image, layout)).Extract(),
            2 when characters.IsEmpty => new UxromResident().Extract(program, vertical),
            34 when characters.IsEmpty && layout.Submapper is 0 or 2 => new BnromStudy().Extract(program, vertical),
            2 or 34 => [],
            4 when program.Length == 524288 && characters.Length == 524288 && layout.Submapper == 0 &&
                (layout.Flags & 2) == 0 => new OuterHalfSplit().Extract(program, characters, vertical),
            4 when program.Length == 524288 => [],
            4 when characters.Length is 131072 or 262144 && layout.Submapper == 0 =>
                new ResidentGame().Extract(program, characters, vertical, (layout.Flags & 2) != 0),
            83 when characters.Length == 1048576 && layout.Submapper == 2 =>
                new ConyMenu().Extract(program, characters, (layout.Flags & 2) != 0),
            211 when characters.Length == 262144 => new JySwitch().Extract(program, characters, vertical),
            4 or 83 or 211 => [],
            36 when characters.Length == 32768 => new TxcSelection().Extract(program, characters, vertical),
            150 or 243 when characters.Length == 65536 =>
                new TxcSelection().Sachen(program, characters, vertical, layout.Mapper),
            133 when characters.Length == 65536 =>
                new LaunchTableSplit(NromCartridge.FromImage(image, layout with { Mapper = 288 })).Extract(),
            36 or 133 or 150 or 243 => [],
            90 when characters.Length == 2097152 => new JyIndexedMenu().Extract(program, characters),
            90 when characters.Length == 255 * 8192 && layout.FooterSize == 8192 =>
                new JyIndexedMenu().Extract(program, image[(layout.HeaderSize + layout.ProgramSize)..]),
            90 => [],
            113 when !characters.IsEmpty => new HesMenu().Extract(program, characters),
            113 => [],
            15 when characters.IsEmpty => new GraphicsTableSplit(NromCartridge.FromImage(image, layout)).Extract(),
            15 => [],
            37 or 44 or 47 => new GroupedMmc3Split(NromCartridge.FromImage(image, layout)).Extract(),
            126 when !characters.IsEmpty => new Mapper126Menu(NromCartridge.FromImage(image, layout)).Extract(),
            126 => [],
            121 or 219 when characters.Length == 524288 =>
                new Mmc3OuterChoice().Extract(layout.Mapper, program, characters, vertical),
            121 or 219 => [],
            281 when characters.Length == 524288 => new JyGroupMenu(NromCartridge.FromImage(image, layout)).Extract(),
            331 when characters.Length == 524288 => new Bmc331Menu(NromCartridge.FromImage(image, layout)).Extract(),
            281 or 331 => [],
            49 or 134 or 205 or 348 or 366 or 432 when characters.Length == 524288 =>
                new Mmc3PageMenu(NromCartridge.FromImage(image, layout)).Extract(),
            49 or 134 or 205 or 348 or 366 or 432 => [],
            291 when characters.Length == 524288 => new Mmc3PairMenu().Extract(program, characters, vertical),
            291 => [],
            41 when layout.Submapper == 0 => new SelectorSplit(NromCartridge.FromImage(image, layout)).Caltron(),
            45 or 52 or 176 => new OuterBankSplit(NromCartridge.FromImage(image, layout)).Extract(),
            256 when characters.IsEmpty => new OneBusSplit().Extract(program),
            256 => [],
            46 when !characters.IsEmpty => new FixedGroupSplit(NromCartridge.FromImage(image, layout)).ColorDreams(),
            51 => new FixedGroupSplit(NromCartridge.FromImage(image, layout)).Bmc51(),
            53 when characters.IsEmpty => new SupervisionSplit().Extract(program),
            58 or 212 when !characters.IsEmpty => new ParallelLaunchSplit(NromCartridge.FromImage(image, layout)).Extract(),
            61 or 231 when characters.IsEmpty => new TailGraphicsSplit(NromCartridge.FromImage(image, layout)).Extract(),
            61 or 231 => [],
            62 when !characters.IsEmpty => new IndirectSettingsSplit(NromCartridge.FromImage(image, layout)).Extract(),
            63 when characters.IsEmpty => new ChipTextSplit(NromCartridge.FromImage(image, layout)).Extract(),
            62 or 63 => [],
            200 when layout.Submapper == 1 && !characters.IsEmpty =>
                new InlineSplit(NromCartridge.FromImage(image, layout)).Extract(),
            201 when !characters.IsEmpty => new RamSelectorSplit(NromCartridge.FromImage(image, layout)).Extract(),
            202 or 261 when !characters.IsEmpty => new IndexedSettingsSplit(NromCartridge.FromImage(image, layout)).VectorChoices(),
            214 when !characters.IsEmpty => new RamRoutineSplit(NromCartridge.FromImage(image, layout)).Extract(),
            290 when !characters.IsEmpty => new ResetTableSplit(NromCartridge.FromImage(image, layout)).Extract(),
            204 when !characters.IsEmpty => new IndexedSettingsSplit(NromCartridge.FromImage(image, layout)).AddressRows(),
            300 when !characters.IsEmpty => new IndexedSettingsSplit(NromCartridge.FromImage(image, layout)).Columns(),
            46 or 201 or 202 or 204 or 214 or 261 or 290 or 300 => [],
            203 when !characters.IsEmpty => new InlineSplit(NromCartridge.FromImage(image, layout)).Extract(),
            215 => new WiredMmc3Split(NromCartridge.FromImage(image, layout)).Extract(),
            221 when characters.IsEmpty => new IndexedVariantSplit(NromCartridge.FromImage(image, layout)).Extract(),
            221 => [],
            225 or 228 or 255 when !characters.IsEmpty =>
                new CategorySplit(NromCartridge.FromImage(image, layout)).Extract(),
            226 or 230 or 233 when characters.IsEmpty =>
                new CompressedGraphicsSplit(NromCartridge.FromImage(image, layout)).Extract(),
            226 or 230 or 233 => [],
            229 when !characters.IsEmpty => new CharacterDirectorySplit(NromCartridge.FromImage(image, layout)).Extract(),
            229 => [],
            242 when layout.Submapper == 3 && characters.IsEmpty => new RamAddressSplit().Extract(program),
            227 or 236 or 242 when characters.IsEmpty => new PagedSettingsSplit(NromCartridge.FromImage(image, layout)).Extract(),
            227 or 242 => [],
            57 when !characters.IsEmpty => new DualLatchSplit(NromCartridge.FromImage(image, layout)).Extract(),
            200 when !characters.IsEmpty => new PagePointerSplit(NromCartridge.FromImage(image, layout)).Extract(),
            59 or 236 or 288 or 338 when !characters.IsEmpty =>
                new LaunchTableSplit(NromCartridge.FromImage(image, layout)).Extract(),
            57 => [],
            60 when layout.Submapper == 0 => ResetGames(program, characters, vertical),
            71 or 104 when characters.IsEmpty && layout.Submapper == 0 =>
                new CamericaSplit().Discover(program, layout.Flags),
            141 when !characters.IsEmpty => new SachenSplit(NromCartridge.FromImage(image, layout)).Extract(),
            141 => [],
            175 when layout.Submapper == 0 => new SelectorSplit(NromCartridge.FromImage(image, layout)).Kaiser(),
            178 or 241 when characters.IsEmpty => new ProgramTableSplit(NromCartridge.FromImage(image, layout)).Extract(),
            178 or 241 => [],
            232 when characters.IsEmpty && layout.Submapper is 0 or 1 =>
                new Bf9096Split().Extract(program, vertical, layout.Submapper),
            234 when layout.Submapper == 0 => new MaxiSplit().Extract(program, characters),
            235 when characters.IsEmpty => new ChipDirectorySplit(NromCartridge.FromImage(image, layout)).Extract(),
            260 when !characters.IsEmpty => new HpSelectionSplit(NromCartridge.FromImage(image, layout)).Extract(),
            283 when characters.IsEmpty => new LowWindowSplit().Extract(program, vertical),
            285 when characters.IsEmpty => new A65SelectionSplit(NromCartridge.FromImage(image, layout)).Extract(),
            286 when !characters.IsEmpty => new Bs5SelectionSplit(NromCartridge.FromImage(image, layout)).Extract(),
            287 when !characters.IsEmpty => new LowAddressSplit(NromCartridge.FromImage(image, layout)).Extract(),
            289 when characters.IsEmpty => new TextDirectorySplit(NromCartridge.FromImage(image, layout)).Extract(),
            314 when !characters.IsEmpty => new CursorDirectorySplit(NromCartridge.FromImage(image, layout)).Extract(),
            520 when characters.IsEmpty => new VrcSelectionSplit().Extract(program, vertical),
            53 or 289 or 314 or 520 => [],
            260 or 283 or 285 or 286 or 287 => [],
            _ => throw new InvalidDataException($"Unsupported collection on mapper {layout.Mapper}.{layout.Submapper}.")
        };
    }

    private byte[][] PartialCollection(ReadOnlySpan<byte> image, CartridgeLayout layout)
    {
        var available = image.Length - 16;
        var programs = layout.Mapper == 15 && layout.CharacterSize == 0 && available >= 32768 &&
            layout.ProgramSize <= 1048576 && int.IsPow2(layout.ProgramSize);
        var graphics = layout.Mapper == 228 && available >= layout.ProgramSize + 8192 &&
            (layout.ProgramSize == 1572864 || layout.ProgramSize <= 1048576 && int.IsPow2(layout.ProgramSize)) &&
            layout.CharacterSize <= 524288 && int.IsPow2(layout.CharacterSize);
        if (programs || graphics)
        {
            var addressSpace = new byte[16 + layout.ProgramSize + layout.CharacterSize];
            image.CopyTo(addressSpace);
            var brokenPage = -1;
            if (graphics)
            {
                brokenPage = new SwitchStubAlignment().Restore(addressSpace.AsSpan(16), layout.ProgramSize);
                if (brokenPage >= 0)
                {
                    available++;
                }
            }
            var cartridge = NromCartridge.FromImage(addressSpace, layout with { FooterSize = 0 });
            var games = layout.Mapper switch
            {
                15 => new GraphicsTableSplit(cartridge, available).Extract(),
                _ => new CategorySplit(cartridge, available - layout.ProgramSize, brokenPage).Extract()
            };
            if (games.Length > 0)
            {
                return games;
            }
        }
        throw new InvalidDataException("Incomplete collection with no complete selection.");
    }

    private bool Collection(int mapper, int size) => mapper switch
    {
        0 when size == 32768 => true,
        0 or 265 => size is 524288 or 1048576,
        4 => size is 131072 or 262144 or 524288,
        2 or 34 or 133 => size == 131072,
        83 => size == 1048576,
        211 => size == 262144,
        36 => size == 32768,
        90 => size == 2097152,
        150 or 243 => size == 65536,
        113 => size is 131072 or 262144,
        1 => size is 131072 or 262144 or 294912 or 524288,
        66 => size == 65536,
        15 or 41 or 141 or 175 or 221 or 225 or 226 or 228 or 233 or 255 => size > 32768,
        37 or 44 or 47 or 126 => size >= 262144,
        45 or 52 or 176 or 178 or 241 => size >= 65536,
        46 => size > 65536,
        49 or 51 or 121 or 134 or 205 or 219 or 281 or 331 or 348 or 366 or 432 => size == 524288,
        291 => size == 262144,
        53 => size > 163840 && size % 131072 == 32768,
        63 => size is 1048576 or 2097152 or 3145728,
        283 => size >= 262144,
        230 => size == 655360,
        289 or 314 => size >= 65536,
        520 => size == 524288,
        61 or 62 or 201 or 202 or 214 or 229 or 231 or 261 or 290 or 300 => size > 32768,
        57 or 58 or 59 or 200 or 203 or 204 or 212 or 236 or 288 or 338 => size > 16384,
        60 => size is 65536 or 524288,
        71 => size > 262144,
        104 or 232 => true,
        215 => size >= 524288,
        227 => size >= 524288,
        242 => size >= 262144,
        234 => size > 65536,
        235 => size is 2097152 or 4194304,
        256 => size is 524288 or 1048576 or 2097152 or 4194304 or 8388608,
        260 => size == 131072 || size >= 262144,
        285 or 287 => size >= 262144,
        286 => size == 131072,
        _ => false
    };

    private byte[][] ResetGames(ReadOnlySpan<byte> program, ReadOnlySpan<byte> characters, bool vertical)
    {
        var count = program.Length / 16384;
        if (characters.Length != count * 8192)
        {
            throw new InvalidDataException("Expected one CHR page per reset position.");
        }
        var games = new byte[count][];
        for (var index = 0; index < count; index++)
        {
            games[index] = new GameImage().Create(0, vertical, program.Slice(index * 16384, 16384),
                characters.Slice(index * 8192, 8192));
        }
        return games;
    }
}
