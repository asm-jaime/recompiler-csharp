using NesRecompiler.Host;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void banked_trace_should_separate_controller_reads_and_mapper_writes_from_timed_code()
    {
        // Arrange
        var image = new NromImage(2);
        image.Bytes[6] = 0x40;
        Array.Fill(image.Bytes, (byte)2, 16, 32768);
        Convert.FromHexString("00E000E000E0").CopyTo(image.Bytes, 16 + 0x7FFA);
        Convert.FromHexString("A9068D0080AD16404C08E0").CopyTo(image.Bytes, 16 + 0x6000);
        var cartridge = NromCartridge.FromINes(image.Bytes);

        // Act
        var report = Trace(cartridge, 1)["recovery.tsv"];

        // Assert
        Assert.That(report, Does.Contain("E000\t06000\t06001\t\t1\tFallback\tBanked mapping")
            .And.Contain("E002\t06002\t06003\t06004\t1\tHardware\tDevice access\t1")
            .And.Contain("E005\t06005\t06006\t06007\t1\tHardware\tDevice access\t1"));
    }

    [Test]
    public void recovery_report_should_count_visits_per_mapped_fetch_and_keep_split_operands_in_timed_fallback()
    {
        // Arrange
        var image = new NromImage(2);
        image.Bytes[6] = 0x40;
        Array.Fill(image.Bytes, (byte)2, 16, 32768);
        Convert.FromHexString("00E000E000E0").CopyTo(image.Bytes, 16 + 0x7FFA);
        Convert.FromHexString("A9078D0080A9018D018020FF9F8520A9028D018020FF9F85214C19E0").CopyTo(image.Bytes, 16 + 0x6000);
        image.Bytes[16 + 0x1FFF] = 0xA9;
        Convert.FromHexString("2A60").CopyTo(image.Bytes, 16 + 0x2000);
        Convert.FromHexString("3860").CopyTo(image.Bytes, 16 + 0x4000);
        var banked = NromCartridge.FromINes(image.Bytes);
        var mirrors = Cartridge("20 0d 80 a9 00 85 20 20 0d c0 4c 0a 80 a5 20 d0 02 e6 20 60");
        var files = Trace(banked, 1);
        var program = CompileGameSources(files);
        var baseline = new SourceCompiler().Compile(new NesPipeline().CompileGame(banked).Source);
        List<BusAccess> Run(IRecompiledProgram game, List<byte> loads)
        {
            var console = DendyConsole.PowerOn(banked);
            var bus = new List<BusAccess>();
            console.Cpu.BusAccessed += bus.Add;
            console.AfterInstruction(0x1FFF, (frame, pc, offset, ram, state) => loads.Add(state.Accumulator));
            console.RunFrame(game);
            return bus;
        }

        // Act
        var loads = new List<byte>();
        var actual = Run(program, loads);
        var expected = Run(baseline, []);
        var mirrored = Trace(mirrors, 1);

        // Assert
        Assert.That(actual, Is.EqualTo(expected));
        Assert.That(loads, Is.EqualTo(new[] { 42, 56 }));
        var report = files["recovery.tsv"];
        Assert.That(report, Does.Contain("NES\tDendy\t9FFF\t01FFF\t02000\t\t1\tFallback\tSplit fetch")
            .And.Contain("NES\tDendy\t9FFF\t01FFF\t04000\t\t1\tFallback\tSplit fetch")
            .And.Contain("NES\tDendy\tA001\t02001\t\t\t1\tFallback\tBanked mapping"));
        Assert.That(mirrored["recovery.tsv"], Does.Contain("800F\t0000F\t00010\t\t1\tRule\tUpdate_00011_8011.CanUpdateFromZeroFlag")
            .And.Contain("C00F\t0000F\t00010\t\t1\tRule\tUpdate_00011_C011.CanUpdateFromZeroFlag"));
    }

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
