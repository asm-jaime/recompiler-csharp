using System.Text.Json;

namespace Recompiler.Core;

public sealed class ModTemplate
{
    public void AddTo(Dictionary<string, string> files, string image, IEnumerable<string> targets)
    {
        files["Contracts/README.txt"] = Read("typed-mods.txt");
        files["Contracts/command.release.sh"] = Read("mod-release.sh");
        if (targets.FirstOrDefault() is not { } target)
        {
            return;
        }

        files["Contracts/Extra/Extra.csproj"] = """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
              </PropertyGroup>
              <ItemGroup>
                <Reference Include="Retro.Modding" HintPath="../Retro.Modding.dll" Private="false" />
                <None Update="Extra.json" CopyToOutputDirectory="PreserveNewest" />
              </ItemGroup>
            </Project>
            """;
        files["Contracts/Extra/Gameplay.cs"] = """
            using Retro.Modding;

            public sealed class Gameplay(string settings) : Modifier
            {
                private readonly long extra = long.Parse(settings, System.Globalization.CultureInfo.InvariantCulture);

                public override long Add(uint original) => extra;
            }
            """;
        var profile = new { target, settings = "1" };
        var manifest = new
        {
            contract = "retro.gameplay/1",
            id = "extra",
            operation = "Add",
            profiles = new Dictionary<string, object> { [image.ToLowerInvariant()] = profile }
        };
        files["Contracts/Extra/Extra.json"] = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
    }

    private string Read(string name)
    {
        using var reader = new StreamReader(typeof(ModTemplate).Assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd();
    }
}
