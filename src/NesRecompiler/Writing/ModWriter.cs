using System.Text.Json;
using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private readonly List<string> adapters = [];
    private readonly List<string> rules = [];
    private readonly SortedSet<string> offsets = [];
    private readonly Dictionary<string, string> symbols = [];
    private readonly List<string> summary = [];

    private readonly HashSet<(string Scope, string Name)> assigned = [];

    private string Symbol(string key, string original)
    {
        var name = names?.GetValueOrDefault(key) ?? original;
        var scope = "";
        var separator = key.IndexOf('.');
        if (separator >= 0)
        {
            scope = symbols[key[..separator]];
        }
        if (name.Length == 0 || !char.IsAsciiLetterUpper(name[0]) ||
            name.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '_') ||
            name is "StepDirection" or "StepExample" or "DrawingExample" or "P1Probe" or
                "At" or "Index" or "StoredX" or "StoredY" or "BeforeInstruction" or "GameplayV1" or
                "GetType" or "ToString" or "GetHashCode" or "Equals" or "TraceExplanation" or "Finalize" or "MemberwiseClone" ||
            name == scope || name == scope + "State" || name == scope + "Entry" || !assigned.Add((scope, name)))
        {
            throw new InvalidDataException($"Expected a distinct PascalCase identifier for {key}.");
        }
        symbols.Add(key, name);
        return name;
    }

    private void AddHook(TraceSite site, string name, string type, string parameters = "", string arguments = "", string guard = "")
    {
        offsets.Add($"{site.Code.ProgramOffset:X5}");
        var result = type switch { "byte" => "registers[0]", _ => $"({type})registers[0]" };
        adapters.Add($$"""
                    if (offset == 0x{{site.Code.ProgramOffset:X5}} && pc == 0x{{site.Pc:X4}}{{guard}})
                    {
                        var state = new {{name}}State(ram);
                        registers[0] = (byte){{name}}(frame, state{{arguments}}, {{result}});
                    }
            """);
        rules.Add($$"""
                private {{type}} {{name}}(int frame, {{name}}State state{{parameters}}, {{type}} result)
                {
                    return result;
                }
            """);
    }

    private void WriteNames(Dictionary<string, string> files)
    {
        files["names.json"] = JsonSerializer.Serialize(symbols, new JsonSerializerOptions { WriteIndented = true });
    }

    private void WriteMod(Dictionary<string, string> files, string image)
    {
        WriteNames(files);
        files["Gameplay/Rule.cs"] = $$"""
            public sealed partial class GameplayV1
            {
            {{string.Join("\n\n", rules)}}
            }
            """;
        files["Gameplay/Adapter.cs"] = $$"""
            using System;

            public sealed partial class GameplayV1
            {
                public GameplayV1(string settings)
                {
                }

                public void BeforeInstruction(int frame, int pc, int offset, Span<byte> ram, Span<byte> registers)
                {
            {{string.Join("\n", adapters)}}
                }
            }
            """;
        files["Gameplay/ContextMod.json"] = $$"""
            {
              "contract": "nes.gameplay/1",
              "profiles": {
                "{{image.ToLowerInvariant()}}": {
                  "before": {{JsonSerializer.Serialize(offsets)}}
                }
              }
            }
            """;
        files["Gameplay/ContextMod.csproj"] = """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <Nullable>enable</Nullable>
              </PropertyGroup>
              <ItemGroup>
                <Compile Remove="Decisions.cs" />
              </ItemGroup>
            </Project>
            """;
        var input = map.Script.Select((pads, index) => (pads, index))
            .Where(item => item.index == 0 || item.pads != map.Script[item.index - 1])
            .Select(item => $"{item.index + 1}={item.pads.First:X2},{item.pads.Second:X2}{item.pads.Keys.InputSuffix}");
        files["gameplay-input.txt"] = string.Join(Environment.NewLine, input);
        files["Gameplay/README.txt"] = $$"""
            Dendy | observed decisions
            {{string.Join("\n", summary)}}

            Decisions.cs explains parts of observed paths. The game still executes Recompiled/.
            Views.cs reads live state at the hook. Adapter.cs supplies the result before use.
            The mod runs Rule.cs. The original return preserves the choice. Other paths and other
            mods can still affect the outcome. Inspect decisions.tsv for executable sources,
            branches.tsv for unseen edges and choices.tsv for dispatch samples (up to 1024
            per site, decimal coordinates). Confirm interpretations in another encounter.
            X and Y initially name register arguments. A possible update may be blocked.
            Comparisons are individual tests. Intervening logic and other branches are omitted.

            From the game directory with your original rom.nes, use a fresh sibling directory.
            These Bash examples assume a new mod name and unused recording paths.
              cp -R Gameplay ../ContextMod
              dotnet build Game.csproj -c Release
              out=bin/Release/net10.0
              dotnet "$out/Game.dll" rom.nes --record before {{map.Script.Count}} --input gameplay-input.txt --no-mods

            Edit ../ContextMod/Rule.cs and review the code. DLLs have full local access.
              dotnet build ../ContextMod -c Release
              mkdir -p "$out/mods"
              cp -n "../ContextMod/$out/ContextMod.dll" ../ContextMod/ContextMod.json "$out/mods/"
              sha256sum "$out/mods/ContextMod.dll"
            After review, append only that approved digest to bin/Release/net10.0/trusted-mods.txt.
            Check gameplay-mods.txt before replacing existing pairs or approvals.
              dotnet "$out/Game.dll" rom.nes --record after {{map.Script.Count}} --input gameplay-input.txt
            Move both ContextMod files out of mods/ and remove their trust entry to undo.
              dotnet "$out/Game.dll" rom.nes --record undo {{map.Script.Count}} --input gameplay-input.txt
              for file in ram.bin frames.log events.log pixels.bin audio.pcm; do cmp "before/$file" "undo/$file"; done
            Other approved mods affect normal runs. Isolate the pair for comparisons.
            """;
    }
}
