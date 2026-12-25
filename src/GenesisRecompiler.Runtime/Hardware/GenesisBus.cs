using System.Buffers.Binary;
using GenesisRecompiler.Runtime.Video;

namespace GenesisRecompiler.Runtime.Hardware;

public sealed class GenesisBus : IZ80Bus
{
    private const uint SaveSwitch = 0xA130F1;
    private const uint VersionRegister = 0xA10001;
    private readonly byte[] cartridge;
    private readonly bool pairedRegisterBanks;
    private byte[]? expansionRam;
    internal CartridgeBanks Banks { get; }
    private readonly CartridgeRegisters registers;
    private readonly CdProgramMemory? cdMemory;
    private readonly SerialSaveMemory? serialSave;
    private uint z80Bank;
    private bool busRequested;
    private bool resetReleased;
    private bool soundBankReading;
    private bool soundBankWriting;

    public GenesisBus(byte[] cartridge, VideoClock clock, IVideoPorts video)
        : this(new GenesisCartridge(cartridge), clock, video)
    {
    }

    public GenesisBus(GenesisCartridge cartridge, VideoClock clock, IVideoPorts video)
    {
        this.cartridge = cartridge.Bytes;
        registers = new CartridgeRegisters(this.cartridge);
        if (this.cartridge.Length == 0x20000 && this.cartridge.AsSpan(0x180, 3).SequenceEqual("BR "u8))
        {
            cdMemory = new CdProgramMemory();
        }
        Banks = new CartridgeBanks(this.cartridge);
        pairedRegisterBanks = cartridge.HasPairedRegisterBanks();
        Clock = clock;
        Video = video;
        Region = new GenesisRegionReader().Read(this.cartridge);
        if (this.cartridge.Length >= 0x1BC && this.cartridge[0x1B0] == 'R' && this.cartridge[0x1B1] == 'A')
        {
            SramStart = BinaryPrimitives.ReadUInt32BigEndian(this.cartridge.AsSpan(0x1B4));
            SramEnd = BinaryPrimitives.ReadUInt32BigEndian(this.cartridge.AsSpan(0x1B8));
            if (SramStart == 0x200001 && SramEnd == SramStart && SramStart >= this.cartridge.Length
                && BinaryPrimitives.ReadUInt16BigEndian(this.cartridge.AsSpan(0x1B2)) == 0xE840)
            {
                serialSave = new SerialSaveMemory(Sram);
            }
        }
        else if (this.cartridge.Length <= 0x200000)
        {
            SramStart = 0x200000;
            SramEnd = 0x20FFFF;
            Array.Fill(Sram, (byte)0xFF);
        }
    }

    internal byte[] Cartridge => cartridge;
    public GenesisRegion Region { get; }

    public byte[] Ram { get; } = new byte[65536];
    public byte[] Z80Ram { get; } = new byte[8192];
    public byte[] Sram { get; } = new byte[65536];
    private bool SaveBehindCartridge => serialSave is null && SramEnd > SramStart && SramStart < cartridge.Length;
    public bool HasSaveMemory => serialSave is not null || SramEnd > SramStart;
    public uint SramStart { get; }
    public uint SramEnd { get; }
    public VideoClock Clock { get; }
    public IVideoPorts Video { get; internal set; }
    public SoundPortAdapter Sound { get; } = new();
    public ControllerPorts Controllers { get; } = new();
    private bool soundWordWriting;
    private bool saveSelected;
    private bool saveProtected;

    internal Z80Programs? Programs { get; set; }
    public bool Z80Running => resetReleased && busRequested is false;
    public bool Z80ResetReleased => resetReleased;
    public bool Z80BusRequested => busRequested;
    public Action? Z80Reset { get; set; }
    public Action? Z80Resumed { get; set; }
    public Action? SynchronizeZ80 { get; set; }
    public Action<int>? InterruptAcknowledged { get; set; }
    public long AdditionalMasterCycles { get; set; }

