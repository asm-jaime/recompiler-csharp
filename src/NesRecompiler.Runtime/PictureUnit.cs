namespace NesRecompiler.Runtime;

internal sealed partial class PictureUnit
{
    private readonly byte[] patterns;
    private readonly CartridgeMapper? mapper;
    private readonly byte[] names = new byte[6144];
    private readonly byte[] palette = new byte[32];
    private readonly byte[] sprites = new byte[256];
    private readonly int characterRomLength;
    private readonly bool fourScreen;
    private readonly bool vertical;
    private byte spriteAddress;
    public byte SpriteAddress => spriteAddress;
    public bool SpriteWritesEnabled => line >= 240 && line < preRenderLine || (mask & 0x18) == 0;
    private byte control;
    private byte mask;
    private byte layerMask;
    private byte status;
    private byte latch;
    private const int DecayCycles = 1_786_841;
    private int lowDecay = DecayCycles;
    private int middleDecay = DecayCycles;
    private int highDecay = DecayCycles;
    private byte buffer;
    private int address;
    private int? previousDisplayAddress;
    private int temporary;
    private int fineX;
    private bool second;
    private bool nmiSignal;
    private bool nmiPending;
    private bool suppressVblank;
    private readonly bool ntsc;
    private readonly int vblankLine = 291;
    private readonly int preRenderLine = 311;
    private bool oddFrame;
    private bool frameStarted;
    private int line;
    private int dot;

    public PictureUnit(NromCartridge cartridge, CartridgeMapper? mapper, bool ntsc)
    {
        this.ntsc = ntsc;
        if (ntsc)
        {
            vblankLine = 241;
            preRenderLine = 261;
        }
        line = vblankLine;
        var characters = cartridge.CharacterRom;
        if (mapper is OneBus && characters.IsEmpty)
        {
            characters = cartridge.ProgramRom;
        }
        characterRomLength = characters.Length;
        this.mapper = mapper;
        var characterRamLength = mapper switch
        {
            Mapper074 when characterRomLength > 0 => 2048,
            FrontFareast when characterRomLength == 0 => 32768,
            _ when characterRomLength == 0 => 8192,
            _ => 0
        };
        patterns = new byte[characterRomLength + Math.Max(characterRamLength, cartridge.CharacterRamSize)];
        characters.Span.CopyTo(patterns);
        fourScreen = cartridge.FourScreen;
        vertical = cartridge.VerticalMirroring;
    }

    public void DefineCharacters(ReadOnlySpan<byte> source)
    {
        if (characterRomLength == 0 || source.Length != characterRomLength)
        {
            throw new InvalidDataException("Expected a complete CHR ROM replacement.");
        }
        source.CopyTo(patterns);
    }

    public byte[] Pixels { get; } = new byte[256 * 240];
    internal ReadOnlySpan<byte> Patterns => patterns;
    internal int CharacterRomLength => characterRomLength;

    public void InitializePalette()
    {
        ReadOnlySpan<byte> initial =
        [
            0x09, 0x01, 0x00, 0x01, 0x00, 0x02, 0x02, 0x0D, 0x08, 0x10, 0x08, 0x24, 0x00, 0x00, 0x04, 0x2C,
            0x09, 0x01, 0x34, 0x03, 0x00, 0x04, 0x00, 0x14, 0x08, 0x3A, 0x00, 0x02, 0x00, 0x20, 0x2C, 0x08
        ];
        initial.CopyTo(palette);
    }

    public void SoftReset(int phase)
    {
        line = vblankLine;
        frameStarted = oddFrame = false;
        dot = phase;
        if (dot < 0)
        {
            line--;
            dot += 341;
        }
        mask &= 0x18;
        control = layerMask = status = latch = buffer = 0;
        lowDecay = middleDecay = highDecay = DecayCycles;
        previousDisplayAddress = null;
        temporary = fineX = 0;
        fetchedColumns = 0;
        second = nmiSignal = nmiPending = suppressVblank = false;
        spriteCount = 0;
        spritesVisible = false;
    }

    public bool TakeNmi()
    {
        UpdateNmi();
        var pending = nmiPending;
        nmiPending = false;
        return pending;
    }

    private void UpdateNmi()
    {
        var signal = (status & control & 0x80) != 0;
        if (signal && !nmiSignal)
        {
            nmiPending = true;
        }
        nmiSignal = signal;
    }

