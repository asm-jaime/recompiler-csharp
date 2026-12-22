using System.Text;
using Recompiler.Core;
using GenesisRecompiler.Decoding;
using GenesisRecompiler.Discovery;

namespace GenesisRecompiler.Writing;

public sealed class RoutineSourceWriter
{
    internal RuleGuide? Guide { get; init; }

    private const string MethodIndent = "    ";
    private const string StatementIndent = "        ";
    private const int TableRowLength = 12;

    private const string Imports = "using System;\nusing GenesisRecompiler.Runtime;\nusing GenesisRecompiler.Runtime.Video;\n\n";

    public string Write(Compilation<RoutineMap, DataMap> compilation, string className)
    {
        return Imports + string.Join("\n", Sources(compilation.Program, className, compilation.Analysis, new AmountBindings()).Values);
    }

    public IReadOnlyDictionary<string, string> WriteFiles(Compilation<RoutineMap, DataMap> compilation, string className,
        AmountBindings? amounts = null)
    {
        return Sources(compilation.Program, className, compilation.Analysis, amounts ?? new AmountBindings()).ToDictionary(file => file.Key, file => file.Key.StartsWith("Rules/") switch
        {
            true => file.Value,
            false => Imports + file.Value
        });
    }

    private Dictionary<string, string> Sources(RoutineMap map, string className, DataMap dataMap, AmountBindings amounts)
    {
        var data = new DataWriter(dataMap);
        var files = data.Views.ToDictionary(view => $"Data/{view.Key}.cs", view => view.Value);
        var source = new StringBuilder();
        source.Append($"public sealed class {className} : IRecompiledProgram\n{{\n");
        var updates = new Dictionary<uint, string>();
        var choices = new Dictionary<uint, Choice>();
        var loops = new Dictionary<uint, LoopBinding>();
        var effects = new GenesisEffects().Lift(map);
        foreach (var update in new ConditionalUpdateRecovery().Discover(effects))
        {
            if (updates.ContainsKey(update.Change.Address) || updates.ContainsKey(update.Branch.Address))
            {
                continue;
            }
            var name = $"Update_{update.Change.Address:X6}";
            files.Add($"Rules/{name}.cs", new ConditionalUpdateSource(update).Write(name));
            Guide?.Add(name, "Edit CanUpdate for zero versus nonzero or Amount for the timed change.",
                update.Branch.Address, update.Change.Address);
            var member = $"Rule_{update.Change.Address:X6}";
            source.Append($"    internal readonly Recovered.{name} {member} = new();\n");
            updates.Add(update.Change.Address, member);
            updates.Add(update.Branch.Address, member);
        }
        foreach (var update in new RegisterUpdateRecovery().Discover(effects))
        {
            var address = update.Change.Address;
            var name = $"Update_{address:X6}";
            files.Add($"Rules/{name}.cs", new RegisterUpdateSource(update).Write(name));
            Guide?.Add(name, $"Edit OriginalAmount. Observe the computed change through Amounts.{name}.Calculated.", address);
            amounts.Add(update, name);
            updates.Add(address, $"Amounts.{name}");
        }
        foreach (var pair in new PairedValueRecovery().Discover(effects))
        {
            var address = pair.Load.Address;
            var name = $"Update_{address:X6}";
            files.Add($"Rules/{name}.cs", new PairedValueSource(pair).Write(name));
            Guide?.Add(name, "Edit OriginalValue. The game reads Value once before the two writes.", address);
            amounts.Add(pair, name);
            updates.Add(address, $"Amounts.{name}");
        }
        foreach (var choice in new ChoiceRecovery().Discover(effects))
        {
            var sites = new[] { choice.Branch.Address, choice.WhenZero.Address, choice.WhenNonzero.Address };
            if (sites.Any(address => updates.ContainsKey(address) || choices.ContainsKey(address)))
            {
                continue;
            }
            var name = $"Update_{choice.Branch.Address:X6}";
            files.Add($"Rules/{name}.cs", new ChoiceSource(choice).Write(name));
            source.Append($"    internal readonly Recovered.{name} Rule_{choice.Branch.Address:X6} = new();\n");
            Guide?.Add(name, "Edit UseZeroValue, WhenZero or WhenNonzero. Only the selected arm runs.", sites);
            foreach (var address in sites)
            {
                choices.Add(address, choice);
            }
        }
        foreach (var loop in new PollingRecovery().Discover(effects))
        {
            var address = loop.Branch.Address;
            var sites = new List<uint> { address };
            if (loop.Test is { } test)
            {
                sites.Add(test.Address);
            }
            if (sites.Any(site => updates.ContainsKey(site) || choices.ContainsKey(site) || loops.ContainsKey(site)))
            {
                continue;
            }
            var name = $"Update_{address:X6}";
            files.Add($"Rules/{name}.cs", new PollingSource(loop).Write(name));
            source.Append($"    internal readonly Recovered.{name} Rule_{address:X6} = new();\n");
            Guide?.Add(name, $"ReadsUntilReady samples the value read at {loop.Read.Address:X6}. KeepWaiting repeats on the live flag. Only standalone reads have a limit.", sites.ToArray());
            foreach (var site in sites)
            {
                loops.Add(site, new LoopBinding(address, "KeepWaiting"));
            }
        }
        foreach (var loop in new CounterRecovery().Discover(effects))
        {
            var address = loop.Change.Address;
            var branch = loop.Branch.Address;
            if (updates.ContainsKey(address) || updates.ContainsKey(branch) || choices.ContainsKey(branch) || loops.ContainsKey(branch))
            {
                continue;
            }
            var name = $"Update_{address:X6}";
            var member = $"Rule_{address:X6}";
            files.Add($"Rules/{name}.cs", new CounterSource(loop).Write(name));
            source.Append($"    internal readonly Recovered.{name} {member} = new();\n");
            Guide?.Add(name, "Iterations runs the counter loop. The game calls Update before Repeat tests the live zero flag.", address, branch);
            updates.Add(address, member);
            loops.Add(branch, new LoopBinding(address, "Repeat"));
        }
        if (amounts.Targets.Any())
        {
            files.Add("Rules/Amounts/AmountRules.cs", amounts.Write());
            source.AppendLine(amounts.ProgramMembers());
        }
        data.WriteConstructor(source, className);
        var routines = ShareInstructions(map);
        var resumePoints = routines.ToDictionary(routine => routine.Entry, ResumePoints);
        WriteRun(source);
        source.Append('\n');
        WriteResume(source, map, resumePoints);
        source.Append('\n');
        WriteDispatcher(source, map, data);
        foreach (var group in routines.GroupBy(routine => data.Behaviour(routine.Entry)))
        {
            var destination = source;
            if (group.Key is not null)
            {
                destination = new StringBuilder();
                destination.Append($"public sealed class {group.Key}({className} program, RecompiledMachine machine)\n{{\n");
            }

            foreach (var routine in group)
            {
                destination.Append('\n');
                if (Guide is { } guide)
                {
                    var file = group.Key switch
                    {
                        null => $"{className}.cs",
                        _ => $"Behaviour/{group.Key}.cs"
                    };
                    guide.Locate(routine, file);
                }
                WriteRoutine(destination, routine, resumePoints[routine.Entry], data, updates, choices, loops);
            }

            if (group.Key is not null)
            {
                destination.Append("}\n");
                files.Add($"Behaviour/{group.Key}.cs", destination.ToString());
            }
        }

        source.Append("}\n");
        files.Add($"{className}.cs", source.ToString());
        return files;
    }

