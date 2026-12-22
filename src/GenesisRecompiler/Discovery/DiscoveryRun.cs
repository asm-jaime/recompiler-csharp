using GenesisRecompiler.Decoding;

namespace GenesisRecompiler.Discovery;

public sealed class DiscoveryRun
{
    private const uint FirstExceptionVector = 0x08;
    private const int HistoryLength = 64;
    private const int StackRegister = 7;
    private const uint MaximumPadding = 16;
    private const ushort LinkMask = 0xFFF8;
    private const ushort Link = 0x4E50;
    private const ushort SaveRegisters = 0x48E7;
    private const ushort ZeroPadding = 0x0000;
    private const ushort NoOperationPadding = 0x4E71;

    private readonly RomImage rom;
    private readonly InstructionDecoder decoder = new();
    private readonly CodeClaims claims;
    private readonly JumpTableReader jumpTables;
    private readonly CodeProbe probe;
    private readonly StaticOperands staticOperands = new();
    private readonly Dictionary<uint, Instruction> decoded = [];
    private readonly Dictionary<uint, Routine> routines = [];
    private readonly Dictionary<uint, EntrySource> sources = [];
    private readonly Queue<uint> pending = new();
    private readonly List<UnresolvedJump> unresolved = [];
    private readonly Queue<PushedAddress> pushed = new();
    private readonly SortedDictionary<uint, uint> copiedToRam = [];
    private readonly HashSet<RamJumpTable> ramJumpTables = [];

    public DiscoveryRun(RomImage rom)
    {
        this.rom = rom;
        claims = new CodeClaims(rom.Length);
        probe = new CodeProbe(rom, decoder, claims, staticOperands);
        jumpTables = new JumpTableReader(rom, decoder, claims, staticOperands, probe);
    }

    public RoutineMap Run()
    {
        claims.ClaimData(0, RomImage.CodeStart);
        AddEntry(new StartupVectors(rom).Entry, EntrySource.Reset);
        for (var vector = FirstExceptionVector; vector < RomImage.VectorTableEnd; vector += 4)
        {
            AddEntry(rom.ReadLong(vector) & RomImage.AddressMask, EntrySource.Vector);
        }

        Drain();
        ScanPointers();
        ScanAfterRoutines();
        var ordered = routines.Values.OrderBy(routine => routine.Entry).ToList();
        var jumps = unresolved.Distinct().OrderBy(jump => jump.Address).ThenBy(jump => jump.Routine).ToList();
        return new RoutineMap(ordered, jumps, RamCopies(), rom.Length, claims)
        {
            RamJumpTables = ramJumpTables.OrderBy(table => table.Start).ToList()
        };
    }

    private List<RamCopy> RamCopies()
    {
        var copies = new List<RamCopy>();
        foreach (var (ramAddress, romAddress) in copiedToRam)
        {
            if (routines.TryGetValue(romAddress, out var routine) is false)
            {
                continue;
            }

            if (routine.Instructions.Any(instruction => instruction.Address < romAddress))
            {
                continue;
            }

            var end = routine.Instructions.Max(instruction => instruction.Next);
            if (end - romAddress > RomImage.AddressMask + 1 - ramAddress)
            {
                continue;
            }

            copies.Add(new RamCopy(ramAddress, romAddress, end - romAddress));
        }

        return copies;
    }

    private void ScanPointers()
    {
        for (var offset = 0u; rom.Contains(offset, 4); offset += 2)
        {
            var value = rom.ReadLong(offset);
            if (value > RomImage.AddressMask || rom.IsCodeAddress(value) is false || sources.ContainsKey(value))
            {
                continue;
            }

            if (probe.LooksLikeCode(value))
            {
                AddEntry(value, EntrySource.Pointer);
                Drain();
            }
        }
    }

    private void ScanAfterRoutines()
    {
        var added = true;
        while (added)
        {
            added = false;
            for (var address = RomImage.CodeStart + 2; rom.Contains(address, 2); address += 2)
            {
                if (claims.IsCode(address - 1) is false || claims.IsFree(address, 2) is false)
                {
                    continue;
                }

                var start = SkipPadding(address);
                if (StartsLikeRoutine(start) && claims.IsFree(start, 2) && probe.LooksLikeCode(start))
                {
                    AddEntry(start, EntrySource.AfterRoutine);
                    Drain();
                    added = true;
                }
            }
        }
    }

    private uint SkipPadding(uint address)
    {
        var start = address;
        while (start - address < MaximumPadding && rom.ReadWord(start) is ZeroPadding or NoOperationPadding)
        {
            start += 2;
        }

        return start;
    }

    private bool StartsLikeRoutine(uint address)
    {
        var word = rom.ReadWord(address);
        return (word & LinkMask) == Link || word == SaveRegisters;
    }

    private void AddEntry(uint address, EntrySource source)
    {
        if (rom.IsCodeAddress(address) is false || sources.ContainsKey(address))
        {
            return;
        }

        sources[address] = source;
        pending.Enqueue(address);
    }

