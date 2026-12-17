namespace NesRecompiler.Runtime;

public sealed partial class DendyConsole
{
    internal bool HasHighRam => memory.Mapper is Mmc5;

    internal bool CanFetchExpansionCode(ushort address) => memory.Mapper switch
    {
        Mapper198 => address is >= 0x5000 and < 0x6000,
        Mapper208 { ProtectionEnabled: true } => address is >= 0x5800 and < 0x6000,
        _ => false
    };

    internal int WritableRamOffset(ushort address)
    {
        if (CanFetchProgramRam && memory.Mapper?.RamWritable != false && memory.Mapper is not Mmc3 { InternalRam: true })
        {
            return RamBase + address - 0x6000;
        }
        return -1;
    }

    internal ReadOnlySpan<byte> ExecutableRam => CanFetchProgramRam switch
    {
        true => ProgramRam.AsSpan(RamBase, 8192),
        false => []
    };
}

public sealed partial class RecompiledMachine
{
    public byte CodeByte(int displacement)
    {
        var address = (ushort)(ProgramCounter + displacement);
        if (bus.IsProgramRom(address) || HasRamBytes(address, 1) ||
            address >= 0x8000 && console is DendyConsole { HasHighRam: true } ||
            address < 0x6000 && console is DendyConsole system && system.CanFetchExpansionCode(address))
        {
            return bus.Peek(address);
        }
        throw new InvalidOperationException($"Execution outside PRG at CPU ${address:X4}.");
    }

    public int WritableProgramRamOffset(ushort address) => console switch
    {
        DendyConsole system when address is >= 0x6000 and < 0x8000 => system.WritableRamOffset(address),
        _ => -1
    };

    public ReadOnlySpan<byte> InternalRamFrom(ushort address)
    {
        if (address >= 0x2000)
        {
            return [];
        }
        var offset = address & 0x7FF;
        return bus switch
        {
            DendyConsole system => system.WorkRam[offset..],
            NromBus memory => memory.WorkRam[offset..],
            _ => []
        };
    }

    public ReadOnlySpan<byte> ExecutableRamFrom(ushort address)
    {
        if (address is >= 0x6000 and < 0x8000 && console is DendyConsole system)
        {
            var ram = system.ExecutableRam;
            if (!ram.IsEmpty)
            {
                return ram[(address - 0x6000)..];
            }
        }
        return InternalRamFrom(address);
    }

    public bool MatchesCopy(ushort address, ReadOnlySpan<byte> bytes) => ExecutableRamFrom(address).StartsWith(bytes);

    public void ReportCopy(ushort pc, string match)
    {
        RuleCompleted?.Invoke(new RuleVisit(pc, -1, match, "RAM copy"));
    }

    private bool HasRamBytes(ushort address, int count) => address switch
    {
        < 0x2000 => address + count <= 0x2000,
        >= 0x6000 and < 0x8000 => address + count <= 0x8000 && console is DendyConsole { CanFetchProgramRam: true },
        _ => false
    };

    public ushort? StepRamRoutine()
    {
        var pc = ProgramCounter;
        if (!HasRamBytes(pc, 1))
        {
            throw MissingInstruction();
        }
        if (bus.Peek(pc) is 0x4C or 0x6C)
        {
            JumpThroughRam();
            return null;
        }
        if (SoundPort(pc) is { } port)
        {
            StoreAccumulatorAbsolute(port);
            RuleCompleted?.Invoke(new RuleVisit(pc, -1, $"RAM_{pc:X4}_{port:X4}", "RAM audio write"));
            return port;
        }
        if (pc >= 3 && SoundPort((ushort)(pc - 3)) is not null)
        {
            ReturnFromSubroutine();
            RuleCompleted?.Invoke(new RuleVisit(pc, -1, $"RAM_{pc:X4}", "RAM return"));
            return null;
        }
        throw MissingInstruction();
    }

    private ushort? SoundPort(ushort entry)
    {
        if (!HasRamBytes(entry, 4) || bus.Peek(entry) != 0x8D || bus.Peek((ushort)(entry + 2)) != 0x40 ||
            bus.Peek((ushort)(entry + 3)) != 0x60)
        {
            return null;
        }
        var register = bus.Peek((ushort)(entry + 1));
        return register switch
        {
            <= 0x13 or 0x15 or 0x17 => (ushort)(0x4000 | register),
            _ => null
        };
    }