    private IReadOnlyList<Routine> ShareInstructions(RoutineMap map)
    {
        var assigned = map.Entries.ToHashSet();
        var routines = new List<Routine>();
        foreach (var routine in map.Routines.OrderByDescending(routine => routine.Entry))
        {
            var instructions = routine.Instructions.Where(instruction =>
                instruction.Address == routine.Entry || assigned.Add(instruction.Address)).ToList();
            routines.Add(routine with { Instructions = instructions });
        }

        routines.Reverse();
        return routines;
    }

    private SortedSet<uint> ResumePoints(Routine routine)
    {
        var points = new SortedSet<uint>(routine.Instructions.Select(instruction => instruction.Address));
        points.Remove(routine.Entry);
        return points;
    }

    private bool EndsBlock(Instruction instruction)
    {
        return instruction.Operation is Operation.Branch or Operation.DecrementAndBranch or Operation.BranchToSubroutine
            or Operation.JumpToSubroutine or Operation.Jump or Operation.Return or Operation.ReturnAndRestore or Operation.ReturnFromException
            or Operation.Trap or Operation.TrapOnOverflow or Operation.Check;
    }

    private void WriteRun(StringBuilder source)
    {
        source.Append($"{MethodIndent}public void Run(uint address, uint stopAt)\n{MethodIndent}{{\n");
        source.Append($"{StatementIndent}while ((address & 0xFFFFFF) != stopAt)\n{StatementIndent}{{\n");
        source.Append($"{StatementIndent}    try\n{StatementIndent}    {{\n");
        source.Append($"{StatementIndent}        Resume(address);\n");
        source.Append($"{StatementIndent}        address = machine.ReturnedTo;\n");
        source.Append($"{StatementIndent}    }}\n");
        source.Append($"{StatementIndent}    catch (RecompiledReturnElsewhere elsewhere)\n{StatementIndent}    {{\n");
        source.Append($"{StatementIndent}        address = elsewhere.Address;\n");
        source.Append($"{StatementIndent}    }}\n");
        source.Append($"{StatementIndent}}}\n");
        source.Append($"{MethodIndent}}}\n");
    }