    public SoundWriteCounts SoundWrites { get; } = new();
    public Action<GenesisPortWrite>? PortWritten { get; set; }
    public Action<GenesisPortWrite>? SoundWritten { get; set; }
    public Action<uint, ushort, long>? VdpPortWritten { get; set; }
    public Action<int>? MainBusWait { get; set; }
    internal Func<ushort>? BusRequestPrefetch { get; set; }
    public Func<ushort>? ReadPrefetchedWord { get; set; }
    public Action? HaltMainProcessor { get; set; }
    public long SoundMasterCycles { get; set; }
    public int SoundAccessCycles { get; set; }
    public long FrameStart { get; set; }
    public int InstructionMasterCycles { get; set; }

    internal bool IsExpansionRam(uint address)
    {
        return address is >= 0x420000 and < 0x430000 && cartridge.Length == 0x20000;
    }

    private bool IsSavePage(uint address)
    {
        return (address & 0xFF0000) == (SramStart & 0xFF0000);
    }

    public byte ReadByte(uint address, M68000AccessKind kind, bool supervisor)
    {
        address &= 0xFFFFFF;
        if (saveSelected && IsSavePage(address))
        {
            return Sram[address & 0xFFFF];
        }
        var mapped = Banks.Translate(address);
        if (mapped < cartridge.Length)
        {
            return cartridge[mapped];
        }
        if (cdMemory?.Read(address) is { } cdValue)
        {
            return cdValue;
        }
        if (IsExpansionRam(address) && expansionRam is not null)
        {
            return expansionRam[address & 0xFFFF];
        }
        if (address >= 0xE00000)
        {
            return Ram[address & 0xFFFF];
        }
        if ((address & 0xFF0000) == (SramStart & 0xFF0000) && SramEnd > 0)
        {
            if (serialSave is not null)
            {
                if (address == SramStart)
                {
                    return serialSave.Read();
                }
                return 0xFF;
            }
            return Sram[address & 0xFFFF];
        }
        if (cartridge.Length is 0x200000 && address < 0x400000)
        {
            return cartridge[address & 0x1FFFFF];
        }
        if ((address & 0xFF0000) == 0xA00000)
        {
            if (busRequested && resetReleased)
            {
                AdditionalMasterCycles += 7;
                if ((address & 0x6000) == 0x4000)
                {
                    return Sound.ReadStatus((int)(address & 3), Clock.MasterCycles);
                }
                return ReadMemory((ushort)(address & 0x7FFF));
            }
            if (soundBankReading is false && kind is M68000AccessKind.Read)
            {
                var prefetched = ReadPrefetchedWord?.Invoke() ?? 0;
                if ((address & 1) == 0)
                {
                    return (byte)(prefetched >> 8);
                }
                return (byte)prefetched;
            }
            return 0xFF;
        }
        if (address is VersionRegister)
        {
            if (cdMemory is not null)
            {
                return (byte)(Region.VersionRegister & ~0x20);
            }
            return Region.VersionRegister;
        }
        if (address is >= ControllerPorts.FirstRegister and < ControllerPorts.RegisterEnd)
        {
            return Controllers.Read(address);
        }
        if ((address & 0xFFFF00) == 0xA11100)
        {
            var word = ReadWord(address & 0xFFFFFE, kind, supervisor);
            if ((address & 1) == 0)
            {
                return (byte)(word >> 8);
            }
            return (byte)word;
        }
        if ((address & 0xE700E0) == 0xC00000)
        {
            var word = ReadWord(address & 0xFFFFFE, kind, supervisor);
            if ((address & 1) == 0)
            {
                return (byte)(word >> 8);
            }
            return (byte)word;
        }
        var bank = address >> 16;
        if (pairedRegisterBanks && bank is >= 0x48 and < 0x50)
        {
            return bank switch
            {
                < 0x4C => 0xAA,
                _ => 0xF0
            };
        }

        if (kind is M68000AccessKind.Read && bank is >= 0x40 and < 0x80)
        {
            if (registers.Read(address) is { } value)
            {
                return value;
            }
            if (soundBankReading)
            {
                return 0xFF;
            }
            var prefetched = ReadPrefetchedWord?.Invoke() ?? 0;
            if ((address & 1) == 0)
            {
                return (byte)(prefetched >> 8);
            }
            return (byte)prefetched;
        }
        if (soundBankReading is false && kind is M68000AccessKind.Read &&
            bank is >= 0x80 and < 0xE0 and not (0xA0 or 0xA1 or 0xC0 or 0xC8 or 0xD0 or 0xD8))
        {
            HaltMainProcessor?.Invoke();
            var prefetched = ReadPrefetchedWord?.Invoke() ?? 0;
            if ((address & 1) == 0)
            {
                return (byte)(prefetched >> 8);
            }
            return (byte)prefetched;
        }
        return 0xFF;
    }

