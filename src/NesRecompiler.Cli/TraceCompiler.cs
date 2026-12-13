using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NesRecompiler.Runtime;

namespace NesRecompiler.Cli;

internal sealed class TraceCompiler
{
    public IRecompiledProgram Compile(string source)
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
        var type = Assembly.Load(stream.ToArray()).GetType("RecompiledProgram", throwOnError: true)!;
        return (IRecompiledProgram)Activator.CreateInstance(type)!;
    }
}