    private void WriteResume(StringBuilder source, RoutineMap map, IReadOnlyDictionary<uint, SortedSet<uint>> resumePoints)
    {
        var owners = new SortedDictionary<uint, uint>();
        foreach (var routine in map.Routines)
        {
            foreach (var point in resumePoints[routine.Entry])
            {
                owners.TryAdd(point, routine.Entry);
            }
        }

        WriteTable(source, "resumePoints", owners.Keys);
        WriteTable(source, "resumeOwners", owners.Values);
        source.Append($"{MethodIndent}public void Resume(uint address) => Call(address);\n");
    }

    private void WriteTable(StringBuilder source, string name, IEnumerable<uint> values)
    {
        source.Append($"{MethodIndent}private readonly uint[] {name} =\n{MethodIndent}[\n");
        foreach (var row in values.Chunk(TableRowLength))
        {
            source.Append($"{StatementIndent}{string.Join(", ", row.Select(value => $"0x{value:X}"))},\n");
        }

        source.Append($"{MethodIndent}];\n\n");
    }

    private void WriteDispatcher(StringBuilder source, RoutineMap map, DataWriter data)
    {
        source.Append($"{MethodIndent}public void Call(uint target)\n{MethodIndent}{{\n");
        source.Append($"{StatementIndent}do\n{StatementIndent}{{\n");
        source.Append($"{StatementIndent}    Dispatch(target & 0xFFFFFF);\n");
        source.Append($"{StatementIndent}}} while (machine.TakeJump(out target));\n");
        source.Append($"{MethodIndent}}}\n");
        source.Append($"{MethodIndent}private void Dispatch(uint target)\n{MethodIndent}{{\n");
        source.Append($"{StatementIndent}if (machine.ExternalRoutines?.IsRemapped(target) == true)\n{StatementIndent}{{\n");
        source.Append($"{StatementIndent}    machine.CallExternal(target);\n{StatementIndent}    return;\n{StatementIndent}}}\n");
        if (map.RamJumpTables.Count > 0)
        {
            var slots = map.RamJumpTables.Select(table =>
                $"(slot >= 0x{table.Start:X} && slot < 0x{table.End:X} && (slot - 0x{table.Start:X}) % 6 == 0)");
            source.Append($"{StatementIndent}uint slot = target & 0xFFFFFF;\n");
            source.Append($"{StatementIndent}while (({string.Join(" || ", slots)}) && machine.ReadMemory(slot, RecompiledSize.Word) == 0x4EF9)\n");
            source.Append($"{StatementIndent}{{\n");
            source.Append($"{StatementIndent}    machine.Instruction(slot, this);\n");
            source.Append($"{StatementIndent}    target = machine.InstructionAddress(machine.ReadMemory(slot + 2, RecompiledSize.Long));\n");
            source.Append($"{StatementIndent}    slot = target & 0xFFFFFF;\n");
            source.Append($"{StatementIndent}}}\n");
        }
        source.Append($"{StatementIndent}switch (target & 0xFFFFFF)\n{StatementIndent}{{\n");
        foreach (var entry in map.Entries)
        {
            source.Append($"{StatementIndent}    case 0x{entry:X}:\n");
            source.Append($"{StatementIndent}        {data.Method(entry)}();\n");
            source.Append($"{StatementIndent}        return;\n");
        }

        foreach (var copy in map.RamCopies)
        {
            source.Append($"{StatementIndent}    case 0x{copy.RamAddress:X} when machine.HoldsCopy(0x{copy.RamAddress:X}, 0x{copy.RomAddress:X}, 0x{copy.Length:X}):\n");
            source.Append($"{StatementIndent}        {data.Method(copy.RomAddress)}();\n");
            source.Append($"{StatementIndent}        return;\n");
        }

        source.Append($"{StatementIndent}}}\n\n");
        source.Append($"{StatementIndent}var index = Array.BinarySearch(resumePoints, target & 0xFFFFFF);\n");
        source.Append($"{StatementIndent}if (index >= 0)\n{StatementIndent}{{\n");
        source.Append($"{StatementIndent}    machine.ResumeAt(target & 0xFFFFFF);\n");
        source.Append($"{StatementIndent}    machine.JumpTo(resumeOwners[index]);\n");
        source.Append($"{StatementIndent}    return;\n");
        source.Append($"{StatementIndent}}}\n");
        source.Append($"{StatementIndent}machine.CallExternal(target);\n");
        source.Append($"{MethodIndent}}}\n");
    }

