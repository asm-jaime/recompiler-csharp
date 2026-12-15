using NesRecompiler.Host;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void dendy_coverage_should_separate_portable_calls_from_live_carry_fallbacks()
    {
        // Arrange
        var image = new NromImage();
        Convert.FromHexString("A520186902852038A521D005E6214C03804C1180").CopyTo(image.Bytes, 16);
        Convert.FromHexString("008000800080").CopyTo(image.Bytes, 16 + 0x3FFA);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var program = CompileGameSources(Trace(cartridge, 1));
        var directory = Directory.CreateTempSubdirectory();
        var file = Path.Combine(directory.FullName, "sample.nes");
        var report = Path.Combine(directory.FullName, "rules.tsv");
        File.WriteAllBytes(file, image.Bytes);

        // Act
        var status = new GameHost().Run([file, "--record", directory.FullName, "1", "--coverage", report, "--original"],
            program, cartridge.ImageSha256);

        // Assert
        Assert.That(status, Is.Zero);
        Assert.That(File.ReadAllBytes(Path.Combine(directory.FullName, "ram.bin"))[0x20], Is.EqualTo(3));
        Assert.That(File.ReadAllLines(report), Is.EqualTo(new[]
        {
            "Console\tRegion\tCyclesPerFrame\tCPU\tPRG\tRule\tExecution\tVisits",
            "NES\tDendy\t35464\t8003\t00003\tUpdate_00003_8003.Update\tCalled\t1",
            "NES\tDendy\t35464\t8003\t00003\tUpdate_00003_8003.Update\tLive carry\t1"
        }));
        directory.Delete(true);
    }
}
