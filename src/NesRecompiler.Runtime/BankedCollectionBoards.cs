namespace NesRecompiler.Runtime;

internal sealed class Bmc51 : BankedMapper
{
    private int bank;
    private int mode = 1;

    public Bmc51(NromCartridge cartridge) : base(cartridge) => Update();

    public override int? LowProgramBank => ((bank << 2) | ((mode & 1) switch
    {
        0 => 0x2F,
        _ => 0x23
    })) % ProgramBankCount8;

    public override bool WriteLow(ushort address, byte value)
    {
        if (address < 0x6000)
        {
            return false;
        }
        mode = ((value >> 3) & 2) | ((value >> 1) & 1);
        Update();
        return true;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        bank = value & 15;
        if (address is >= 0xC000 and < 0xE000)
        {
            mode = ((value >> 3) & 2) | (mode & 1);
        }
        Update();
    }

    private void Update()
    {
        if ((mode & 1) != 0)
        {
            SetProgram32(bank);
        }
        else
        {
            SetProgram16(0, (bank << 1) | (mode >> 1));
            SetProgram16(1, (bank << 1) | 7);
        }
        Mirroring = mode switch { 3 => Mirroring.Horizontal, _ => Mirroring.Vertical };
    }
}

internal sealed class Supervision : BankedMapper
{
    private readonly int menu;
    private readonly int gameBase;
    private int block;
    private int inner;
    private bool enabled;

    public Supervision(NromCartridge cartridge) : base(cartridge)
    {
        menu = Math.Max(0, ProgramBankCount8 / 2 - 2);
        var data = cartridge.ProgramRom.Span;
        if (data.Length >= 32768 && data[^3] is < 0x80 or 0xFF && data[32765] is >= 0x80 and < 0xFF)
        {
            menu = 0;
            gameBase = 2;
        }
        Update();
    }

    public override int? LowProgramBank => (((block << 1) | 15) + gameBase * 2) % ProgramBankCount8;

    public override bool WriteLow(ushort address, byte value)
    {
        if (address < 0x6000)
        {
            return false;
        }
        block = (value & 15) << 3;
        enabled = (value & 16) != 0;
        Mirroring = (value & 32) switch { 0 => Mirroring.Vertical, _ => Mirroring.Horizontal };
        Update();
        return true;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        inner = value & 7;
        Update();
    }

    private void Update()
    {
        if (enabled)
        {
            SetProgram16(0, gameBase + (block | inner));
            SetProgram16(1, gameBase + (block | 7));
        }
        else
        {
            SetProgram16(0, menu);
            SetProgram16(1, menu + 1);
        }
    }
}

internal sealed class Gs2004 : BankedMapper
{
    public Gs2004(NromCartridge cartridge) : base(cartridge) => SetProgram32(7);
    public override int? LowProgramBank => 32 % ProgramBankCount8;
    public override void Write(ushort address, byte value, long cycle) => SetProgram32(value & 7);
}

internal sealed class A65As : BankedMapper
{
    public A65As(NromCartridge cartridge) : base(cartridge) => Write(0x8000, 0, 0);

    public override void Write(ushort address, byte value, long cycle)
    {
        if ((value & 0x40) != 0)
        {
            SetProgram32((value >> 1) & 15);
        }
        else
        {
            var outer = (value & 0x30) >> 1;
            SetProgram16(0, outer | (value & 7));
            SetProgram16(1, outer | 7);
        }
        Mirroring = (value & 0xA8) switch
        {
            >= 0xA0 => Mirroring.ScreenHigh,
            >= 0x80 => Mirroring.ScreenLow,
            0x08 or 0x28 => Mirroring.Horizontal,
            _ => Mirroring.Vertical
        };
    }
}

internal sealed class Bmc289 : BankedMapper
{
    private int inner;
    private int outer;
    private int mode;

    public Bmc289(NromCartridge cartridge) : base(cartridge) => Update();

    public override bool WriteLow(ushort address, byte value)
    {
        if (address < 0x6000)
        {
            return false;
        }
        if ((address & 1) == 0)
        {
            mode = value & 15;
        }
        else
        {
            outer = value;
        }
        Update();
        return true;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        inner = value & 7;
        Update();
    }

    private void Update()
    {
        var bank = outer;
        if ((mode & 4) == 0)
        {
            bank |= inner;
        }
        switch (mode & 3)
        {
            case 0:
                SetProgram16(0, bank);
                SetProgram16(1, bank);
                break;
            case 1:
                SetProgram32(bank >> 1);
                break;
            case 2:
                SetProgram16(0, bank);
                SetProgram16(1, outer | 7);
                break;
        }
        Mirroring = (mode & 8) switch { 0 => Mirroring.Vertical, _ => Mirroring.Horizontal };
    }
}

internal sealed class Bmc314 : BankedMapper
{
    private readonly byte[] registers = [0x80, 0x43, 0, 0];

    public Bmc314(NromCartridge cartridge) : base(cartridge) => Update();

    public override bool WriteLow(ushort address, byte value)
    {
        if (address is < 0x5000 or > 0x5003)
        {
            return false;
        }
        registers[address & 3] = value;
        Update();
        return true;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        registers[3] = value;
        Update();
    }

    private void Update()
    {
        var mode = registers[0];
        var pair = registers[1] & 31;
        var bank = (pair << 1) | ((registers[1] >> 6) & 1);
        if ((mode & 128) == 0)
        {
            SetProgram16(1, bank);
        }
        else if ((registers[1] & 128) != 0)
        {
            SetProgram32(pair);
        }
        else
        {
            SetProgram16(0, bank);
            SetProgram16(1, bank);
        }
        Mirroring = (mode & 32) switch { 0 => Mirroring.Vertical, _ => Mirroring.Horizontal };
        SetCharacter8((registers[2] << 2) | ((mode >> 1) & 3));
    }
}

internal sealed class Bmc331 : BankedMapper
{
    private int lower;
    private int upper;
    private int mode;

    public Bmc331(NromCartridge cartridge) : base(cartridge) => Update();

    public override void Write(ushort address, byte value, long cycle)
    {
        switch (address & 0xE000)
        {
            case 0xA000:
                lower = value;
                break;
            case 0xC000:
                upper = value;
                break;
            case 0xE000:
                mode = value;
                break;
        }
        Update();
    }

    private void Update()
    {
        var group = (mode & 3) << 3;
        SetCharacter4(0, (lower >> 3) | (group << 2));
        SetCharacter4(1, (upper >> 3) | (group << 2));
        var bank = group | (lower & 7);
        if ((mode & 8) != 0)
        {
            SetProgram32(bank >> 1);
        }
        else
        {
            SetProgram16(0, bank);
            SetProgram16(1, group | 7);
        }
        Mirroring = (mode & 4) switch { 0 => Mirroring.Vertical, _ => Mirroring.Horizontal };
    }
}
