using NesRecompiler.Host;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class DebugReplayTests
{
    private DirectoryInfo directory = null!;
    private NromCartridge cartridge = null!;
    private IRecompiledProgram program = null!;

    private string FileName(string name) => Path.Combine(directory.FullName, name);

    [SetUp]
    public void SetUp()
    {
        directory = Directory.CreateTempSubdirectory();
        var image = new NromImage();
        image.Bytes[0x400D] = 0x80;
        Convert.FromHexString("A92A8D02184C0580").CopyTo(image.Bytes, 16);
        File.WriteAllBytes(FileName("image.nes"), image.Bytes);
        cartridge = NromCartridge.FromINes(image.Bytes);
        var compilation = new NesPipeline().CompileGame(cartridge);
        program = new SourceCompiler().Compile(compilation.Source);
        var map = new Discovery.ExecutionMap(cartridge, compilation.Instructions);
        map.UseStaticEntries();
        File.WriteAllText(FileName("instructions.tsv"), new ProjectSource().Write(compilation, cartridge, map)["instructions.tsv"]);
    }

    [TearDown]
    public void TearDown()
    {
        directory.Delete(true);
    }

    private int Record(string folder, params string[] options)
    {
        return new GameHost(FileName("instructions.tsv")).Run([FileName("image.nes"), "--record", FileName(folder), "4", "--original", .. options],
            program, cartridge.ImageSha256);
    }

    [Test]
    public void watch_write_should_report_pc_routine_and_value_without_changing_the_replay()
    {
        // Arrange
        Assert.That(Record("plain"), Is.Zero);
        var output = Console.Out;
        using var log = new StringWriter();

        // Act
        try
        {
            Console.SetOut(log);
            Assert.That(Record("watch", "--watch-write", "0002", "--frames", "1-1", "--ram", "0001-0002"), Is.Zero);
        }
        finally
        {
            Console.SetOut(output);
        }

        // Assert
        Assert.That(log.ToString(), Does.Contain("frame=1 pc=8002 prg=00002 routine=Reset").And.Contain("write=0002 value=2A"));
        Assert.That(log.ToString(), Does.Contain("ram=0001-0002 00 2A"));
        foreach (var file in Directory.GetFiles(FileName("plain")))
        {
            Assert.That(File.ReadAllBytes(Path.Combine(FileName("watch"), Path.GetFileName(file))), Is.EqualTo(File.ReadAllBytes(file)));
        }
    }

    [Test]
    public void ram_dump_should_match_the_recording_at_an_instruction_crossing_the_boundary()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes[0x400D] = 0x80;
        Convert.FromHexString("EAA500E6024C0380").CopyTo(image.Bytes, 16);
        File.WriteAllBytes(FileName("image.nes"), image.Bytes);
        cartridge = NromCartridge.FromINes(image.Bytes);
        program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var output = Console.Out;
        using var log = new StringWriter();

        // Act
        try
        {
            Console.SetOut(log);
            Assert.That(Record("dump", "--ram", "0002", "--frames", "1"), Is.Zero);
        }
        finally
        {
            Console.SetOut(output);
        }

        // Assert
        var value = File.ReadAllBytes(FileName("dump/ram.bin"))[2];
        Assert.That(log.ToString(), Does.Contain($"frame=1 ram=0002-0002 {value:X2}"));
    }

    [Test]
    public void breakpoint_should_link_to_the_generated_source_line()
    {
        // Arrange
        var output = Console.Out;
        using var log = new StringWriter();

        // Act
        try
        {
            Console.SetOut(log);
            Assert.That(Record("source", "--break", "00002"), Is.Zero);
        }
        finally
        {
            Console.SetOut(output);
        }

        // Assert
        Assert.That(log.ToString(), Does.Contain("source=Recompiled/Reset.cs:11"));
    }

    [Test]
    public void missing_input_path_should_give_an_actionable_error()
    {
        // Arrange
        string[] changes = ["--input"];

        // Act
        var error = Assert.Throws<FormatException>(() => Replay.Parse("10", changes));

        // Assert
        Assert.That(error!.Message, Does.Contain("--input"));
    }

    [Test]
    public void break_should_stop_before_the_selected_store_and_show_ram()
    {
        // Arrange
        var output = Console.Out;
        using var log = new StringWriter();

        // Act
        try
        {
            Console.SetOut(log);
            Assert.That(Record("break", "--break", "00002", "--ram", "0002"), Is.Zero);
        }
        finally
        {
            Console.SetOut(output);
        }

        // Assert
        Assert.That(log.ToString(), Does.Contain("pc=8002 prg=00002 routine=Reset A=2A").And.Contain("ram=0002-0002 00"));
        Assert.That(new FileInfo(FileName("break/ram.bin")).Length, Is.Zero);
    }

    [Test]
    public void load_state_should_continue_with_the_same_ram_and_frames_as_an_uninterrupted_run()
    {
        // Arrange
        Assert.That(Record("plain", "2=80", "4=00"), Is.Zero);

        // Act
        Assert.That(Record("save", "2=80", "--save-state", "2", FileName("state")), Is.Zero);
        Assert.That(Record("loaded", "4=00", "--load-state", FileName("state")), Is.Zero);

        // Assert
        foreach (var file in new[] { "ram.bin", "pixels.bin", "audio.pcm", "frames.log" })
        {
            var plain = File.ReadAllBytes(FileName("plain/" + file));
            var loaded = File.ReadAllBytes(FileName("loaded/" + file));
            Assert.That(loaded.Length, Is.Positive.And.LessThan(plain.Length));
            Assert.That(loaded, Is.EqualTo(plain[^loaded.Length..]));
        }
        Assert.That(new FileInfo(FileName("loaded/ram.bin")).Length, Is.EqualTo(4096));
    }

    [Test]
    public void play_input_log_should_replay_to_the_same_frame_state()
    {
        // Arrange
        var input = FileName("pads.txt");
        var console = DendyConsole.PowerOn(cartridge);
        using (var output = File.CreateText(input))
        {
            var log = new InputLog(output);
            foreach (var mask in new byte[] { 0, 128, 128, 0 })
            {
                console.PlayerOne = mask;
                console.PlayerTwo = (byte)(mask >> 6);
                log.Capture(console);
                console.RunFrame(program);
            }
        }
        Assert.That(File.ReadAllLines(input), Is.EqualTo(new[] { "1=00,00", "2=80,02", "4=00,00" }));
        Assert.That(Record("manual", "2=80", "4=00"), Is.Zero);

        // Act
        var result = Record("logged", "--input", input);

        // Assert
        Assert.That(result, Is.Zero);
        Assert.That(File.ReadAllLines(FileName("logged/frames.log")), Is.EqualTo(File.ReadAllLines(FileName("manual/frames.log"))));
    }
}