    private void WriteRoutine(StringBuilder source, Routine routine, SortedSet<uint> resumePoints, DataWriter data,
        IReadOnlyDictionary<uint, string> updates, IReadOnlyDictionary<uint, Choice> choices, IReadOnlyDictionary<uint, LoopBinding> loops)
    {
        var addresses = routine.Instructions.Select(instruction => instruction.Address).ToHashSet();
        var labels = new SortedSet<uint>(routine.JumpTargets.Where(addresses.Contains));
        var prefix = "";
        var program = "this";
        if (data.Behaviour(routine.Entry) is not null)
        {
            prefix = "program.";
            program = "program";
        }

        var instructions = new InstructionWriter("machine", data.Locations(routine.Entry), updates, prefix, choices, loops);
        var transfer = new RoutineTransfer(addresses, labels, program);
        var startsBelowEntry = routine.Instructions.Count > 0 && routine.Instructions[0].Address != routine.Entry;
        if (startsBelowEntry)
        {
            labels.Add(routine.Entry);
        }

        WriteInstructions(routine, transfer, new HashSet<uint>(), instructions, program);
        var body = WriteInstructions(routine, transfer, labels, instructions, program);
        WriteSignature(source, routine, resumePoints, labels, transfer);
        if (startsBelowEntry)
        {
            source.Append($"{StatementIndent}goto {transfer.Label(routine.Entry)};\n");
        }

        for (var index = 0; index < routine.Instructions.Count; index++)
        {
            var address = routine.Instructions[index].Address;
            if (labels.Contains(address))
            {
                source.Append($"{MethodIndent}{transfer.Label(address)}:\n");
            }

            if (resumePoints.Contains(address) && labels.Contains(address) is false)
            {
                source.Append($"{MethodIndent}{ResumeLabel(address)}:\n");
            }

            foreach (var statement in body[index])
            {
                if (statement.Length == 0)
                {
                    source.Append('\n');
                    continue;
                }

                source.Append($"{StatementIndent}{statement}\n");
            }
        }

        source.Append($"{MethodIndent}}}\n");
    }

