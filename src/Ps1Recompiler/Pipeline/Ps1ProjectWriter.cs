using System.Security.Cryptography;
using System.Text;
using Ps1Recompiler.Discovery;
using Ps1Recompiler.Runtime.Disc;
using Recompiler.Core;

namespace Ps1Recompiler;

public sealed record Ps1Project(string BootPath, int Programs, int Functions, int Loops, int Fields, int Rules, int Files);

public sealed class Ps1ProjectWriter
{
    public Ps1Project Write(IDiscImage disc, string title, string output, IReadOnlyDictionary<string, byte[]> support, Action<string, LoadedCodeTrace>? trace = null)
    {
        var files = new DiscFiles(disc);
        var bootPath = files.BootPath();
        var boot = files.Find(bootPath) ?? throw new InvalidDataException($"The disc has no file named {bootPath}.");
        var executable = files.Read(boot);
        var image = Convert.ToHexStringLower(SHA256.HashData(executable));
        var program = new ProgramImage(executable);
        var loaded = new LoadedCodeTrace(program);
        trace?.Invoke(bootPath, loaded);
        var pipeline = new Ps1Pipeline();
        var parts = loaded.Images.Select((part, index) => Part($"Loaded{index + 1:D2}", pipeline.Compile(part), [])).ToList();
        parts.Insert(0, Part("", pipeline.Compile(program, loaded.ProgramEntries), [.. parts.Select(part => part.Scope)]));
        var sources = new Dictionary<string, string>(parts.SelectMany(part => part.Written.Files))
        {
            ["Game.csproj"] = """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net10.0</TargetFramework>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <Nullable>enable</Nullable>
                    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
                    <ConcurrentGarbageCollection>false</ConcurrentGarbageCollection>
                    <TieredPGO>false</TieredPGO>
                    <RunAnalyzers>false</RunAnalyzers>
                    <DebugType>none</DebugType>
                  </PropertyGroup>
                  <ItemGroup>
                    <Reference Include="Retro.Modding" HintPath="Contracts/Retro.Modding.dll" />
                    <EmbeddedResource Include="Host/Bios/openbios.bin" LogicalName="openbios.bin" />
                    <Content Include="mods/**" CopyToOutputDirectory="Always" CopyToPublishDirectory="PreserveNewest" />
                    <Compile Remove="Contracts/**;mods/**;artifacts/**;tests.unit/**" />
                  </ItemGroup>
                </Project>

                """,
            ["Directory.Build.props"] = "<Project>\n</Project>\n",
            [".gitignore"] = "bin/\nobj/\nartifacts/\n*.mcd\n*.bin\n*.cue\n*.iso\n*.chd\n!Host/Bios/openbios.bin\ncommand.release.settings\n",
            ["Program.cs"] = $"return new Ps1Recompiler.Host.GameHost({Quote(title)}, {Quote(bootPath)}, new RecompiledGame.RecompiledProgram(), {Quote(image)}).Main(args);\n"
        };
        foreach (var (path, content) in new GameGuide(title, bootPath, image, program.Entry, parts).Files())
        {
            sources.Add(path, content);
        }

        new ModTemplate().AddTo(sources, image, parts.SelectMany(part => part.Written.Amounts.Targets).Distinct().Order(StringComparer.Ordinal));
        var contents = sources.ToDictionary(source => source.Key, source => Encoding.UTF8.GetBytes(source.Value));
        contents["Contracts/Retro.Modding.dll"] = File.ReadAllBytes(typeof(Retro.Modding.Modifier).Assembly.Location);
        foreach (var (path, content) in support)
        {
            contents[path] = content;
        }

        foreach (var (path, content) in contents)
        {
            var target = Path.Combine(output, path);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllBytes(target, content);
            if (path.EndsWith(".sh") && !OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(target, (UnixFileMode)0b111_101_101);
            }
        }

        return new Ps1Project(bootPath, parts.Count, parts.Sum(part => part.Written.Functions.Count),
            parts.Sum(part => part.Written.Functions.Sum(function => function.Regions.Count(region => region.Loops))),
            parts.Sum(part => part.Compilation.Analysis.Loose.Count + part.Compilation.Analysis.Groups.Sum(group => group.Fields.Count)),
            parts.Sum(part => part.Compilation.Analysis.Updates.Count), contents.Count);
    }

    private ProgramPart Part(string scope, Compilation<ProgramMap, ProgramData> compilation, IReadOnlyList<string> loaded)
    {
        return new ProgramPart(scope, compilation, new ProgramWriter(scope).Write(compilation, loaded));
    }

    private string Quote(string value)
    {
        return $"\"{value.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"";
    }
}