    public ushort ReadWord(uint address, M68000AccessKind kind, bool supervisor)
    {
        if (registers.IsWordLatch(address))
        {
            return registers.ReadWord(address);
        }
        if ((address & 0xFFFF00) == 0xA11100)
        {
            var value = ReadPrefetchedWord?.Invoke() ?? BusRequestPrefetch?.Invoke() ?? 0;
            if (busRequested && resetReleased)
            {
                return (ushort)(value & 0xFEFF);
            }
            return (ushort)(value | 0x100);
        }
        if ((address & 0xFF0000) == 0xA00000)
        {
            return (ushort)(ReadByte(address, kind, supervisor) * 0x101);
        }
        if ((address & 0xE700E0) == 0xC00000)
        {
            return (address & 0x1C) switch
            {
                0 => Video.ReadData(),
                4 => (ushort)((Video.ReadStatus(InstructionMasterCycles) & 0x03FF) | ((ReadPrefetchedWord?.Invoke() ?? 0) & 0xFC00)),
                8 or 12 => Video.ReadCounter(),
                _ => 0
            };
        }
        return (ushort)((ReadByte(address, kind, supervisor) << 8) | ReadByte(address + 1, kind, supervisor));
    }

    public void WriteByte(uint address, byte value, M68000AccessKind kind, bool supervisor)
    {
        RejectUnobservedWrite(kind);
        address &= 0xFFFFFF;
        cdMemory?.Write(address, value);
        if (IsExpansionRam(address))
        {
            expansionRam ??= new byte[65536];
            expansionRam[address & 0xFFFF] = value;
            return;
        }
        if (address == SaveSwitch && SaveBehindCartridge)
        {
            saveSelected = (value & 1) != 0;
            saveProtected = (value & 2) != 0;
            return;
        }
        if (SaveBehindCartridge && IsSavePage(address) && (saveSelected is false || saveProtected))
        {
            return;
        }
        if (address is >= 0x400000 and < 0x800000 or >= 0xA130F3 and <= 0xA130FF)
        {
            Banks.Write(address, value);
        }
        if (address is >= 0x400000 and < 0x700000 && address >= cartridge.Length)
        {
            registers.Write(address, value);
            return;
        }
        if (soundWordWriting is false)
        {
            ReportSoundWrite(address, 1, value);
        }
        if (address >= 0xE00000)
        {
            Ram[address & 0xFFFF] = value;
            return;
        }
        if ((address & 0xFF0000) == (SramStart & 0xFF0000) && SramEnd > 0)
        {
            if (serialSave is not null)
            {
                if (address == SramStart)
                {
                    serialSave.Write(value);
                }
                return;
            }
            Sram[address & 0xFFFF] = value;
            return;
        }
        if ((address & 0xFF0000) == 0xA00000)
        {
            if (busRequested && resetReleased)
            {
                AdditionalMasterCycles += 7;
                if ((address & 0x6000) == 0x4000)
                {
                    WriteFm((int)(address & 3), value, false, Clock.MasterCycles);
                    return;
                }
                WriteSoundMemory((ushort)(address & 0x7FFF), value, false);
            }
            return;
        }
        if (address is >= ControllerPorts.FirstRegister and < ControllerPorts.RegisterEnd)
        {
            Controllers.Write(address, value);
            return;
        }
        if ((address & 0xFFFF00) == 0xA11100 && (address & 1) == 0)
        {
            SynchronizeZ80?.Invoke();
            if ((value & 1) == 0 && busRequested && resetReleased)
            {
                Z80Resumed?.Invoke();
            }
            busRequested = (value & 1) != 0;
            return;
        }
        if ((address & 0xFFFF00) == 0xA11200 && (address & 1) == 0)
        {
            SynchronizeZ80?.Invoke();
            var released = (value & 1) != 0;
            if (released && resetReleased is false)
            {
                if (Programs is not null)
                {
                    Programs.Resets++;
                }
                Z80Reset?.Invoke();
                Sound.Reset(Clock.MasterCycles);
                if (busRequested is false)
                {
                    Z80Resumed?.Invoke();
                }
            }
            else if (released is false)
            {
                Sound.Reset(Clock.MasterCycles);
            }
            resetReleased = released;
            return;
        }
        if ((address & 0xE700E0) == 0xC00000)
        {
            if ((address & 0x1C) is 0x10 or 0x14)
            {
                if ((address & 1) != 0)
                {
                    WritePsg(value, soundBankWriting);
                }
                return;
            }
            WriteWord(address & 0xFFFFFE, (ushort)(value * 0x101), kind, supervisor);
        }
    }

