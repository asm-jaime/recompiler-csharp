using NesRecompiler.Host;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void rule_breakpoints_and_watches_should_name_the_executing_edit_and_preserve_checkpoint_replay_across_dma()
    {
        // Arrange
        var image = new NromImage();
        Convert.FromHexString("A9028520A9808D00204C0980A520F002C620A9028D1440AD164040").CopyTo(image.Bytes, 16);
        Convert.FromHexString("0C8000800C80").CopyTo(image.Bytes, 16 + 0x3FFA);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var baseline = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var files = Trace(cartridge, 4);
        var program = CompileGameSources(files);
        var directory = Directory.CreateTempSubdirectory();
        string PathOf(string path) => Path.Combine(directory.FullName, path);
        File.WriteAllBytes(PathOf("sample.nes"), image.Bytes);
        File.WriteAllText(PathOf("instructions.tsv"), files["instructions.tsv"]);
        var host = new GameHost(PathOf("instructions.tsv"));
        string Run(IRecompiledProgram game, string recording, params string[] options)
        {
            var output = Console.Out;
            using var log = new StringWriter();
            try
            {
                Console.SetOut(log);
                var status = host.Run([PathOf("sample.nes"), "--record", PathOf(recording), "4", "--original", .. options],
                    game, cartridge.ImageSha256);
                Assert.That(status, Is.Zero);
                return log.ToString();
            }
            finally
            {
                Console.SetOut(output);
            }
        }
        const string rule = "Update_00010_8010.Advance";

        // Act
        try
        {
            Run(baseline, "original");
            var watched = Run(program, "watched", "--watch-write", "0020", "--frames", "3", "--save-state", "2", PathOf("state"));
            Run(program, "resumed", "--load-state", PathOf("state"));
            var stopped = Run(program, "stopped", "--break-rule", rule, "--frames", "3", "--ram", "0020");

            // Assert
            const string location = "rule=Update_00010_8010.Advance edit=Rules/Update_00010_8010/Update.cs";
            Assert.That(watched, Does.Contain(location + " write=0020 value=01").And.Contain(location + " write=0020 value=00"));
            Assert.That(stopped, Does.Contain("frame=3 pc=8010").And.Contain(location + " break").And.Contain("ram=0020-0020 01"));
            Assert.That(File.ReadAllText(PathOf("original/events.log")), Does.Contain("Write 4014").And.Contain("Read 4016"));
            foreach (var name in new[] { "ram.bin", "frames.log", "pixels.bin", "audio.pcm", "events.log" })
            {
                var reference = File.ReadAllBytes(PathOf("original/" + name));
                Assert.That(File.ReadAllBytes(PathOf("watched/" + name)), Is.EqualTo(reference), name);
                var resumed = File.ReadAllBytes(PathOf("resumed/" + name));
                Assert.That(resumed.Length, Is.GreaterThan(0).And.LessThan(reference.Length), name);
                Assert.That(resumed, Is.EqualTo(reference[^resumed.Length..]), name);
            }
        }
        finally
        {
            directory.Delete(true);
        }
    }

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
