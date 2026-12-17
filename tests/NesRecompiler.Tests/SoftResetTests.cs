using NesRecompiler.Discovery;
using NesRecompiler.Host;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class SoftResetTests
{
    private sealed class Trace(IRecompiledProgram program) : IRecompiledProgram
    {
        private RecompiledMachine? attached;
        public List<BusAccess> Accesses { get; } = [];

        public void Step(RecompiledMachine machine)
        {
            if (attached != machine)
            {
                attached = machine;
                machine.BusAccessed += Accesses.Add;
            }
            program.Step(machine);
        }
    }

    private NromImage ResetImage()
    {
        var image = new NromImage();
        image.Bytes[0x400D] = 0x80;
        var code = Convert.FromHexString(
            "85108611841208688513BA8614AD15408515AD02208516E602AD16408517AD00608518" +
            "A9408D1740A9018D15408D1640A93F8D0040A9808D02408D0340A9A58D0060" +
            "A2019A38F858A076A245A9A14C4E80");
        code.CopyTo(image.Bytes, image.ProgramStart);
        return image;
    }

    [Test]
    public void soft_reset_should_read_the_interrupted_pc_and_wrap_the_stack_without_writing()
    {
        // Arrange
        var image = ResetImage();
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var trace = new Trace(new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source));
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var input = Path.Combine(folder.FullName, "image.nes");
            File.WriteAllBytes(input, image.Bytes);

            // Act
            var result = new GameHost().Run([input, "--record", folder.FullName, "4", "--original", "1=01", "2=reset"],
                trace, cartridge.ImageSha256);

            // Assert
            Assert.That(result, Is.Zero);
            var reset = trace.Accesses.Skip(62856 - 7).Take(7).ToArray();
            Assert.That(reset.Select(access => access.Kind), Is.All.EqualTo(BusAccessKind.Read));
            Assert.That(reset.Select(access => access.Address),
                Is.EqualTo(new ushort[] { 0x8050, 0x8050, 0x101, 0x100, 0x1FF, 0xFFFC, 0xFFFD }));
            var frames = File.ReadAllBytes(Path.Combine(folder.FullName, "ram.bin"));
            Assert.That(frames.Length, Is.EqualTo(8192));
            Assert.That(frames[4098], Is.EqualTo(2));
            Assert.That(frames[4112..4121], Is.EqualTo(Convert.FromHexString("A14576BDFE000041A5")));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Test]
    public void soft_reset_should_cut_a_read_modify_write_before_the_final_store()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes[0x400D] = 0x80;
        Convert.FromHexString("A9008502E6024C0480").CopyTo(image.Bytes, image.ProgramStart);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var trace = new Trace(new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source));
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var input = Path.Combine(folder.FullName, "image.nes");
            File.WriteAllBytes(input, image.Bytes);

            // Act
            var result = new GameHost().Run([input, "--record", folder.FullName, "2", "--original", "1=reset"],
                trace, cartridge.ImageSha256);

            // Assert
            Assert.That(result, Is.Zero);
            var edge = DendyConsole.FirstFrameCycles - 7;
            Assert.That(trace.Accesses[edge - 1], Is.EqualTo(new BusAccess(edge, BusAccessKind.Write, 2, 94)));
            Assert.That(trace.Accesses[edge].Kind, Is.EqualTo(BusAccessKind.Read));
            Assert.That(trace.Accesses[edge].Address, Is.EqualTo(0x8006));
            Assert.That(File.ReadAllBytes(Path.Combine(folder.FullName, "ram.bin"))[2], Is.EqualTo(94));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Test]
    public void soft_reset_should_survive_a_checkpoint_on_the_button_frame()
    {
        // Arrange
        var image = ResetImage();
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var input = Path.Combine(folder.FullName, "image.nes");
            var checkpoint = Path.Combine(folder.FullName, "save");
            var resumed = Path.Combine(folder.FullName, "resumed");
            File.WriteAllBytes(input, image.Bytes);
            var host = new GameHost();

            // Act
            var result = host.Run([input, "--record", folder.FullName, "6", "--original", "2=01", "2=reset",
                "3=reset", "--save-state", "2", checkpoint], program, cartridge.ImageSha256);

            // Assert
            Assert.That(result, Is.Zero);
            Assert.That(host.Run([input, "--record", resumed, "6", "--original", "--load-state", checkpoint,
                "3=reset"], program, cartridge.ImageSha256), Is.Zero);
            var ram = File.ReadAllBytes(Path.Combine(resumed, "ram.bin"));
            Assert.That(ram.Length, Is.EqualTo(4 * 2048));
            Assert.That(ram[2], Is.EqualTo(2));
            Assert.That(ram[2050], Is.EqualTo(3));
            foreach (var name in new[] { "ram.bin", "pixels.bin", "frames.log", "events.log", "audio.pcm" })
            {
                var original = File.ReadAllBytes(Path.Combine(folder.FullName, name));
                var suffix = File.ReadAllBytes(Path.Combine(resumed, name));
                Assert.That(suffix.Length, Is.Positive);
                Assert.That(suffix, Is.EqualTo(original[^suffix.Length..]));
            }
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Test]
    public void soft_reset_should_replay_logged_button_presses_in_generated_facts()
    {
        // Arrange
        var cartridge = NromCartridge.FromINes(ResetImage().Bytes);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var console = DendyConsole.PowerOn(cartridge);
        var facts = new FactRun(cartridge, program, null);
        using var output = new StringWriter();
        var log = new InputLog(output);

        // Act
        for (var frame = 1; frame <= 5; frame++)
        {
            console.ResetPressed = frame is 2 or 4;
            log.Capture(console);
            console.RunFrame(program);
        }
        var script = output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        facts.Play(5, script);

        // Assert
        Assert.That(script, Is.EqualTo(new[] { "1=00,00", "2=reset", "4=reset" }));
        Assert.That(Enumerable.Range(1, 5).Select(frame => facts.Read(frame, 2)), Is.EqualTo(new byte[] { 1, 1, 2, 2, 3 }));
        Assert.That(console.Peek(2), Is.EqualTo(3));
    }

    [Test]
    public void soft_reset_should_survive_discovery_and_controller_probes()
    {
        // Arrange
        var cartridge = NromCartridge.FromINes(ResetImage().Bytes);
        var compilation = new NesPipeline().CompileGame(cartridge);
        var map = new ExecutionMap(cartridge, compilation.Instructions);
        var replay = Replay.Parse("5", ["2=01,40", "2=reset", "4=reset"]);

        // Act
        map.Run(new SourceCompiler().Compile(compilation.Source), replay.Frames, replay.Changes, replay.Second,
            resets: replay.Resets);
        var files = new ProjectSource().Write(compilation, cartridge, map);

        // Assert
        Assert.That(map.Snapshots.Select(snapshot => snapshot[2]), Is.EqualTo(new byte[] { 1, 1, 2, 2, 3 }));
        Assert.That(map.IncompleteProbes, Is.Empty);
        Assert.That(map.Responses.Any(response => response.Address == 2), Is.False);
        Assert.That(files["Facts/GameFacts.cs"], Does.Contain("""["1=00,00", "2=01,40", "2=reset", "4=reset"]"""));
    }

    [Test]
    public void soft_reset_should_take_the_vector_from_the_selected_program_bank()
    {
        // Arrange
        var image = new byte[16 + 65536];
        "NES\x1A"u8.CopyTo(image);
        image[4] = 4;
        image[6] = 0x70;
        Array.Fill(image, (byte)2, 16, 65536);
        Convert.FromHexString("0080").CopyTo(image, 16 + 0x7FFC);
        Convert.FromHexString("1080").CopyTo(image, 16 + 0xFFFC);
        Convert.FromHexString("4C0080").CopyTo(image, 16);
        Convert.FromHexString("4C0080").CopyTo(image, 16 + 0x8000);
        Convert.FromHexString("E6024C1280").CopyTo(image, 16 + 0x8010);
        var cartridge = NromCartridge.FromINes(image);
        var console = DendyConsole.PowerOn(cartridge);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        console.Write(0x8000, 1);

        // Act
        console.ResetPressed = true;
        console.RunFrame(program);
        var before = console.Peek(2);
        console.RunFrame(program);

        // Assert
        Assert.That(before, Is.Zero);
        Assert.That(console.Peek(2), Is.EqualTo(1));
        Assert.That(console.ProgramOffset(0x8000), Is.EqualTo(0x8000));
        Assert.That(console.LastFrameCycle, Is.EqualTo(2 * DendyConsole.FirstFrameCycles));
    }

    [Test]
    public void soft_reset_should_reject_a_duplicate_press()
    {
        // Arrange
        string[] script = ["2=reset", "2=01", "2=reset"];

        // Act
        var parse = () => Replay.Parse("2", script);

        // Assert
        Assert.That(parse, Throws.TypeOf<FormatException>());
    }

    [Test]
    public void soft_reset_should_keep_enabled_picture_layers_but_clear_grayscale_and_left_edge_visibility()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes[0x400D] = 0x80;
        new byte[] { 0x4C, 0, 0x80 }.CopyTo(image.Bytes, image.ProgramStart);
        var characters = image.ProgramStart + 16384;
        image.Bytes.AsSpan(characters, 8).Fill(0xFF);
        image.Bytes.AsSpan(characters + 24, 8).Fill(0xFF);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        foreach (var (mask, sprite, background) in new[] { (31, 52, 1), (17, 52, 9), (9, 1, 1), (1, 9, 9) })
        {
            var console = DendyConsole.PowerOn(cartridge);
            console.Write(0x2004, 32);
            console.Write(0x2004, 1);
            console.Write(0x2004, 0);
            console.Write(0x2004, 24);
            console.Write(0x2001, (byte)mask);
            console.RunFrame(program);
            console.RunFrame(program);

            // Act
            console.ResetPressed = true;
            console.RunFrame(program);
            console.RunFrame(program);
            console.RunFrame(program);

            // Assert
            Assert.That(console.Pixels[39 * 256 + 28], Is.EqualTo(sprite), $"Mask {mask}");
            Assert.That(console.Pixels[100 * 256 + 100], Is.EqualTo(background), $"Mask {mask}");
            Assert.That(console.Pixels[100 * 256 + 4], Is.EqualTo(9), $"Mask {mask}");
        }
    }

    [Test]
    public void soft_reset_should_preserve_the_fractional_dot_phase_across_repeated_restarts()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes[0x400D] = 0x80;
        Convert.FromHexString("A93F8D0620A9018D0620A9228D0720A9338D07204C0080").CopyTo(image.Bytes, image.ProgramStart);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var console = DendyConsole.PowerOn(cartridge);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var edges = new List<long>();
        var transitions = new List<int>();

        // Act
        for (var frame = 1; frame <= 12; frame++)
        {
            console.ResetPressed = frame % 3 == 0;
            console.RunFrame(program);
            if (frame % 3 == 1)
            {
                edges.Add(console.LastFrameCycle);
            }
            if (frame % 3 == 2)
            {
                transitions.Add(Array.IndexOf(console.Pixels, (byte)1));
            }
        }

        // Assert
        Assert.That(edges, Is.EqualTo(new long[] { 27392, 125712, 224033, 322353 }));
        Assert.That(transitions, Is.EqualTo(new[] { 17, 16, 15, 17 }));
    }

    private sealed class InterruptProbe : IRecompiledProgram
    {
        public void Step(RecompiledMachine machine)
        {
            if (machine.ProgramCounter == 0x8000)
            {
                machine.ClearInterruptDisable();
                return;
            }
            machine.JumpAbsolute(0x8001);
        }
    }

    [Test]
    public void soft_reset_should_discard_pending_irq_and_nmi_before_the_first_instruction()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes[0x400D] = 0x80;
        Convert.FromHexString("584C0180").CopyTo(image.Bytes, image.ProgramStart);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var irq = DendyConsole.PowerOn(cartridge);
        var nmi = DendyConsole.PowerOn(cartridge);
        nmi.Write(0x4017, 0x40);
        nmi.Write(0x2000, 0x80);
        var probe = new InterruptProbe();
        var pending = new List<bool>();

        // Act
        foreach (var console in new[] { irq, nmi })
        {
            console.RunFrame(probe);
            console.ResetPressed = true;
            console.RunFrame(probe);
            pending.Add(console.Cpu.InterruptPending);
            console.FrameStarting += (frame, ram, pads) => pending.Add(console.Cpu.InterruptPending);
            console.RunFrame(probe);
        }

        // Assert
        Assert.That(pending, Is.EqualTo(new[] { true, false, true, false }));
        Assert.That(irq.IrqAsserted, Is.False);
        Assert.That(nmi.TakeNmi(), Is.False);
    }

    [Test]
    public void soft_reset_should_restart_the_decay_interval_for_ppu_status_low_bits()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes[0x400D] = 0x80;
        Convert.FromHexString("A9088D0020AD022085024C0580").CopyTo(image.Bytes, image.ProgramStart);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var console = DendyConsole.PowerOn(cartridge);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var values = new List<int>();

        // Act
        for (var frame = 1; frame <= 91; frame++)
        {
            console.ResetPressed = frame == 40;
            console.RunFrame(program);
            values.Add(console.Peek(2) & 31);
        }

        // Assert
        Assert.That(values.Take(90), Is.All.EqualTo(8));
        Assert.That(values[90], Is.Zero);
    }
}