    internal void WriteMainFm(int port, byte value)
    {
        if (busRequested && resetReleased)
        {
            AdditionalMasterCycles += 7;
            SoundWrites.Typed++;
            WriteFm(port, value, false, Clock.MasterCycles);
        }
    }

    private void WriteFm(int port, byte value, bool fromSoundProcessor, long clock)
    {
        PortWritten?.Invoke(new GenesisPortWrite("YM", SoundPorts.FmAddress + (uint)port, 1, value));
        SoundWrites.Fm(port, value, fromSoundProcessor);
        if (fromSoundProcessor)
        {
            Programs?.Fm(port, Sound.SelectedRegister);
        }
        Sound.WriteFm(port, value, clock);
    }

    internal void WritePsg(byte value, bool fromSoundProcessor)
    {
        PortWritten?.Invoke(new GenesisPortWrite("PSG", SoundPorts.Psg, 1, value));
        if (fromSoundProcessor)
        {
            Programs?.Access(Z80Access.Psg);
        }
        SoundWrites.Psg(fromSoundProcessor);
        Sound.WritePsg(value);
    }

    public void WriteWord(uint address, ushort value, M68000AccessKind kind, bool supervisor)
    {
        RejectUnobservedWrite(kind);
        if (registers.IsWordLatch(address))
        {
            registers.WriteWord(address, value);
            return;
        }
        if (ReportSoundWrite(address & 0xFFFFFF, 2, value))
        {
            soundWordWriting = true;
            try
            {
                WriteWordBytes(address, value, kind, supervisor);
            }
            finally
            {
                soundWordWriting = false;
            }
            return;
        }
        if ((address & 0xE700E0) == 0xC00000)
        {
            VdpPortWritten?.Invoke(address, value, Clock.MasterCycles);
            switch (address & 0x1C)
            {
                case 0:
                {
                    PortWritten?.Invoke(new GenesisPortWrite("VDP", address, 2, value));
                    Video.WriteData(value);
                    break;
                }
                case 4:
                {
                    PortWritten?.Invoke(new GenesisPortWrite("VDP", address, 2, value));
                    Video.WriteControl(value);
                    break;
                }
                case 0x10:
                case 0x14:
                {
                    WritePsg((byte)value, soundBankWriting);
                    break;
                }
            }
            return;
        }
        WriteWordBytes(address, value, kind, supervisor);
    }

