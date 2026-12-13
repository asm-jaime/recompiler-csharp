using System.Reflection;
using System.Security.Cryptography;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NesRecompiler.Host;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class GameModTests
{
    private DirectoryInfo root = null!;
    private DendyConsole console = null!;
    private string digest = "";
    private string package = "";
    private string manifest = "";
    private string trust = "";

    [SetUp]
    public void Prepare()
    {
        root = Directory.CreateTempSubdirectory();
        package = root.CreateSubdirectory("mods").FullName;
        trust = Path.Combine(root.FullName, "trusted-mods.txt");
        console = DendyConsole.PowerOn(new InstructionFixture().Cartridge([0x85, 2, 0x4C, 2, 0x80]));
        var code = """
            using System;
            public sealed class GameplayV1(string settings)
            {
                public void OnFrame(int frame, Span<byte> ram, Span<byte> pads)
                {
                    ram[3] = byte.Parse(settings);
                    pads[0] |= 128;
                    pads[1] = 16;
                    if (frame == 2)
                    {
                        throw new Exception("test");
                    }
                }

                public void BeforeInstruction(int frame, int pc, int offset, Span<byte> ram, Span<byte> registers)
                {
                    if (frame == 1 && pc == 0x8000 && offset == 0)
                    {
                        registers[0] = (byte)(ram[3] + 1);
                    }
                }
            }
            """;
        var references = new[] { typeof(object).Assembly, Assembly.Load("System.Runtime") }
            .Select(assembly => MetadataReference.CreateFromFile(assembly.Location));
        var compilation = CSharpCompilation.Create("Example", [CSharpSyntaxTree.ParseText(code)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.That(result.Success, Is.True, string.Join(Environment.NewLine, result.Diagnostics));
        var bytes = stream.ToArray();
        digest = Convert.ToHexString(SHA256.HashData(bytes));
        File.WriteAllBytes(Path.Combine(package, "test.dll"), bytes);
        manifest = $$$$"""
            {"contract":"nes.gameplay/1","profiles":{"{{{{console.ImageSha256.ToLowerInvariant()}}}}":{"settings":"41","frame":true,"before":["00000"]}}}
            """;
        File.WriteAllText(Path.Combine(package, "test.json"), manifest);
    }

    [TearDown]
    public void Remove()
    {
        root.Delete(true);
    }

    [Test]
    public void trusted_gameplay_mod_should_change_inputs_ram_and_accumulator_without_extra_cycles()
    {
        // Arrange
        File.WriteAllText(trust, digest.ToLowerInvariant());
        console.PlayerOne = 1;
        var program = new Loop();

        // Act
        new GameMods().Install(root.FullName, console);
        console.RunFrame(program);

        // Assert
        Assert.That(console.PlayerOne, Is.EqualTo(129));
        Assert.That(console.PlayerTwo, Is.EqualTo(16));
        Assert.That(console.Peek(2), Is.EqualTo(42));
        Assert.That(console.Peek(3), Is.EqualTo(41));
        Assert.That(console.Cycles, Is.EqualTo(27394));
    }

    [Test]
    public void throwing_mod_should_discard_partial_changes_and_stay_disabled()
    {
        // Arrange
        File.WriteAllText(trust, digest);
        var program = new Loop();
        new GameMods().Install(root.FullName, console);
        console.RunFrame(program);
        console.Write(3, 7);
        console.PlayerOne = 0;
        console.PlayerTwo = 0;

        // Act
        console.RunFrame(program);
        console.RunFrame(program);

        // Assert
        Assert.That(console.Peek(3), Is.EqualTo(7));
        Assert.That(console.PlayerOne, Is.Zero);
        Assert.That(console.PlayerTwo, Is.Zero);
    }

    [Test]
    public void loader_should_ignore_missing_or_wrong_trust_wrong_image_and_unknown_contract()
    {
        // Arrange
        var path = Path.Combine(package, "test.json");

        // Act
        new GameMods().Install(root.FullName, console);
        File.WriteAllText(trust, new string('F', 64));
        new GameMods().Install(root.FullName, console);
        File.WriteAllText(trust, digest);
        File.WriteAllText(path, manifest.Replace(console.ImageSha256.ToLowerInvariant(), new string('0', 64)));
        new GameMods().Install(root.FullName, console);
        File.WriteAllText(path, manifest.Replace("/1", "/2"));
        new GameMods().Install(root.FullName, console);
        File.WriteAllText(path, "{");
        new GameMods().Install(root.FullName, console);
        console.RunFrame(new Loop());

        // Assert
        Assert.That(console.Peek(2), Is.Zero);
        Assert.That(console.Peek(3), Is.Zero);
        Assert.That(console.PlayerOne, Is.Zero);
    }

    private sealed class Loop : IRecompiledProgram
    {
        public void Step(RecompiledMachine machine)
        {
            if (machine.ProgramCounter == 0x8000)
            {
                machine.StoreAccumulatorZeroPage(2);
                return;
            }
            machine.JumpAbsolute(0x8002);
        }
    }
}
