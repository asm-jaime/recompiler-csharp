using System.Security.Cryptography;

namespace NesRecompiler.Writing;

internal sealed partial class GameGuide
{
    private readonly Dictionary<string, string> checks = [];
    private readonly List<string> facts = [];
    private readonly SortedSet<byte> masks = [];

    private string Numbers(IEnumerable<int> values) =>
        "[" + string.Join(", ", values.Distinct().Order().Select(value => $"0x{value:X5}")) + "]";

    private string Matches(int address)
    {
        var values = map.Snapshots.Select(frame => frame[address]).ToArray();
        var hash = Convert.ToHexString(SHA256.HashData(values));
        return $"run.Matches(0x{address:X4}, \"{hash}\")";
    }

    private void WriteFacts(Dictionary<string, string> files)
    {
        var changes = new List<string>();
        for (var index = 0; index < map.Script.Count; index++)
        {
            var pads = map.Script[index];
            if (index == 0 || pads != map.Script[index - 1])
            {
                changes.Add($"\"{index + 1}={pads.First:X2},{pads.Second:X2}{pads.Keys.InputSuffix}\"");
            }
        }
        var statements = new List<string>();
        foreach (var mask in masks)
        {
            statements.Add($"        var probe{mask} = new FactRun(cartridge, new RecompiledProgram(), mods);");
            statements.Add($"        probe{mask}.Play({map.Script.Count}, script, {map.ProbeStart}, {mask});");
        }
        foreach (var label in facts)
        {
            statements.Add($"        run.Check(\"{label.Trim()}\", {checks[label]});");
        }
        files["Facts/GameFacts.cs"] = $$"""
            using NesRecompiler.Host;
            using NesRecompiler.Runtime;

            public sealed class GameFacts
            {
                public string[] Check(NromCartridge cartridge, string? mods)
                {
                    string[] script = [{{string.Join(", ", changes)}}];
                    var run = new FactRun(cartridge, new RecompiledProgram(), mods);
                    run.Play({{map.Script.Count}}, script);
            {{string.Join(Environment.NewLine, statements)}}
                    return run.Failures;
                }
            }
            """;
        files["Facts/Program.cs"] = $$"""
            using NesRecompiler.Runtime;

            if (args.Length is < 1 or > 2)
            {
                Console.Error.WriteLine("Usage: Facts image.nes [directory-with-approved-mods]");
                return 2;
            }
            var cartridge = NromCartridge.FromINes(File.ReadAllBytes(args[0]));
            var failures = new GameFacts().Check(cartridge, args.ElementAtOrDefault(1));
            foreach (var label in failures)
            {
                Console.WriteLine($"Changed {label}");
            }
            Console.WriteLine($"Dendy {{facts.Count}} facts, {failures.Length} changed");
            return failures.Length switch { 0 => 0, _ => 1 };
            """;
        files["Facts/Facts.csproj"] = """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <OutputType>Exe</OutputType>
                <ImplicitUsings>enable</ImplicitUsings>
                <Nullable>enable</Nullable>
              </PropertyGroup>
              <ItemGroup>
                <ProjectReference Include="../Game.csproj" />
              </ItemGroup>
            </Project>
            """;
    }
}