    public void JumpThroughRam()
    {
        var origin = ProgramCounter;
        if (!HasRamBytes(origin, 3) || bus.Peek(origin) is not (0x4C or 0x6C))
        {
            throw MissingInstruction();
        }
        var operand = (ushort)(bus.Peek((ushort)(origin + 1)) | (bus.Peek((ushort)(origin + 2)) << 8));
        if (bus.Peek(origin) == 0x6C)
        {
            if (operand is >= 0x2000 and < 0x8000 || bus.Peek(IndirectHighAddress(operand)) < 0x80)
            {
                throw MissingInstruction();
            }
            JumpIndirect(operand);
            RuleCompleted?.Invoke(new RuleVisit(ProgramCounter, ProgramOffset(0), $"RAM_{origin:X4}", "RAM indirect jump"));
            return;
        }
        if (operand < 0x8000)
        {
            throw MissingInstruction();
        }
        JumpAbsolute(operand);
        RuleCompleted?.Invoke(new RuleVisit(operand, ProgramOffset(0), $"RAM_{origin:X4}", "RAM jump"));
    }

    public void BranchIfPositive(byte offset) => Branch(0x10, offset, !Negative);
    public void BranchIfNegative(byte offset) => Branch(0x30, offset, Negative);
    public void BranchIfOverflowClear(byte offset) => Branch(0x50, offset, (State.Status & Overflow) == 0);
    public void BranchIfOverflowSet(byte offset) => Branch(0x70, offset, (State.Status & Overflow) != 0);
    public void BranchIfCarryClear(byte offset) => Branch(0x90, offset, (State.Status & Carry) == 0);
    public void BranchIfCarrySet(byte offset) => Branch(0xB0, offset, (State.Status & Carry) != 0);
    public void BranchIfNotEqual(byte offset) => Branch(0xD0, offset, !Zero);
    public void BranchIfNotEqual(byte offset, bool taken) => Branch(0xD0, offset, taken);
    public void BranchIfEqual(byte offset) => Branch(0xF0, offset, Zero);
    public void BranchIfEqual(byte offset, bool taken) => Branch(0xF0, offset, taken);

    private ushort IndirectHighAddress(ushort pointer) => (ushort)((pointer & 0xFF00) | (byte)(pointer + 1));

    public void JumpIndirect(ushort pointer)
    {
        Absolute(0x6C, pointer);
        var low = ReadData(pointer);
        PollIrq();
        var high = ReadData(IndirectHighAddress(pointer));
        State = State with { ProgramCounter = (ushort)((high << 8) | low) };
    }

    public void PushAccumulator()
    {
        Fetch(0x48);
        Read(ProgramCounter);
        PollIrq();
        Push(Accumulator);
    }

    public void PushStatus()
    {
        Fetch(0x08);
        Read(ProgramCounter);
        PollIrq();
        Push((byte)(State.Status | 0x30));
    }

    private void BeginPull(byte opcode)
    {
        Fetch(opcode);
        Read(ProgramCounter);
        Read((ushort)(0x0100 | State.StackPointer));
    }

    public void PullAccumulator()
    {
        BeginPull(0x68);
        PollIrq();
        LoadAccumulator(Pull());
    }

    public void PullStatus()
    {
        BeginPull(0x28);
        PollIrq();
        RestoreStatus();
    }

    private void RestoreStatus()
    {
        var status = Pull();
        State = State with { Status = (byte)((status & 0xEF) | 0x20) };
    }

    public void ReturnFromInterrupt()
    {
        BeginPull(0x40);
        RestoreStatus();
        var low = Pull();
        PollIrq();
        var high = Pull();
        State = State with { ProgramCounter = (ushort)(low | (high << 8)) };
    }

    public void Break()
    {
        Fetch(0);
        Read(ProgramCounter);
        State = State with { ProgramCounter = (ushort)(ProgramCounter + 1) };
        Push((byte)(ProgramCounter >> 8));
        Push((byte)ProgramCounter);
        Push((byte)(State.Status | 0x30));
        SetFlag(InterruptDisable, true);
        var low = Read(0xFFFE);
        var high = ReadData(0xFFFF);
        State = State with { ProgramCounter = (ushort)(low | (high << 8)) };
    }
}