    public bool Clock(byte? maskWrite)
    {
        var atVblank = false;
        UpdateNmi();
        for (var tick = 0; tick < 3; tick++)
        {
            if (tick == 1 && maskWrite is byte value)
            {
                mask = (byte)((mask & 0xFE) | (value & 1));
            }
            if (tick == 2)
            {
                layerMask = mask;
            }
            if (line == vblankLine && dot == 1)
            {
                if (!suppressVblank)
                {
                    status |= 0x80;
                }
                suppressVblank = false;
            }
            if (line == preRenderLine && dot == 1)
            {
                status = 0;
            }
            if (dot == 1 && line <= 240 && mapper is Mmc5 banks)
            {
                banks.BeginLine(line < 240 && (mask & 0x18) != 0);
            }
            if (line < 240 || line == preRenderLine)
            {
                RenderDot(tick == 0 && previousDisplayAddress.HasValue);
            }
            dot++;
            if (dot == 341 || dot == 340 && ntsc && oddFrame && line == preRenderLine && (mask & 0x18) != 0)
            {
                dot = 0;
                line++;
                if (line > preRenderLine)
                {
                    line = 0;
                    frameStarted = true;
                    oddFrame = !oddFrame;
                }
                else if (line == vblankLine && frameStarted)
                {
                    atVblank = true;
                }
            }
        }
        previousDisplayAddress = null;
        return atVblank;
    }

    public void ClockLatch()
    {
        mapper?.ClockCpu();
        if (--lowDecay == 0)
        {
            latch &= 0xE0;
            lowDecay = DecayCycles;
        }
        if (--middleDecay == 0)
        {
            latch &= 0xDF;
            middleDecay = DecayCycles;
        }
        if (--highDecay == 0)
        {
            latch &= 0x3F;
            highDecay = DecayCycles;
        }
    }

    private int DataAddress
    {
        get
        {
            if ((mask & 0x18) != 0 || fetchedColumns == 0)
            {
                return address;
            }
            return (address & 0x7000) | BackgroundLocation(address, fetchedColumns);
        }
    }

    public byte ReadRegister(int register, bool running)
    {
        switch (register)
        {
            case 2:
                if (running && line == vblankLine && dot == 0)
                {
                    suppressVblank = true;
                }
                middleDecay = highDecay = DecayCycles;
                latch = (byte)((status & 0xE0) | (latch & 0x1F));
                status &= 0x7F;
                second = false;
                break;
            case 4:
                lowDecay = middleDecay = highDecay = DecayCycles;
                latch = ReadSpriteData();
                break;
            case 7:
                lowDecay = middleDecay = DecayCycles;
                var location = DataAddress & 0x3FFF;
                var latchBeforePaletteRead = latch;
                latch = buffer;
                if (location >= 0x3F00)
                {
                    latch = (byte)((latchBeforePaletteRead & 0xC0) | ReadMemory(location));
                    location -= 0x1000;
                }
                else
                {
                    highDecay = DecayCycles;
                }
                buffer = ReadMemory(location);
                AdvanceAddress();
                break;
        }
        return latch;
    }

    private byte ReadSpriteData()
    {
        var scanline = line;
        var position = dot;
        if (position < 2)
        {
            scanline--;
            position += 341;
        }
        if ((mask & 0x18) == 0 || scanline is < 0 or >= 240)
        {
            return sprites[spriteAddress];
        }
        if (position < 66)
        {
            return 0xFF;
        }

        Span<byte> secondary = stackalloc byte[32];
        secondary.Fill(0xFF);
        var next = 0;
        var source = 0;
        var phase = 66;
        while (source < sprites.Length && next < secondary.Length)
        {
            var top = sprites[source];
            secondary[next] = top;
            if (position < phase + 2)
            {
                return top;
            }
            phase += 2;
            if (scanline >= top && scanline - top < SpriteHeight)
            {
                secondary[next + 1] = sprites[source + 1];
                secondary[next + 2] = (byte)(sprites[source + 2] & 0xE3);
                secondary[next + 3] = sprites[source + 3];
                if (position < phase + 6)
                {
                    return secondary[next + 1 + (position - phase) / 2];
                }
                next += 4;
                phase += 6;
            }
            source += 4;
        }

        if (position < 258 && (position & 1) == 0)
        {
            return ReadOverflowData(scanline, source, (position - phase) / 2);
        }
        if (position is >= 258 and < 322)
        {
            var fetch = position - 258;
            return secondary[fetch / 8 * 4 + Math.Min(fetch % 8, 3)];
        }
        return secondary[0];
    }

    private byte ReadOverflowData(int scanline, int source, int remaining)
    {
        while (source < sprites.Length)
        {
            var value = SpriteByte(source);
            if (remaining == 0)
            {
                return value;
            }
            if (scanline < value || scanline - value >= SpriteHeight)
            {
                source += 5;
                remaining--;
                continue;
            }
            remaining--;
            for (var field = 0; field < 3 && source < sprites.Length; field++)
            {
                if (remaining == 0)
                {
                    return SpriteByte(source);
                }
                source++;
                remaining--;
            }
            source &= ~3;
        }
        return sprites[remaining * 4];
    }

    private byte SpriteByte(int source)
    {
        if ((source & 3) == 2)
        {
            return (byte)(sprites[source] & 0xE3);
        }
        return sprites[source];
    }

