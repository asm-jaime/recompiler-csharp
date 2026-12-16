using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NesRecompiler.Decoding;
using NesRecompiler.Discovery;
using NesRecompiler.Runtime;
using NesRecompiler.Writing;

namespace NesRecompiler.Cli;

internal sealed class TraceCompiler
{
    private readonly InstructionWriter writer = new();

    public IRecompiledProgram Compile(NromCartridge cartridge, IReadOnlyList<Instruction> instructions,
        AssemblyLoadContext? context = null)
    {
        var copies = new CopyDiscovery(cartridge);
        var operations = instructions.Concat(copies.CharacterOperations()).DistinctBy(instruction => instruction.Opcode)
            .OrderBy(i => i.Opcode).ToArray();
        var declarations = operations.Select(instruction =>
        {
            var argument = instruction.HighOffset switch
            {
                null => "(byte)operand",
                _ => "operand"
            };
            return $"        public void Run_{instruction.Opcode:X2}(RecompiledMachine machine, ushort operand) {{ {writer.Write(instruction, argument)} }}";
        });
        var source = $$"""
            using NesRecompiler.Runtime;

            public sealed class TraceMethods
            {
            {{string.Join(Environment.NewLine, declarations)}}
            }
            """;
        var type = CompileType(source, "TraceMethods", context);
        var methods = Activator.CreateInstance(type);
        var actions = new Action<RecompiledMachine, ushort>[256];
        foreach (var instruction in operations)
        {
            actions[instruction.Opcode] = type.GetMethod($"Run_{instruction.Opcode:X2}")!
                .CreateDelegate<Action<RecompiledMachine, ushort>>(methods);
        }
        return new TraceProgram(cartridge, instructions, actions, copies);
    }

    public IRecompiledProgram Compile(string source, AssemblyLoadContext? context = null)
    {
        return (IRecompiledProgram)Activator.CreateInstance(CompileType(source, "RecompiledProgram", context))!;
    }

    private Type CompileType(string source, string name, AssemblyLoadContext? context)
    {
        var references = new[] { typeof(object).Assembly, Assembly.Load("System.Runtime"), typeof(RecompiledMachine).Assembly }
            .Select(assembly => MetadataReference.CreateFromFile(assembly.Location));
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release);
        var generated = CSharpCompilation.Create("TraceProgram", [CSharpSyntaxTree.ParseText(source)], references, options);
        using var stream = new MemoryStream();
        var result = generated.Emit(stream);
        if (!result.Success)
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, result.Diagnostics.Take(10)));
        }
        stream.Position = 0;
        var assembly = context?.LoadFromStream(stream) ?? Assembly.Load(stream.ToArray());
        return assembly.GetType(name, throwOnError: true)!;
    }

    private sealed class TraceProgram : IRecompiledProgram, ICopiedCodeTrace
    {
        private readonly record struct Call(Action<RecompiledMachine, ushort> Run, ushort Operand);
        private readonly Call[] calls;
        private readonly Dictionary<(int Offset, int NextBank), Call> split = [];
        private readonly NromCartridge cartridge;
        private readonly CopyDiscovery copies;
        private readonly Action<RecompiledMachine, ushort>[] methods;

        public TraceProgram(NromCartridge cartridge, IReadOnlyList<Instruction> instructions,
            Action<RecompiledMachine, ushort>[] actions, CopyDiscovery discovery)
        {
            this.cartridge = cartridge;
            copies = discovery;
            methods = actions;
            calls = new Call[cartridge.HasBankedProgram switch
            {
                true => cartridge.ProgramRom.Length,
                false => 32768
            }];
            foreach (var instruction in instructions)
            {
                var call = new Call(actions[instruction.Opcode], instruction.Operand);
                if (!cartridge.HasBankedProgram)
                {
                    calls[instruction.Address - 0x8000] = call;
                }
                else if (instruction.NextAddress > 8192)
                {
                    var last = instruction.HighOffset ?? instruction.OperandOffset!.Value;
                    split.Add((instruction.ProgramOffset, last >> 13), call);
                }
                else
                {
                    calls[instruction.ProgramOffset] = call;
                }
            }
        }

        public CopiedRoutine? StepCopy(RecompiledMachine machine)
        {
            if (copies.Find(machine) is not { } copy)
            {
                return null;
            }
            var pc = machine.ProgramCounter;
            var instruction = copy.Instructions[pc];
            if (copy.VideoLoads.Span.Contains(pc))
            {
                machine.LoadAccumulatorImmediate(machine.VideoBytesFrom(pc)[1]);
            }
            else if (copy.Region == "WRAM" && instruction.Operation == Operation.StoreAccumulatorAbsolute)
            {
                machine.StoreAccumulatorAbsolute(Ports.PpuData);
            }
            else if (copy.Region == "WRAM" && instruction.Operation == Operation.ReturnFromSubroutine)
            {
                machine.ReturnFromSubroutine();
            }
            else if (instruction.Operation == Operation.JumpIndirect)
            {
                machine.JumpThroughRam();
            }
            else
            {
                methods[instruction.Opcode](machine, instruction.Operand);
            }
            if (copy.VideoLoads.IsEmpty)
            {
                machine.ReportCopy(pc, copy.Names[pc]);
            }
            else
            {
                machine.ReportVideoTransfer(pc, copy.Names[pc]);
            }
            return copy;
        }

        public void Step(RecompiledMachine machine)
        {
            machine.RequireImage(cartridge.ImageSha256);
            copies.ObserveWrites(machine);
            if (machine.TryEnterInterrupt())
            {
                return;
            }
            if (machine.ProgramCounter < 0x8000)
            {
                if (StepCopy(machine) is null)
                {
                    machine.StepRamRoutine();
                }
                return;
            }
            var index = cartridge.HasBankedProgram switch
            {
                true => machine.ProgramOffset(0),
                false => machine.ProgramCounter - 0x8000
            };
            var call = calls[index];
            if (call.Run is null)
            {
                var displacement = 8192 - (index & 8191);
                if (!cartridge.HasBankedProgram || displacement > 2 || machine.ProgramCounter + displacement > 65535 ||
                    !split.TryGetValue((index, machine.ProgramOffset(displacement) >> 13), out call))
                {
                    throw machine.MissingInstruction();
                }
            }
            call.Run(machine, call.Operand);
        }
    }
}