    private void Drain()
    {
        while (pending.Count > 0 || pushed.Count > 0)
        {
            if (pending.Count > 0)
            {
                var entry = pending.Dequeue();
                routines[entry] = Follow(entry);
                continue;
            }

            var candidate = pushed.Dequeue();
            var alreadyCode = candidate.ProgramRelative && claims.IsInstructionStart(candidate.Address);
            if (sources.ContainsKey(candidate.Address) is false && (alreadyCode || probe.LooksLikeCode(candidate.Address)))
            {
                AddEntry(candidate.Address, candidate.Source);
            }
        }
    }

    private Routine Follow(uint entry)
    {
        var instructions = new SortedDictionary<uint, Instruction>();
        var calls = new SortedSet<uint>();
        var jumpTargets = new SortedSet<uint>();
        var guessed = sources[entry] == EntrySource.Pointer;
        var paths = new Stack<PendingPath>();
        paths.Push(new PendingPath(entry, [], new AddressRegisterValues()));
        while (paths.Count > 0)
        {
            var pendingPath = paths.Pop();
            var address = pendingPath.Address;
            var before = pendingPath.History;
            var registers = pendingPath.Registers;
            while (instructions.ContainsKey(address) is false)
            {
                var instruction = Decode(address);
                instructions[address] = instruction;
                claims.ClaimInstruction(instruction, guessed);
                var path = new RoutinePath(entry, instruction, before, registers, calls, jumpTargets, paths);
                var continues = Step(path, before);
                before.Add(instruction);
                registers.Update(instruction, jumpTables.KnownAddress(instruction));
                if (before.Count > HistoryLength)
                {
                    before.RemoveAt(0);
                }

                if (continues is false)
                {
                    break;
                }

                address = instruction.Next;
                if (rom.IsCodeAddress(address) is false)
                {
                    break;
                }
            }
        }

        return new Routine(entry, sources[entry], instructions.Values.ToList(), calls.ToList(), jumpTargets.ToList());
    }

    private bool Step(RoutinePath path, IReadOnlyList<Instruction> before)
    {
        var instruction = path.Instruction;
        switch (instruction.Operation)
        {
            case Operation.LineA or Operation.LineF:
                var vector = instruction.Operation switch { Operation.LineA => 10u, _ => 11u };
                return rom.IsCodeAddress(rom.ReadLong(4 * vector) & RomImage.AddressMask)
                    && rom.ReadWord(instruction.Address) != 0xFFFF;
            case Operation.Illegal:
            case Operation.Return or Operation.ReturnFromException or Operation.ReturnAndRestore:
                return false;
            case Operation.Branch when instruction.Condition == Condition.True:
                Flow(path, instruction.Target & RomImage.AddressMask);
                return false;
            case Operation.Branch or Operation.DecrementAndBranch:
                if (instruction is { Operation: Operation.DecrementAndBranch, Condition: Condition.False })
                {
                    DiscoverRamJumpTable(instruction, before);
                }
                Flow(path, instruction.Target & RomImage.AddressMask);
                return true;
            case Operation.BranchToSubroutine:
                Call(path, instruction.Target & RomImage.AddressMask);
                return true;
            case Operation.Jump:
                Indirect(path, before, Flow);
                return false;
            case Operation.JumpToSubroutine:
                Indirect(path, before, Call);
                return true;
            default:
                RememberPushedAddress(instruction);
                RememberCopyToRam(instruction, path.Registers);
                return true;
        }
    }

    private void DiscoverRamJumpTable(Instruction loop, IReadOnlyList<Instruction> before)
    {
        if (before is not [.., var loadTable, var loadRam,
            { Operation: Operation.Move, Size: OperandSize.Word, Source: { Mode: AddressingMode.PostIncrement } reader, Destination: var count },
            { Operation: Operation.Move, Size: OperandSize.Word, Address: var start,
                Source: { Mode: AddressingMode.Immediate, Value: 0x4EF9 }, Destination: { Mode: AddressingMode.PostIncrement } writer },
            { Operation: Operation.Clear, Size: OperandSize.Long, Destination: { Mode: AddressingMode.DataRegister } temporary },
            { Operation: Operation.Move, Size: OperandSize.Word, Source: var input, Destination: var value },
            { Operation: Operation.Move, Size: OperandSize.Long, Source: var output, Destination: var destination }]
            || start != loop.Target || count != loop.Destination || count == temporary
            || reader != input || writer != destination || temporary != value || temporary != output
            || loadTable.Destination?.Register != reader.Register || loadRam.Destination?.Register != writer.Register
            || jumpTables.KnownAddress(loadTable) is not { } table || jumpTables.KnownAddress(loadRam) is not { } ram
            || ram < RomImage.WorkRamStart || !rom.Contains(table, 2))
        {
            return;
        }

        var slots = rom.ReadWord(table) + 1;
        var end = ram + (uint)slots * 6;
        if (end > RomImage.AddressMask + 1 || !rom.Contains(table + 2, slots * 2))
        {
            return;
        }

        ramJumpTables.Add(new RamJumpTable(ram, end));
        for (var index = 0u; index < slots; index++)
        {
            AddEntry(rom.ReadWord(table + 2 + index * 2), EntrySource.Call);
        }
    }

