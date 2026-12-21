using NesRecompiler.Decoding;
using NesRecompiler.Runtime;

namespace NesRecompiler.Splitting;

internal sealed class MenuHandoff
{
    public const int RegisterLimit = 64;
    private readonly MenuCheckpoint registers;
    private readonly List<BusAccess> bootWrites = [];
    private readonly byte[] workRam;
    private readonly byte[] programRam;
    private readonly HashSet<int> initialized = [];
    private readonly SortedDictionary<ushort, byte> inputs = [];
    private readonly DendyConsole console;
    private readonly int[] programPages = new int[4];
    private readonly int[] characterPages = new int[8];
    private readonly int programRamBank;
    private bool switched;

    public CartridgeMapper Mapper { get; }
    public CpuState Cpu { get; }
    public byte? FrameCounterMode { get; }
    public int VectorBank { get; }
    public byte[] Characters { get; } = new byte[8192];
    public bool UsesCharacterRam { get; }
    public bool LoadedPatterns { get; }
    public IReadOnlyList<BusAccess> LaunchRegisters { get; }
    public IReadOnlyList<BusAccess> BootWrites => bootWrites;
    public bool Switched => switched;

    public MenuHandoff(DendyConsole console, ReadOnlySpan<byte> menuPatterns, IReadOnlyList<BusAccess> launchRegisters)
    {
        this.console = console;
        LaunchRegisters = launchRegisters.ToArray();
        Mapper = console.Mapper!;
        registers = new MenuCheckpoint(Mapper);
        Cpu = console.Cpu.State;
        FrameCounterMode = console.FrameCounterMode;
        workRam = console.WorkRam.ToArray();
        programRam = console.ProgramRam.ToArray();
        programRamBank = Mapper.RamBank;
        VectorBank = Mapper.ProgramOffset(0xFFFC);
        for (var page = 0; page < programPages.Length; page++)
        {
            programPages[page] = Mapper.ProgramOffset((ushort)(0x8000 + 8192 * page));
        }
        UsesCharacterRam = console.Picture.CharacterRomLength == 0;
        LoadedPatterns = UsesCharacterRam && !menuPatterns.SequenceEqual(console.Picture.Patterns);
        for (var address = 0; address < Characters.Length; address += 1024)
        {
            var offset = Mapper.CharacterOffset(address);
            characterPages[address / 1024] = offset;
            if (offset < 0 || offset > console.Picture.Patterns.Length - 1024 ||
                Mapper.CharacterOffset(address + 1023) != offset + 1023)
            {
                throw new InvalidDataException("Nonlinear graphics bank at handover.");
            }
            console.Picture.Patterns.Slice(offset, 1024).CopyTo(Characters.AsSpan(address));
        }
    }

    public void ObserveBoot(Action run, IEnumerable<ushort> arguments)
    {
        console.Cpu.BusAccessed += Observe;
        console.Cpu.DataRead += Read;
        console.Cpu.StackPulled += Read;
        try
        {
            run();
        }
        finally
        {
            console.Cpu.BusAccessed -= Observe;
            console.Cpu.DataRead -= Read;
            console.Cpu.StackPulled -= Read;
            registers.Restore();
        }
        foreach (var address in arguments)
        {
            if (address >= 0x6000 || (address & 0x700) != 0x100)
            {
                Read(address);
            }
        }
    }

    public void KeepStackRoutine(NromCartridge cartridge, IReadOnlyDictionary<ushort, ushort> stores)
    {
        if (stores.Count == 0)
        {
            return;
        }
        var decoder = new InstructionDecoder(cartridge);
        foreach (var offset in programPages)
        {
            if (offset < 0 || offset > cartridge.ProgramRom.Length - 8192)
            {
                continue;
            }
            var page = cartridge.ProgramRom.Span.Slice(offset, 8192);
            for (var index = 0; index + 2 < page.Length; index++)
            {
                if (page[index] is not (0x20 or 0x4C) || page[index + 2] != 1)
                {
                    continue;
                }
                var target = (ushort)(0x100 | page[index + 1]);
                if (!stores.TryGetValue(target, out var copy) ||
                    !stores.TryGetValue((ushort)(target + 1), out var next) || next != copy ||
                    !ReadsArgument(target, copy))
                {
                    continue;
                }
                foreach (var address in stores.Keys)
                {
                    Read(address);
                }
                return;
            }
        }

        bool ReadsArgument(ushort address, ushort copy)
        {
            while (stores.TryGetValue(address, out var source) && source == copy)
            {
                var instruction = decoder.DecodeCopy(address, address, workRam);
                if (instruction is null || instruction.Operation is Operation.Break or Operation.JumpAbsolute or
                    Operation.JumpIndirect or Operation.ReturnFromSubroutine or Operation.ReturnFromInterrupt)
                {
                    return false;
                }
                if (instruction.Mode == AddressMode.Absolute && instruction.Operation is not
                    (Operation.StoreAccumulatorAbsolute or Operation.StoreX or Operation.StoreY or
                     Operation.StoreAccumulatorAndX or Operation.JumpToSubroutine) &&
                    stores.TryGetValue(instruction.Operand, out var writer) && writer != copy)
                {
                    return true;
                }
                address = instruction.NextAddress;
            }
            return false;
        }
    }

