using NesRecompiler.Decoding;
using NesRecompiler.Discovery;
using Recompiler.Core;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    public HashSet<Instruction> StaticSites { get; } = [];

    private void WriteCellActors(Dictionary<string, string> files)
    {
        var cells = new List<string>();
        foreach (var actor in new CellActorRecovery(map).Find())
        {
            if (actor.Steps.Any(step => Operations.ContainsKey(step.Veto)) ||
                actor.Steps.Select(step => step.Veto).Distinct().Count() != actor.Steps.Length)
            {
                continue;
            }
            var key = $"CellActor_{actor.X.Cell.Code.Operand:X4}_{actor.Y.Cell.Code.Operand:X4}";
            var name = Symbol(key, key);
            var member = $"Movement_{name}";
            var column = actor.X.Cell.Code.Operand;
            var offsetX = actor.X.Offset.Code.Operand;
            var row = actor.Y.Cell.Code.Operand;
            var offsetY = actor.Y.Offset.Code.Operand;
            var target = $"cell.ram-{column:X}-{offsetX:X}-{row:X}-{offsetY:X}.size-{actor.X.Size}/1";
            modEdits[name] = $"Modifier.CanEnterCell can veto a successful neighbor check. Use {target}.";
            cells.Add($$"""
                        new("{{target}}", allow => {{member}}.Permit = (position, request) =>
                            allow(position.X, position.Y, request switch
                            {
                                Recovered.{{name}}.Direction.Up => MovementHeading.Up,
                                Recovered.{{name}}.Direction.Down => MovementHeading.Down,
                                Recovered.{{name}}.Direction.Left => MovementHeading.Left,
                                Recovered.{{name}}.Direction.Right => MovementHeading.Right,
                                _ => MovementHeading.Unknown
                            })),
                """);
            var rules = new CellMovementSource(name, actor.X.Size, actor.Steps[0].Center);
            files[$"Rules/{name}/Movement.cs"] = rules.Write();
            files[$"Recompiled/{name}/LiveActor.cs"] = CellObserver(name, actor);
            WriteCellInput(files, name, actor);
            WriteCellPose(files, name, actor);
            WriteCellDrawing(files, name, actor);
            WriteControllerEvidence(files, name, ProbeSubjects.Single,
            [
                new Coordinates(null, [actor.X.Cell.Code.Operand, actor.X.Offset.Code.Operand],
                    [actor.Y.Cell.Code.Operand, actor.Y.Offset.Code.Operand])
            ]);
            files[$"Recompiled/{name}/MovementAdapter.cs"] = $$"""
                using NesRecompiler.Runtime;

                public sealed partial class RecompiledProgram
                {
                    private readonly Recovered.{{name}}.Movement {{member}} = new();

                    private Recovered.{{name}}.Position Read_{{name}}(RecompiledMachine machine)
                    {
                        return new Recovered.{{name}}.Position(
                            machine.PeekZeroPage(0x{{column:X2}}), machine.PeekZeroPage(0x{{offsetX:X2}}),
                            machine.PeekZeroPage(0x{{row:X2}}), machine.PeekZeroPage(0x{{offsetY:X2}}));
                    }
                }
                """;
            foreach (var step in actor.Steps)
            {
                var veto = step.Veto;
                bindings.Add((name, $"Movement.CanMove ({step.Direction})", veto));
                Operations.Add(veto, $"machine.BranchIfNotEqual(0x{veto.Operand:X2}, " +
                    $"!{member}.CanMove(Read_{name}(machine), Recovered.{name}.Direction.{step.Direction}, blocked: !machine.Zero));");
                Record(name, step.Direction + "Call", step.Call);
                RecordCellSite(name, step.Direction + "Check", step.Gate);
                RecordCellSite(name, step.Direction + "Veto", veto);
                RecordCellSite(name, step.Direction + "Align", step.Align);
                RecordCellSite(name, step.Direction + "Carry", step.Carry);
            }
            Record(name, "Column", actor.X.Cell);
            Record(name, "OffsetX", actor.X.Offset);
            Record(name, "Row", actor.Y.Cell);
            Record(name, "OffsetY", actor.Y.Offset);
            Record(name, "SpriteX", actor.CopyX);
            Record(name, "SpriteY", actor.CopyY);
        }
        if (cells.Count > 0)
        {
            files["Recompiled/CellSites.cs"] = $$"""
                using NesRecompiler.Runtime;

                public sealed partial class RecompiledProgram
                {
                    public CellSite[] CellSites =>
                    [
                {{string.Join("\n", cells)}}
                    ];
                }
                """;
        }
    }

    private void RecordCellSite(string name, string role, Instruction instruction)
    {
        StaticSites.Add(instruction);
        Record(name, role, map.Sites.FirstOrDefault(site => site.Code == instruction) ??
            new TraceSite(instruction, instruction.Address));
    }

    private void WriteCellInput(Dictionary<string, string> files, string name, CellActor actor)
    {
        if (new CellSelectionRecovery().Find(actor) is not { } input)
        {
            return;
        }
        Record(name, "Selected", input.Select);
        foreach (var request in input.Requests)
        {
            Record(name, request.Direction + "Mask", request.Mask);
        }
        var flags = input.Requests.Select(request =>
            $"                {request.Direction}: (state.X & 0x{request.Mask.Code.Operand:X2}) != 0");
        files[$"Rules/{name}/Requests.cs"] = new CellInputSource(name).Write(input.Requests.Select(request => request.Direction));
        files[$"Recompiled/{name}/LiveInput.cs"] = $$"""
            using System;
            using NesRecompiler.Runtime;

            namespace Recovered.{{name}};

            public sealed partial class LiveActor
            {
                public event Action<Position, Requests>? Selected;

                partial void InstallInput(DendyConsole console)
                {
                    console.AfterInstruction(0x{{input.Select.Code.ProgramOffset:X5}}, (frame, pc, offset, ram, state) =>
                    {
                        if (pc != 0x{{input.Select.Pc:X4}})
                        {
                            return;
                        }
                        var requests = new Requests(
            {{string.Join(",\n", flags)}});
                        Selected?.Invoke(Read(ram), requests);
                    });
                }
            }
            """;
    }

    private string CellObserver(string name, CellActor actor)
    {
        var hooks = new HashSet<int>();
        var cases = new List<string>();
        foreach (var step in actor.Steps)
        {
            hooks.Add(step.Call.Code.ProgramOffset);
            hooks.Add(step.Veto.ProgramOffset);
            hooks.Add(step.Align.ProgramOffset);
            hooks.Add(map.Cartridge.ProgramOffset(step.Call.NextPc));
            cases.Add($"            case 0x{step.Call.Pc:X4}: Start(ram, Direction.{step.Direction}, 0x{step.Call.NextPc:X4}); break;");
            cases.Add($"            case 0x{step.Veto.Address:X4}: blocked = true; break;");
            cases.Add($"            case 0x{step.Align.Address:X4}: blocked = false; break;");
        }
        var subscriptions = hooks.Order().Select(offset => $"        console.BeforeInstruction(0x{offset:X5}, Observe);");
        return $$"""
            using System;
            using NesRecompiler.Runtime;

            namespace Recovered.{{name}};

            public sealed partial class LiveActor
            {
                public event Action<Position, Direction>? Requested;
                public event Action<Step>? Finished;
                private Direction request;
                private Position before;
                private int continuation = -1;
                private bool blocked;

                public LiveActor(DendyConsole console)
                {
            {{string.Join("\n", subscriptions)}}
                    InstallDrawing(console);
                    InstallInput(console);
                    InstallPose(console);
                }

                partial void InstallInput(DendyConsole console);
                partial void InstallPose(DendyConsole console);
                partial void InstallDrawing(DendyConsole console);

                private Position Read(ReadOnlySpan<byte> ram) => new(
                    ram[0x{{actor.X.Cell.Code.Operand:X2}}], ram[0x{{actor.X.Offset.Code.Operand:X2}}],
                    ram[0x{{actor.Y.Cell.Code.Operand:X2}}], ram[0x{{actor.Y.Offset.Code.Operand:X2}}]);

                private void Start(ReadOnlySpan<byte> ram, Direction direction, int next)
                {
                    before = Read(ram);
                    request = direction;
                    continuation = next;
                    blocked = false;
                    Requested?.Invoke(before, request);
                }

                private void Observe(int frame, int pc, int offset, Span<byte> ram, Span<byte> registers)
                {
                    if (pc == continuation)
                    {
                        continuation = -1;
                        var outcome = blocked switch { true => Outcome.Blocked, false => Outcome.Committed };
                        Finished?.Invoke(new Step(before, request, outcome, Read(ram)));
                    }
                    switch (pc)
                    {
            {{string.Join("\n", cases)}}
                    }
                }
            }
            """;
    }
}