    private void RememberPushedAddress(Instruction instruction)
    {
        var pushedAddress = instruction switch
        {
            { Operation: Operation.PushEffectiveAddress, Source: { Mode: AddressingMode.ProgramDisplacement } relative } => new PushedAddress(relative.Value & RomImage.AddressMask, true, EntrySource.Pushed),
            { Operation: Operation.PushEffectiveAddress, Source: { Mode: AddressingMode.AbsoluteLong } absolute } => new PushedAddress(absolute.Value & RomImage.AddressMask, false, EntrySource.Pushed),
            { Operation: Operation.Move, Size: OperandSize.Long, Source: { Mode: AddressingMode.Immediate } immediate, Destination: { Mode: AddressingMode.PreDecrement, Register: StackRegister } } => new PushedAddress(immediate.Value, false, EntrySource.Pushed),
            _ => null
        };
        if (pushedAddress is not null && rom.IsCodeAddress(pushedAddress.Address))
        {
            pushed.Enqueue(pushedAddress);
        }
    }

    private void RememberCopyToRam(Instruction instruction, AddressRegisterValues registers)
    {
        if (instruction is not { Operation: Operation.Move, Source: { Mode: AddressingMode.PostIncrement } source, Destination: { Mode: AddressingMode.PostIncrement or AddressingMode.Indirect } destination })
        {
            return;
        }

        var romAddress = registers.Value(source.Register);
        var ramAddress = registers.Value(destination.Register);
        if (romAddress is null || ramAddress is null || rom.IsCodeAddress(romAddress.Value) is false || ramAddress.Value < RomImage.WorkRamStart)
        {
            return;
        }

        copiedToRam.TryAdd(ramAddress.Value, romAddress.Value);
        pushed.Enqueue(new PushedAddress(romAddress.Value, false, EntrySource.Copied));
    }

    private void Indirect(RoutinePath path, IReadOnlyList<Instruction> before, Action<RoutinePath, uint> follow)
    {
        var target = staticOperands.Address(path.Instruction.Source);
        if (target is not null)
        {
            follow(path, target.Value);
            return;
        }

        var targets = jumpTables.Resolve(path.Instruction, before, path.Registers);
        if (targets is null)
        {
            unresolved.Add(new UnresolvedJump(path.Instruction.Address, path.Entry, UnresolvedReason.IndirectTarget));
            return;
        }

        foreach (var tableTarget in targets)
        {
            if (path.Instruction.Operation == Operation.Jump)
            {
                path.JumpTargets.Add(tableTarget);
            }

            follow(path, tableTarget);
        }
    }

    private void Flow(RoutinePath path, uint target)
    {
        if (rom.IsCodeAddress(target) is false)
        {
            unresolved.Add(new UnresolvedJump(path.Instruction.Address, path.Entry, UnresolvedReason.TargetOutsideRom, target));
            return;
        }

        var registers = path.Registers.Copy();
        registers.Update(path.Instruction, null);
        path.Paths.Push(new PendingPath(target, [.. path.History, path.Instruction], registers));
    }

    private void Call(RoutinePath path, uint target)
    {
        if (rom.IsCodeAddress(target) is false)
        {
            unresolved.Add(new UnresolvedJump(path.Instruction.Address, path.Entry, UnresolvedReason.TargetOutsideRom, target));
            return;
        }

        path.Calls.Add(target);
        AddEntry(target, EntrySource.Call);
        if (path.History is [.., { Operation: Operation.LoadEffectiveAddress,
                Source: { Mode: AddressingMode.ProgramDisplacement } callback, Destination: var argument }]
            && Decode(target) is { Operation: Operation.Move, Size: OperandSize.Long, Source: var stored, Destination: var slot }
            && stored == argument && staticOperands.Address(slot) is >= RomImage.WorkRamStart
            && rom.IsCodeAddress(callback.Value))
        {
            pushed.Enqueue(new PushedAddress(callback.Value, true, EntrySource.Pointer));
        }
    }

    private Instruction Decode(uint address)
    {
        if (decoded.TryGetValue(address, out var instruction))
        {
            return instruction;
        }

        instruction = decoder.Decode(rom, address);
        decoded[address] = instruction;
        return instruction;
    }

    private sealed record PushedAddress(uint Address, bool ProgramRelative, EntrySource Source);

    private sealed record PendingPath(uint Address, List<Instruction> History, AddressRegisterValues Registers);

    private sealed record RoutinePath(uint Entry, Instruction Instruction, List<Instruction> History, AddressRegisterValues Registers, SortedSet<uint> Calls, SortedSet<uint> JumpTargets, Stack<PendingPath> Paths);
}
