using System.IO.Compression;
using System.Text.Json;

namespace NesRecompiler.Tests;

public sealed class UnofficialOpcodeTests
{
    [Test]
    public void generated_unofficial_instructions_should_match_nes6502_bus_and_state_vectors()
    {
        // Arrange
        var fixtures = Path.Combine(TestContext.CurrentContext.TestDirectory, "nes6502");
        var directory = Environment.GetEnvironmentVariable("NES_FULL_VECTORS");
        var vectors = new InstructionVectors(0);

        // Act
        var count = CheckFile(Path.Combine(fixtures, "unofficial.json.gz"));
        if (!string.IsNullOrEmpty(directory))
        {
            foreach (var line in File.ReadLines(Path.Combine(fixtures, "unofficial.sha256")))
            {
                count += CheckFile(Path.Combine(directory, line[..2] + ".json.gz"));
            }
        }

        // Assert
        var expected = 93 * 32;
        if (!string.IsNullOrEmpty(directory))
        {
            expected += 93 * 10000;
        }
        Assert.That(count, Is.EqualTo(expected));

        int CheckFile(string path)
        {
            using var stream = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
            using var cases = JsonDocument.Parse(stream);
            return vectors.CheckDecoded(cases.RootElement);
        }
    }

    [Test]
    public void live_jam_should_halt_with_opcode_and_address_instead_of_running_fallthrough()
    {
        // Arrange
        var image = new NromImage();
        Array.Fill(image.Bytes, (byte)2, image.ProgramStart, 16384);
        image.Bytes[16] = 0xD2;
        image.Bytes[0x400C] = 0;
        image.Bytes[0x400D] = 0x80;
        var cartridge = Runtime.NromCartridge.FromINes(image.Bytes);
        var machine = new Runtime.RecompiledMachine(cartridge);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge, forTrace: true).Source);

        // Act
        Action step = () => program.Step(machine);

        // Assert
        Assert.That(step, Throws.TypeOf<InvalidOperationException>()
            .With.Message.Contains("JAM").And.Message.Contains("$D2").And.Message.Contains("$8000"));
    }
}