    private void Observe(BusAccess access)
    {
        var address = access.Address;
        if (access.Kind == BusAccessKind.Write)
        {
            if (address >= 0x4020)
            {
                if (address is < 0x6000 or >= 0x8000 && bootWrites.Count <= RegisterLimit)
                {
                    bootWrites.Add(access);
                }
                switched = switched || MappingChanged();
            }
            if (RamAddress(ref address))
            {
                initialized.Add(address);
            }
        }
        else if (address < 0x8000 && address == console.Cpu.ProgramCounter)
        {
            Read(address);
        }
    }

    private bool MappingChanged()
    {
        for (var page = 0; page < programPages.Length; page++)
        {
            if (programPages[page] != Mapper.ProgramOffset((ushort)(0x8000 + 8192 * page)))
            {
                return true;
            }
        }
        for (var page = 0; page < characterPages.Length; page++)
        {
            if (characterPages[page] != Mapper.CharacterOffset(1024 * page))
            {
                return true;
            }
        }
        return false;
    }

    private bool RamAddress(ref ushort address)
    {
        if (address < 0x2000)
        {
            address &= 0x7FF;
            return true;
        }
        return address is >= 0x6000 and < 0x8000 && programRam.Length > 0 && Mapper.RamEnabled &&
            Mapper.RamBank == programRamBank && !console.IsProgramRom(address);
    }

    private void Read(ushort address)
    {
        if (!RamAddress(ref address) || !initialized.Add(address))
        {
            return;
        }
        var value = address switch
        {
            < 0x800 => workRam[address],
            _ => programRam[(programRamBank * 8192 + address - 0x6000) % programRam.Length]
        };
        if (value != 0 || address == (0x100 | Cpu.StackPointer))
        {
            inputs.Add(address, value);
        }
    }

    public byte[] Start(byte[] game, List<byte> setup)
    {
        if (inputs.Keys.Any(address => address is >= 0x7000 and < 0x7200))
        {
            throw new InvalidDataException("The game uses the startup area.");
        }
        var stack = (ushort)(0x100 | Cpu.StackPointer);
        var addresses = inputs.Keys.Where(address => address != stack).ToArray();
        for (var index = 0; index < addresses.Length;)
        {
            var address = addresses[index];
            var end = index + 1;
            while (end < addresses.Length && addresses[end] - addresses[end - 1] <= 3 &&
                addresses[end] - address < 256)
            {
                end++;
            }
            var count = addresses[end - 1] - address + 1;
            if (end - index >= 6 && count + 16 < (end - index) * 4)
            {
                CopyBlock(setup, address, count);
                index = end;
                continue;
            }
            var value = inputs[address];
            setup.AddRange([0xA9, value]);
            if (address < 256)
            {
                setup.AddRange([0x85, (byte)address]);
            }
            else
            {
                setup.AddRange([0x8D, (byte)address, (byte)(address >> 8)]);
            }
            index++;
        }
        setup.AddRange([0xA2, Cpu.StackPointer, 0x9A, 0xA9, Cpu.Status, 0x48, 0xA2, Cpu.X, 0xA0, Cpu.Y,
            0xA9, Cpu.Accumulator, 0x28]);
        if (inputs.TryGetValue(stack, out var original) && original != Cpu.Status)
        {
            RestoreStackByte(setup, original);
        }
        setup.AddRange([0x4C, (byte)Cpu.ProgramCounter, (byte)(Cpu.ProgramCounter >> 8)]);
        return new RamLaunch().WithStartup(game, setup.ToArray());
    }

    private void RestoreStackByte(List<byte> setup, byte original)
    {
        (byte Value, byte Load, byte Store)[] registers =
            [(Cpu.Accumulator, 0xA9, 0x8D), (Cpu.X, 0xA2, 0x8E), (Cpu.Y, 0xA0, 0x8C)];
        foreach (var register in registers)
        {
            if (register.Value == original)
            {
                setup.AddRange([register.Store, Cpu.StackPointer, 1]);
                return;
            }
        }
        foreach (var register in registers)
        {
            var flags = register.Value switch
            {
                0 => 2,
                _ => register.Value & 0x80
            };
            if (flags == (Cpu.Status & 0x82))
            {
                setup.AddRange([register.Load, original, register.Store, Cpu.StackPointer, 1,
                    register.Load, register.Value]);
                return;
            }
        }
        throw new InvalidDataException("Cannot restore the stack byte without changing CPU flags.");
    }

    private void CopyBlock(List<byte> setup, ushort address, int count)
    {
        var source = 0x7000 + setup.Count + 16;
        var next = source + count;
        setup.AddRange([0xA2, 0, 0xBD, (byte)source, (byte)(source >> 8),
            0x9D, (byte)address, (byte)(address >> 8), 0xE8, 0xE0, (byte)count, 0xD0, 0xF5,
            0x4C, (byte)next, (byte)(next >> 8)]);
        for (var index = 0; index < count; index++)
        {
            setup.Add(inputs.GetValueOrDefault((ushort)(address + index)));
        }
    }
}
