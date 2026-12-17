namespace NesRecompiler.Runtime;

internal sealed class D1038 : BankedMapper
{
    private bool switches;

    public D1038(NromCartridge cartridge) : base(cartridge) => Write(0x8000, 0, 0);

    public override bool MapsProgram(ushort address) => !switches;
    public override byte ReadHigh(ushort address, byte openBus) => 0;

    public override void Write(ushort address, byte value, long cycle)
    {
        var bank = (address >> 4) & 7;
        if ((address & 0x80) != 0)
        {
            SetProgram16(0, bank);
            SetProgram16(1, bank);
        }
        else
        {
            SetProgram32(bank >> 1);
        }
        SetCharacter8(address & 7);
        Mirroring = (address & 8) switch { 0 => Mirroring.Vertical, _ => Mirroring.Horizontal };
        switches = (address & 0x100) != 0;
    }
}

internal sealed class Bmc235 : BankedMapper
{
    private bool disconnected;

    public Bmc235(NromCartridge cartridge) : base(cartridge) => SetProgram32(0);

    public override bool MapsProgram(ushort address) => !disconnected;

    public override void Write(ushort address, byte value, long cycle)
    {
        Mirroring = (address & 0x2400) switch
        {
            0 => Mirroring.Vertical,
            0x2000 => Mirroring.Horizontal,
            _ => Mirroring.ScreenLow
        };
        var chip = (address >> 8) & 3;
        var outer = (ProgramBankCount8 / 2, chip) switch
        {
            (_, 0) => 0,
            (64, _) => -1,
            (128 or 256, 2) => 32,
            (256, 3) => 64,
            (128 or 256, _) => -1,
            _ => chip << 5
        };
        disconnected = outer < 0;
        if (disconnected)
        {
            return;
        }
        var bank = outer | (address & 31);
        if ((address & 0x800) == 0)
        {
            SetProgram32(bank);
            return;
        }
        bank = (bank << 1) | ((address >> 12) & 1);
        SetProgram16(0, bank);
        SetProgram16(1, bank);
    }
}

internal sealed class T262 : BankedMapper
{
    private bool locked;
    private int outer;
    private bool repeat;
    private bool paired;

    public T262(NromCartridge cartridge) : base(cartridge) => SetProgram16(1, 7);

    public override void Write(ushort address, byte value, long cycle)
    {
        if (!locked)
        {
            outer = ((address & 0x60) >> 2) | ((address & 0x100) >> 3);
            repeat = (address & 0x80) != 0;
            paired = (address & 1) != 0;
            locked = (address & 0x2000) != 0;
            Mirroring = (address & 2) switch { 0 => Mirroring.Vertical, _ => Mirroring.Horizontal };
        }
        var bank = outer | (value & 7);
        var upper = repeat switch { true => bank, false => outer | 7 };
        if (paired)
        {
            bank &= ~1;
            upper |= 1;
        }
        SetProgram16(0, bank);
        SetProgram16(1, upper);
    }
}

internal sealed class Bs5 : BankedMapper
{
    public Bs5(NromCartridge cartridge) : base(cartridge)
    {
        for (var slot = 0; slot < 4; slot++)
        {
            SetProgram8(slot, -1);
            SetCharacter2(slot, -1);
        }
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        var slot = (address >> 10) & 3;
        switch (address & 0xF000)
        {
            case 0x8000:
                SetCharacter2(slot, address & 31);
                break;
            case 0xA000 when (address & 0x10) != 0:
                SetProgram8(slot, address & 15);
                break;
        }
    }
}

internal sealed class Bmc236 : BankedMapper
{
    private int outer;
    private int inner;
    private int mode;

    public Bmc236(NromCartridge cartridge) : base(cartridge) => SetProgram16(1, 7);

    public override int ProgramOffset(ushort address)
    {
        if (mode == 0x10)
        {
            address &= 0xFFF0;
        }
        return base.ProgramOffset(address);
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        if (address >= 0xC000)
        {
            inner = address & 7;
            mode = address & 0x30;
        }
        else
        {
            Mirroring = (address & 0x20) switch { 0 => Mirroring.Vertical, _ => Mirroring.Horizontal };
            if (Cartridge.CharacterRom.IsEmpty)
            {
                outer = (address & 3) << 3;
            }
            else
            {
                SetCharacter8(address & 7);
            }
        }
        var bank = outer | inner;
        if (mode == 0x20)
        {
            SetProgram32(bank >> 1);
            return;
        }
        SetProgram16(0, bank);
        SetProgram16(1, mode switch { 0x30 => bank, _ => outer | 7 });
    }
}

internal sealed class Bmc63 : BankedMapper
{
    private bool disconnected;

    public Bmc63(NromCartridge cartridge) : base(cartridge) => Write(0x8000, 0, 0);

    public override bool MapsProgram(ushort address) => !disconnected || address >= 0xC000;

    public override void Write(ushort address, byte value, long cycle)
    {
        disconnected = (address & 0x300) == 0x300;
        var bank = (address >> 2) & 0xFE;
        if ((address & 2) != 0)
        {
            SetProgram32(bank >> 1);
        }
        else
        {
            bank |= (address >> 2) & 1;
            SetProgram16(0, bank);
            SetProgram16(1, bank);
        }
        if ((address & 0x800) != 0)
        {
            var last = (address & 6) switch { 0 => 1, _ => 3 };
            SetProgram8(3, (address & 0x7C) | last);
        }
        Mirroring = (address & 1) switch { 0 => Mirroring.Vertical, _ => Mirroring.Horizontal };
    }
}

internal sealed class CollectionLatch : BankedMapper
{
    public CollectionLatch(NromCartridge cartridge) : base(cartridge) => Write(0x8000, 0, 0);

    public override void Write(ushort address, byte value, long cycle)
    {
        switch (Cartridge.MapperNumber)
        {
            case 261:
                Select((address >> 6) & 0x3FE, (address & 0x40) == 0, address >> 5);
                SetCharacter8(address & 15);
                Mirroring = (address & 16) switch { 0 => Mirroring.Vertical, _ => Mirroring.Horizontal };
                break;
            case 288:
                SetProgram32((address >> 3) & 3);
                SetCharacter8(address & 7);
                Mirroring = (address & 32) switch { 0 => Mirroring.Vertical, _ => Mirroring.Horizontal };
                break;
            case 290:
                Select((address >> 10) & 30, (address & 0x80) != 0, address >> 6);
                SetCharacter8(((address & 0x300) >> 5) | (address & 7));
                Mirroring = (address & 0x400) switch { 0 => Mirroring.Vertical, _ => Mirroring.Horizontal };
                break;
            case 300:
                var bank = (value >> 2) & 7;
                SetProgram16(0, bank);
                SetProgram16(1, bank);
                SetCharacter8(bank);
                Mirroring = (value & 1) switch { 0 => Mirroring.Vertical, _ => Mirroring.Horizontal };
                break;
        }
    }

    private void Select(int pair, bool repeated, int half)
    {
        if (repeated)
        {
            SetProgram16(0, pair | (half & 1));
            SetProgram16(1, pair | (half & 1));
        }
        else
        {
            SetProgram32(pair >> 1);
        }
    }
}
