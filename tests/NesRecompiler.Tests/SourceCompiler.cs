using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

internal sealed class SourceCompiler
{
    public delegate void Hook(int frame, int pc, int offset, Span<byte> ram, Span<byte> registers);

    public Hook CompileHook(Dictionary<string, string> files, string rule)
    {
        var sources = new[] { files["Gameplay/Views.cs"], files["Gameplay/Adapter.cs"], rule };
        var references = new[] { typeof(object).Assembly, Assembly.Load("System.Runtime") }
            .Select(assembly => MetadataReference.CreateFromFile(assembly.Location));
        var compilation = CSharpCompilation.Create("TestMod", sources.Select(source => CSharpSyntaxTree.ParseText(source)),
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.That(result.Success, Is.True, string.Join(Environment.NewLine, result.Diagnostics));
        var type = Assembly.Load(stream.ToArray()).GetType("GameplayV1", true)!;
        return type.GetMethod("BeforeInstruction")!.CreateDelegate<Hook>(Activator.CreateInstance(type, ""));
    }

    public Func<byte, byte, byte, byte> CompileMod(Dictionary<string, string> files, string rule)
    {
        var hook = CompileHook(files, rule);
        return (index, value, target) =>
        {
            var ram = new byte[2048];
            ram[0x300 + index] = value;
            ram[0x10] = target;
            byte[] registers = [1, index, 0];
            hook(1, 0x8049, 0x49, ram, registers);
            return registers[0];
        };
    }

    public void RunExplanation(Dictionary<string, string> files, byte[] ram)
    {
        var type = CompileType(files["Gameplay/Views.cs"] + "\n" + files["Gameplay/Decisions.cs"] + """

            public sealed class RecompiledProgram
            {
                public void Explain(byte[] ram)
                {
                    new TraceExplanation().ChooseStep_00049_8049(new ChooseStep_00049_8049State(ram));
                }
            }
            """);
        type.GetMethod("Explain")!.Invoke(Activator.CreateInstance(type), [ram]);
    }

    public IRecompiledProgram Compile(string source)
    {
        return (IRecompiledProgram)Activator.CreateInstance(CompileType(source))!;
    }

    public Action<int, RecompiledMachine> CompileSteps(string body)
    {
        var type = CompileType($$"""
            using NesRecompiler.Runtime;

            public sealed class RecompiledProgram
            {
                public void Step(int index, RecompiledMachine machine)
                {
                    {{body}}
                }
            }
            """);
        return type.GetMethod("Step")!.CreateDelegate<Action<int, RecompiledMachine>>(Activator.CreateInstance(type));
    }

    public string[] CheckFacts(Dictionary<string, string> files, NromCartridge cartridge)
    {
        var sources = files.Where(file => file.Key.EndsWith(".cs") && !file.Key.StartsWith("Facts/"))
            .Select(file => file.Value).Append(files["Facts/GameFacts.cs"]);
        var references = new[] { typeof(object).Assembly, Assembly.Load("System.Runtime"), Assembly.Load("System.Collections"),
            typeof(RecompiledMachine).Assembly, typeof(Host.GameHost).Assembly }.Select(assembly => MetadataReference.CreateFromFile(assembly.Location));
        var compilation = CSharpCompilation.Create("GameFacts", sources.Select(source => CSharpSyntaxTree.ParseText(source)),
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.That(result.Success, Is.True, string.Join(Environment.NewLine, result.Diagnostics));
        var type = Assembly.Load(stream.ToArray()).GetType("GameFacts", throwOnError: true)!;
        return (string[])type.GetMethod("Check")!.Invoke(Activator.CreateInstance(type), [cartridge, null])!;
    }

    private Type CompileType(string source)
    {
        var references = new[] { typeof(object).Assembly, Assembly.Load("System.Runtime"), typeof(RecompiledMachine).Assembly }
            .Select(assembly => MetadataReference.CreateFromFile(assembly.Location));
        var compilation = CSharpCompilation.Create("NromProgram", [CSharpSyntaxTree.ParseText(source)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.That(result.Success, Is.True, string.Join(Environment.NewLine, result.Diagnostics));
        return Assembly.Load(stream.ToArray()).GetType("RecompiledProgram", throwOnError: true)!;
    }
}
