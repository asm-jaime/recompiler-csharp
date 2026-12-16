using NesRecompiler.Host;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class KeyboardTests
{
    private byte[] InputImage()
    {
        var image = new NromImage();
        image.Bytes[0x400D] = 0x80;
        Convert.FromHexString("A9058D1640A9048D1640AD17408502A9068D1640AD174085034C0080").CopyTo(image.Bytes, 16);
        return image.Bytes;
    }

    [Test]
    public void subor_replay_should_select_active_low_key_columns_and_keep_the_second_gamepad()
    {
        // Arrange
        var cartridge = NromCartridge.FromINes(InputImage());
        var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var run = new FactRun(cartridge, program, null);

        // Act
        run.Play(5, ["1=00,01,-", "2=00,01,F2+C", "4=00,00,-", "5=00,00"]);

        // Assert
        Assert.That(run.Read(1, 2), Is.EqualTo(0x5F));
        Assert.That(run.Read(1, 3), Is.EqualTo(0x5E));
        Assert.That(run.Read(2, 2), Is.EqualTo(0x4F));
        Assert.That(run.Read(2, 3), Is.EqualTo(0x5C));
        Assert.That(run.Read(3, 3), Is.EqualTo(0x5C));
        Assert.That(run.Read(4, 3), Is.EqualTo(0x5E));
        Assert.That(run.Read(5, 3), Is.EqualTo(0x40));
    }

    [Test]
    public void subor_scan_should_advance_on_falling_column_edges_and_reset_on_pad_latch()
    {
        // Arrange
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(InputImage()));
        console.Keys = SuborKeys.Parse("F1+F3+Left+Down");
        console.Write(0x4016, 5);
        var columns = new List<int>();

        // Act
        for (var row = 0; row < 13; row++)
        {
            console.Write(0x4016, 4);
            console.Write(0x4016, 4);
            var low = console.Read(0x4017);
            console.Write(0x4016, 6);
            var high = console.Read(0x4017);
            columns.Add(((~low >> 1) & 15) | ((~high << 3) & 240));
        }
        console.Write(0x4016, 4);
        console.Write(0x4016, 6);
        var wrap = console.Read(0x4017);
        console.Write(0x4016, 4);
        console.Write(0x4016, 5);
        console.Write(0x4016, 4);
        console.Write(0x4016, 6);
        var reset = console.Read(0x4017);

        // Assert
        Assert.That(columns, Is.EqualTo(new[] { 0, 16, 0, 0, 136, 0, 0, 0, 16, 0, 0, 0, 0 }));
        Assert.That(wrap & 30, Is.EqualTo(30));
        Assert.That(reset & 30, Is.EqualTo(30));
    }

    [Test]
    public void subor_log_should_round_trip_only_changed_keys_and_reject_unknown_names()
    {
        // Arrange
        var cartridge = NromCartridge.FromINes(InputImage());
        var console = DendyConsole.PowerOn(cartridge);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        using var output = new StringWriter();
        var log = new InputLog(output);

        // Act
        console.Keys = SuborKeys.Parse("F2+C");
        log.Capture(console);
        console.RunFrame(program);
        log.Capture(console);
        console.RunFrame(program);
        console.Keys = SuborKeys.Parse("-");
        log.Capture(console);
        var lines = output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

        // Assert
        Assert.That(lines, Is.EqualTo(new[] { "1=00,00,F2+C", "3=00,00,-" }));
        Assert.That(Replay.Parse("3", lines).Keyboard[1], Is.EqualTo(SuborKeys.Parse("F2+C")));
        Assert.Throws<FormatException>(() => Replay.Parse("3", ["1=00,00,F200"]));
    }

    [Test]
    public void subor_checkpoint_should_restore_held_keys_and_log_the_release()
    {
        // Arrange
        var image = InputImage();
        var cartridge = NromCartridge.FromINes(image);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var folder = Directory.CreateTempSubdirectory();
        var input = Path.Combine(folder.FullName, "input.nes");
        var checkpoint = Path.Combine(folder.FullName, "checkpoint.txt");
        File.WriteAllBytes(input, image);
        var host = new GameHost();
        try
        {
            // Act
            var status = host.Run([input, "--record", folder.FullName, "2", "1=00,00,F2", "--save-state", "2",
                checkpoint, "--original"], program, cartridge.ImageSha256);

            // Assert
            Assert.That(status, Is.Zero);
            Assert.That(File.ReadAllText(checkpoint), Does.Contain("1=00,00,F2"));
            var run = new FactRun(cartridge, program, null);
            run.Play(4, ["4=00,00,-"], checkpoint: checkpoint);
            Assert.That(run.Read(3, 3), Is.EqualTo(0x5C));
            Assert.That(run.Read(4, 3), Is.EqualTo(0x5E));
        }
        finally
        {
            folder.Delete(true);
        }
    }
}