    public void WriteRegister(int register, byte value)
    {
        latch = value;
        switch (register)
        {
            case 0:
                control = value;
                if (mapper is Mmc5 banks)
                {
                    banks.LargeSprites = (value & 0x20) != 0;
                }
                temporary = (temporary & 0x73FF) | ((value & 3) << 10);
                break;
            case 1:
                if (line < 240 && dot is >= 63 and <= 255 && (mask & 0x18) != 0 && (value & 0x18) == 0)
                {
                    spriteAddress++;
                }
                mask = value;
                break;
            case 3:
                spriteAddress = value;
                break;
            case 4:
                if (!SpriteWritesEnabled)
                {
                    spriteAddress = unchecked((byte)(spriteAddress + 4));
                    break;
                }
                sprites[spriteAddress++] = value;
                break;
            case 5:
                if (!second)
                {
                    temporary = (temporary & 0x7FE0) | (value >> 3);
                    fineX = value & 7;
                }
                else
                {
                    temporary = (temporary & 0x0C1F) | ((value & 0xF8) << 2) | ((value & 7) << 12);
                }
                second = !second;
                break;
            case 6:
                if (!second)
                {
                    temporary = (temporary & 0xFF) | ((value & 0x3F) << 8);
                }
                else
                {
                    temporary = (temporary & 0x7F00) | value;
                    SplitBackground(temporary);
                    previousDisplayAddress = DataAddress;
                    address = temporary;
                    fetchedColumns = 0;
                    DriveAddress();
                }
                second = !second;
                break;
            case 7:
                WriteMemory(DataAddress & 0x3FFF, value);
                AdvanceAddress();
                break;
        }
    }

    private void AdvanceAddress()
    {
        var increment = 1;
        if ((control & 4) != 0)
        {
            increment = 32;
        }
        address = (DataAddress + increment) & 0x7FFF;
        if ((mask & 0x18) == 0)
        {
            fetchedColumns = 0;
        }
        DriveAddress();
    }

    private void DriveAddress()
    {
        if (mapper is Mmc3 && (address & 0x3FFF) >= 0x3F00)
        {
            return;
        }
        if ((mask & 0x18) == 0 || line >= 240 && line < preRenderLine)
        {
            mapper?.DriveA12((address & 0x1000) != 0);
        }
    }

    private int NameIndex(int location)
    {
        if (fourScreen)
        {
            return location & 0xFFF;
        }
        if (mapper?.NamePage((location >> 10) & 3) is int quadrantPage)
        {
            return (location & 0x3FF) | (quadrantPage << 10);
        }
        if (mapper?.SingleScreen is int page)
        {
            return (location & 0x3FF) | (page << 10);
        }
        if (mapper?.Vertical ?? vertical)
        {
            return location & 0x7FF;
        }
        return (location & 0x3FF) | ((location >> 1) & 0x400);
    }

    private int PaletteIndex(int location)
    {
        if ((location & 3) == 0)
        {
            return location & 0x0F;
        }
        return location & 0x1F;
    }

    private byte ReadName(int location)
    {
        if (mapper is OekaKids oeka)
        {
            oeka.ReadName(location);
        }
        if (mapper is Sunsoft4 sunsoft && sunsoft.NameOffset(location) is int offset)
        {
            return patterns[offset];
        }
        var index = NameIndex(location);
        if (index >= 0x800 && mapper is Mmc5 banks)
        {
            return banks.ReadName(index);
        }
        return names[index];
    }

    private byte ReadPattern(int location)
    {
        if (mapper is CnromProtect { Enabled: false } or TxcBoard { Disconnected: true })
        {
            return 1;
        }
        var value = patterns[mapper?.CharacterOffset(location) ?? location];
        if (mapper is Mmc4 latch)
        {
            latch.PatternRead(location);
        }
        return value;
    }

    private byte ReadMemory(int location) => location switch
    {
        < 0x2000 => ReadPattern(location),
        < 0x3F00 => ReadName(location),
        _ => palette[PaletteIndex(location)]
    };

    private void WriteMemory(int location, byte value)
    {
        if (location < 0x2000)
        {
            var offset = mapper?.CharacterOffset(location) ?? location;
            if (offset >= characterRomLength && mapper is not Waixing242 { CharacterWritable: false })
            {
                patterns[offset] = value;
            }
        }
        else if (location < 0x3F00)
        {
            if (mapper is Sunsoft4 sunsoft && sunsoft.NameOffset(location) is not null)
            {
                return;
            }
            var index = NameIndex(location);
            if (index >= 0x800 && mapper is Mmc5 banks)
            {
                banks.WriteName(index, value);
            }
            else
            {
                names[index] = value;
            }
        }
        else
        {
            palette[PaletteIndex(location)] = (byte)(value & 63);
        }
    }
}
