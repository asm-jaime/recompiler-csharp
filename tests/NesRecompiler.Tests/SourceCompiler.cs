using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

internal sealed class SourceCompiler
{
    public IRecompiledProgram Compile(string source)
    {
        var references = new[] { typeof(object).Assembly, Assembly.Load("System.Runtime"), typeof(RecompiledMachine).Assembly }
            .Select(assembly => MetadataReference.CreateFromFile(assembly.Location));
        var compilation = CSharpCompilation.Create("NromProgram", [CSharpSyntaxTree.ParseText(source)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.That(result.Success, Is.True, string.Join(Environment.NewLine, result.Diagnostics));
        var type = Assembly.Load(stream.ToArray()).GetType("RecompiledProgram", throwOnError: true)!;
        return (IRecompiledProgram)Activator.CreateInstance(type)!;
    }
}
