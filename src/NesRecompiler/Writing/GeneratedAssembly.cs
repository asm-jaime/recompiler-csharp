using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NesRecompiler.Runtime;

namespace NesRecompiler.Writing;

public sealed class GeneratedAssembly
{
    public Type CompileType(string source, string name, AssemblyLoadContext? context)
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
}
