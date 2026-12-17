namespace NesRecompiler.Runtime;

internal sealed partial class PictureUnit
{
    private readonly byte[] patterns;
    private readonly CartridgeMapper? mapper;
    private readonly byte[] names = new byte[4096];
    private readonly byte[] palette = new byte[32];
    private readonly byte[] sprites = new byte[256];
    private readonly bool writablePatterns;
    private readonly bool fourScreen;
    private readonly bool vertical;
    private byte spriteAddress;
    public byte SpriteAddress => spriteAddress;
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
    private int line = 291;
    private int dot;

    public PictureUnit(NromCartridge cartridge, CartridgeMapper? mapper)
    {
        writablePatterns = cartridge.CharacterRom.IsEmpty;
        this.mapper = mapper;
        patterns = writablePatterns switch
        {
            true => new byte[8192],
            false => cartridge.CharacterRom.ToArray()
        };
        fourScreen = cartridge.FourScreen;
        vertical = cartridge.VerticalMirroring;
    }

    public void DefineCharacters(ReadOnlySpan<byte> source)
    {
        if (writablePatterns || source.Length != patterns.Length)
        {
            throw new InvalidDataException("Expected a complete CHR ROM replacement.");
        }
        source.CopyTo(patterns);
    }

    public byte[] Pixels { get; } = new byte[256 * 240];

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
        line = 291;
        dot = phase;
        if (dot < 0)
        {
            line--;
            dot += 341;
        }
        control = mask = layerMask = status = latch = buffer = 0;
        lowDecay = middleDecay = highDecay = DecayCycles;
        previousDisplayAddress = null;
        temporary = fineX = 0;
        second = nmiSignal = nmiPending = false;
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

    public void Clock(byte? maskWrite)
    {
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
            if (line == 291 && dot == 1)
            {
                status |= 0x80;
            }
            if (line == 311 && dot == 1)
            {
                status = 0;
            }
            if (line < 240 || line == 311)
            {
                RenderDot();
            }
            dot++;
            if (dot == 341)
            {
                dot = 0;
                line++;
                if (line == 312)
                {
                    line = 0;
                }
            }
        }
        previousDisplayAddress = null;
    }

    public void ClockLatch()
    {
        if (mapper is Mmc3 counter)
        {
            counter.ClockCpu();
        }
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

    public byte ReadRegister(int register)
    {
        switch (register)
        {
            case 2:
                middleDecay = highDecay = DecayCycles;
                latch = (byte)((status & 0xE0) | (latch & 0x1F));
                status &= 0x7F;
                second = false;
                break;
            case 4:
                lowDecay = middleDecay = highDecay = DecayCycles;
                latch = sprites[spriteAddress];
                break;
            case 7:
                lowDecay = middleDecay = DecayCycles;
                var location = address & 0x3FFF;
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

    public void WriteRegister(int register, byte value)
    {
        latch = value;
        switch (register)
        {
            case 0:
                control = value;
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
                    previousDisplayAddress = address;
                    address = temporary;
                    DriveAddress();
                }
                second = !second;
                break;
            case 7:
                WriteMemory(address & 0x3FFF, value);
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
        address = (address + increment) & 0x7FFF;
        DriveAddress();
    }

    private void DriveAddress()
    {
        if (mapper is Mmc3 && (address & 0x3FFF) >= 0x3F00)
        {
            return;
        }
        if ((mask & 0x18) == 0 || line is >= 240 and < 311)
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

    private byte ReadMemory(int location) => location switch
    {
        < 0x2000 => patterns[mapper?.CharacterOffset(location) ?? location],
        < 0x3F00 => names[NameIndex(location)],
        _ => palette[PaletteIndex(location)]
    };

    private void WriteMemory(int location, byte value)
    {
        if (location < 0x2000)
        {
            if (writablePatterns)
            {
                patterns[mapper?.CharacterOffset(location) ?? location] = value;
            }
        }
        else if (location < 0x3F00)
        {
            names[NameIndex(location)] = value;
        }
        else
        {
            palette[PaletteIndex(location)] = (byte)(value & 63);
        }
    }
}