    private void WriteSignature(StringBuilder source, Routine routine, SortedSet<uint> resumePoints, SortedSet<uint> labels, RoutineTransfer transfer)
    {
        source.Append($"{MethodIndent}public void Routine{routine.Entry:X6}()\n{MethodIndent}{{\n");
        if (resumePoints.Count == 0)
        {
            return;
        }

        source.Append($"{StatementIndent}switch (machine.TakeResumeAddress())\n{StatementIndent}{{\n");
        foreach (var point in resumePoints)
        {
            source.Append($"{StatementIndent}    case 0x{point:X}:\n");
            source.Append($"{StatementIndent}        goto {ResumeTarget(point, labels, transfer)};\n");
        }

        source.Append($"{StatementIndent}}}\n\n");
    }

    private string ResumeTarget(uint address, SortedSet<uint> labels, RoutineTransfer transfer)
    {
        if (labels.Contains(address))
        {
            return transfer.Label(address);
        }

        return ResumeLabel(address);
    }

    private string ResumeLabel(uint address)
    {
        return $"Resume{address:X6}";
    }

    private List<List<string>> WriteInstructions(Routine routine, RoutineTransfer transfer, IReadOnlySet<uint> joins,
        InstructionWriter instructions, string program)
    {
        var body = new List<List<string>>();
        var registers = new AddressRegisterValues();
        for (var index = 0; index < routine.Instructions.Count; index++)
        {
            var instruction = routine.Instructions[index];
            if (joins.Contains(instruction.Address) || index > 0 && ForgetsRegisters(routine.Instructions[index - 1]))
            {
                registers = new AddressRegisterValues();
            }

            transfer.Following = Following(routine, index);
            var statements = new List<string> { $"machine.Instruction(0x{instruction.Address:X}, {program});" };
            statements.AddRange(Statements(instruction, transfer, registers, instructions));
            body.Add(statements);
            registers.Update(instruction, LoadedAddress(instruction));
        }

        return body;
    }

    private bool ForgetsRegisters(Instruction instruction)
    {
        return EndsBlock(instruction) || instruction.Operation == Operation.Stop;
    }

    private uint? LoadedAddress(Instruction instruction)
    {
        return instruction switch
        {
            { Operation: Operation.LoadEffectiveAddress, Source.Mode: AddressingMode.AbsoluteLong or AddressingMode.AbsoluteShort } => instruction.Source.Value,
            { Operation: Operation.MoveAddress, Size: OperandSize.Long, Source.Mode: AddressingMode.Immediate } => instruction.Source.Value,
            _ => null
        };
    }

    private uint? Following(Routine routine, int index)
    {
        if (index + 1 < routine.Instructions.Count)
        {
            return routine.Instructions[index + 1].Address;
        }

        return null;
    }

    private IReadOnlyList<string> Statements(Instruction instruction, RoutineTransfer transfer, AddressRegisterValues registers, InstructionWriter instructionWriter)
    {
        try
        {
            return instructionWriter.Write(instruction, transfer, registers);
        }
        catch (RecompilerGap gap)
        {
            return [$"throw new NotSupportedException(\"{Escaped(gap.Message)}\");"];
        }
    }

    private string Escaped(string text)
    {
        return text.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }
}