    private void WriteWordBytes(uint address, ushort value, M68000AccessKind kind, bool supervisor)
    {
        if ((address & 0xFF0000) == 0xA00000)
        {
            WriteByte(address, (byte)(value >> 8), kind, supervisor);
            return;
        }
        WriteByte(address, (byte)(value >> 8), kind, supervisor);
        WriteByte(address + 1, (byte)value, kind, supervisor);
    }

    private bool ReportSoundWrite(uint address, int width, ushort value)
    {
        var device = address switch
        {
            >= 0xA00000 and < 0xA02000 => "Z80 RAM",
            0xA11100 or 0xA11101 => "Z80 BUS",
            _ => ""
        };
        if (device == "")
        {
            return false;
        }
        SoundWritten?.Invoke(new GenesisPortWrite(device, address, width, value));
        return true;
    }


    public void ResetDevices()
    {
        resetReleased = false;
        busRequested = false;
        z80Bank = 0;
    }

    private void RejectUnobservedWrite(M68000AccessKind kind)
    {
        if (kind is M68000AccessKind.ReadModifyWrite)
        {
            throw new NotSupportedException("TAS memory writeback on the Genesis bus is not supported yet");
        }
    }

    public void AcknowledgeInterrupt(int level)
    {
        InterruptAcknowledged?.Invoke(level);
    }

    public byte ReadMemory(ushort address)
    {
        if (address < 0x4000)
        {
            Programs?.RamRead(address & 0x1FFF);
            return Z80Ram[address & 0x1FFF];
        }
        if (address < 0x6000)
        {
            return Sound.ReadStatus(address & 3, FrameStart + SoundMasterCycles + SoundAccessCycles * 15L);
        }
        if (address >= 0x8000)
        {
            RequestMainBus();
            var bankAddress = z80Bank | (uint)(address & 0x7FFF);
            Programs?.BankRead(bankAddress);
            soundBankReading = true;
            try
            {
                return ReadByte(bankAddress, M68000AccessKind.Read, true);
            }
            finally
            {
                soundBankReading = false;
            }
        }
        return 0;
    }

    public void WriteMemory(ushort address, byte value)
    {
        WriteSoundMemory(address, value, true);
    }

    private void WriteSoundMemory(ushort address, byte value, bool fromSoundProcessor)
    {
        if (address < 0x4000)
        {
            if (fromSoundProcessor is false)
            {
                SoundWrites.Z80Ram();
            }

            Programs?.Written(address & 0x1FFF, fromSoundProcessor);
            Z80Ram[address & 0x1FFF] = value;
        }
        else if (address < 0x6000)
        {
            WriteFm(address & 3, value, fromSoundProcessor, FrameStart + SoundMasterCycles + SoundAccessCycles * 15L);
        }
        else if ((address & 0xFF00) == 0x6000)
        {
            z80Bank = ((z80Bank >> 1) | ((uint)(value & 1) << 23)) & 0xFF8000;
        }
        else if (address >= 0x8000)
        {
            RequestMainBus();
            soundBankWriting = fromSoundProcessor;
            try
            {
                WriteByte(z80Bank | (uint)(address & 0x7FFF), value, M68000AccessKind.Write, true);
            }
            finally
            {
                soundBankWriting = false;
            }
        }
        else if ((address & 0xFF19) == 0x7F11)
        {
            RequestMainBus();
            WritePsg(value, fromSoundProcessor);
        }
    }

    private void RequestMainBus()
    {
        MainBusWait?.Invoke((int)(((SoundMasterCycles + SoundAccessCycles * 15L) % 7 + 72) / 7 * 7));
        SoundMasterCycles += 45;
    }

    public byte ReadPort(ushort address) => 0xFF;
    public void WritePort(ushort address, byte value)
    {
    }
    public byte AcknowledgeInterrupt() => 0xFF;
    public void ReturnFromInterrupt()
    {
    }
}
