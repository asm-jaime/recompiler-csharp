using System.Diagnostics;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void recovered_gameplay_should_run_in_plain_dotnet_without_console_or_rom()
    {
        // Arrange
        var cartridge = TurningActors();
        var files = Trace(cartridge, 4);
        const string path = "Rules/Actor_0300_0310/Movement.cs";

        // Act
        var original = PlayTurn(cartridge, files);
        CheckIsolatedMovement(files, false);
        files[path] = files[path].Replace("=> !blocked;", "=> false;");
        var restricted = PlayTurn(cartridge, files);
        CheckIsolatedMovement(files, true);

        // Assert
        Assert.That(original, Is.EqualTo((20, 24, 57, 20, 57)));
        Assert.That(restricted, Is.EqualTo((19, 24, 56, 19, 56)));
    }

    private (int X, int Y, int OtherY, int ScreenX, int OtherScreenY) PlayTurn(
        NromCartridge cartridge, Dictionary<string, string> files)
    {
        var program = CompileGameSources(files);
        var console = DendyConsole.PowerOn(cartridge);
        console.RunFrame(program);
        console.RunFrame(program);
        return (console.Peek(0x300), console.Peek(0x310), console.Peek(0x312), console.Peek(0x203), console.Peek(0x204));
    }

    private void CheckIsolatedMovement(Dictionary<string, string> files, bool restricted)
    {
        var directory = Directory.CreateTempSubdirectory("portable-motion-");
        try
        {
            var library = directory.CreateSubdirectory("Rules");
            foreach (var (path, source) in files.Where(file => file.Key.StartsWith("Rules/") && file.Key.EndsWith(".cs")))
            {
                var target = Path.Combine(directory.FullName, path);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllText(target, source);
            }
            File.WriteAllText(Path.Combine(library.FullName, "Rules.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net10.0</TargetFramework>
                    <CheckForOverflowUnderflow>true</CheckForOverflowUnderflow>
                  </PropertyGroup>
                </Project>
                """);
            var tests = directory.CreateSubdirectory("Checks");
            File.WriteAllText(Path.Combine(tests.FullName, "Checks.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net10.0</TargetFramework>
                    <OutputType>Exe</OutputType>
                    <EnableNUnitRunner>true</EnableNUnitRunner>
                    <IsTestProject>true</IsTestProject>
                  </PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="../Rules/Rules.csproj" />
                    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="18.8.1" />
                    <PackageReference Include="NUnit" Version="4.6.1" />
                    <PackageReference Include="NUnit3TestAdapter" Version="6.2.0" />
                  </ItemGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(tests.FullName, "MovementTests.cs"), $$"""
                using NUnit.Framework;
                using Recovered.Actor_0300_0310;

                public sealed class MovementTests
                {
                    [Test]
                    public void movement_should_apply_input_and_world_conditions()
                    {
                        // Arrange
                        var movement = new Movement();
                        var actor = new Actor(1, Direction.Right, Direction.Down, new Position(18, 23));
                        var other = new Actor(2, Direction.Left, Direction.Left, new Position(0, 32));
                        var world = new World { BlockedSlots = [1] };

                        // Act
                        var idle = movement.Update(actor with { Request = Direction.None }, world);
                        var turn = movement.Update(actor, world);
                        var wrap = movement.Update(other, world);
                        var step = movement.Update(turn.Actor, new World());

                        // Assert
                        Assert.That(idle.Outcome, Is.EqualTo(Outcome.Idle));
                        Assert.That(idle.Actor.Position, Is.EqualTo(actor.Position));
                        Assert.That(idle.Actor.Facing, Is.EqualTo(Direction.Down));
                        Assert.That(turn.Actor.Facing, Is.EqualTo(Direction.Right));
                        Assert.That(turn.Actor.Position, Is.EqualTo(new Position(18, 24)));
                        Assert.That(turn.Outcome, Is.EqualTo(Outcome.Blocked));
                        Assert.That(wrap.Actor.Position, Is.EqualTo(new Position({{restricted switch { true => 0, _ => 255 }}}, 32)));
                        Assert.That(step.Outcome, Is.EqualTo(Outcome.{{restricted switch { true => "Blocked", _ => "Committed" }}}));
                        Assert.That(step.Actor.Position, Is.EqualTo(new Position({{restricted switch { true => 18, _ => 19 }}}, 24)));
                        Assert.That(movement.Draw(step.Actor, 5), Is.EqualTo(new Drawing(1, 5, step.Actor.Position)));
                        foreach (var reference in typeof(Actor).Assembly.GetReferencedAssemblies())
                        {
                            Assert.That(reference.Name, Does.StartWith("System."));
                        }
                    }
                }
                """);
            var start = new ProcessStartInfo("dotnet", "run -p:NuGetAudit=false")
            {
                WorkingDirectory = tests.FullName,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var process = Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            Assert.That(process.ExitCode, Is.Zero, stdout.Result + stderr.Result);
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
