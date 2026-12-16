using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace NesRecompiler.Tests;

public sealed class RuntimeTemplateTests
{
    [Test]
    public void standalone_runtime_should_compile_without_the_optional_video_transfer_template()
    {
        // Arrange
        var templates = Path.Combine(AppContext.BaseDirectory, "Runtime");
        var sources = Directory.EnumerateFiles(templates, "*.cs")
            .Where(file => Path.GetFileName(file) != "VideoTransfer.cs")
            .Select(file => CSharpSyntaxTree.ParseText(File.ReadAllText(file), path: file))
            .Append(CSharpSyntaxTree.ParseText("""
                global using System;
                global using System.Collections.Generic;
                global using System.IO;
                global using System.Linq;
                global using System.Net.Http;
                global using System.Threading;
                global using System.Threading.Tasks;
                """));
        var libraries = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var references = Directory.EnumerateFiles(libraries, "System.*.dll")
            .Select(file => MetadataReference.CreateFromFile(file));
        var compilation = CSharpCompilation.Create("StandaloneRuntime", sources, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        // Act
        var result = compilation.Emit(Stream.Null);

        // Assert
        Assert.That(compilation.GetTypeByMetadataName("NesRecompiler.Runtime.RecompiledMachine"), Is.Not.Null);
        Assert.That(result.Success, Is.True, string.Join(Environment.NewLine,
            result.Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)));
    }
}
