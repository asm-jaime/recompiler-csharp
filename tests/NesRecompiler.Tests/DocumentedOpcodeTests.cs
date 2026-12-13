using System.IO.Compression;
using System.Text.Json;

namespace NesRecompiler.Tests;

public sealed class DocumentedOpcodeTests
{
    [Test]
    public void generated_instructions_should_match_the_additional_nes6502_vectors()
    {
        // Arrange
        var vectors = new InstructionVectors(0);

        // Act
        var count = CheckCases(vectors.CheckDecoded);

        // Assert
        Assert.That(count, Is.EqualTo(142 * 32));
    }

    [Test]
    public void reference_instructions_should_match_the_additional_nes6502_vectors()
    {
        // Arrange
        var vectors = new InstructionVectors(0);

        // Act
        var count = CheckCases(vectors.CheckReference);

        // Assert
        Assert.That(count, Is.EqualTo(142 * 32));
    }

    private int CheckCases(Func<JsonElement, int> check)
    {
        var fixtures = Path.Combine(TestContext.CurrentContext.TestDirectory, "nes6502");
        var count = CheckFile(Path.Combine(fixtures, "additional.json.gz"), check);
        var directory = Environment.GetEnvironmentVariable("NES_FULL_VECTORS");
        if (!string.IsNullOrEmpty(directory))
        {
            var manifest = File.ReadAllLines(Path.Combine(fixtures, "additional.sha256"));
            Assert.That(manifest.Length, Is.EqualTo(142));
            foreach (var line in manifest)
            {
                var path = Path.Combine(directory, line[..2] + ".json.gz");
                TestContext.Progress.WriteLine(Path.GetFileName(path));
                Assert.That(CheckFile(path, check), Is.EqualTo(10000));
            }
        }
        return count;
    }

    private int CheckFile(string path, Func<JsonElement, int> check)
    {
        using var stream = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
        using var vectors = JsonDocument.Parse(stream);
        return check(vectors.RootElement);
    }
}
