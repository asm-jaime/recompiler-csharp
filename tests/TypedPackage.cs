using System.Reflection;
using System.Security.Cryptography;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

internal sealed class TypedPackage
{
    public void Install(DirectoryInfo root, string manifest, string method)
    {
        var folder = root.CreateSubdirectory("mods").FullName;
        File.WriteAllText(Path.Combine(folder, "Typed.json"), manifest);
        var references = new[] { typeof(object).Assembly, Assembly.Load("System.Runtime"), typeof(Retro.Modding.Modifier).Assembly }
            .Select(assembly => MetadataReference.CreateFromFile(assembly.Location));
        var code = $$"""
            using Retro.Modding;

            public sealed class Gameplay : Modifier
            {
                public Gameplay(string settings)
                {
                }

                {{method}}
            }
            """;
        var compilation = CSharpCompilation.Create("Typed", [CSharpSyntaxTree.ParseText(code)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.That(result.Success, Is.True, string.Join("\n", result.Diagnostics));
        var bytes = stream.ToArray();
        File.WriteAllBytes(Path.Combine(folder, "Typed.dll"), bytes);
        File.WriteAllText(Path.Combine(root.FullName, "trusted-mods.txt"), Convert.ToHexString(SHA256.HashData(bytes)));
    }
}
