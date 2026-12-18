using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class NtscFrameTests : BoardFixture
{
    [Test]
    public void nes20_timing_should_select_ntsc_only_for_ntsc_or_multiple_regions()
    {
        // Arrange
        var pipeline = new NesPipeline();
        var image = Image(0, 2, 1, 0);

        // Act
        var results = new List<bool>();
        for (byte region = 0; region < 4; region++)
        {
            image[12] = region;
            results.Add(pipeline.UsesNtsc(image, null));
        }

        // Assert
        Assert.That(results, Is.EqualTo(new[] { true, false, true, false }));
        Assert.That(pipeline.UsesNtsc(Image(0, 2, 1), null), Is.False);
        Assert.That(pipeline.UsesNtsc([], null), Is.False);
    }

    [Test]
    public void database_region_should_override_the_header_for_both_clocks()
    {
        // Arrange
        var pipeline = new NesPipeline();
        var image = Image(0, 2, 1, 0);
        var layout = new CartridgeLayout(16, 32768, 8192, 0, 0, 0, 0, 0);

        // Act
        var dendy = pipeline.UsesNtsc(image, layout with { Timing = 3 });
        image[12] = 3;
        var ntsc = pipeline.UsesNtsc(image, layout with { Timing = 0 });

        // Assert
        Assert.That(dendy, Is.False);
        Assert.That(ntsc, Is.True);
    }

    [Test]
    public void ntsc_should_carry_partial_cpu_cycles_between_frames()
    {
        // Arrange
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(Image(0, 2, 1)), ntsc: true);

        // Act
        var boundaries = new List<long>();
        for (var frame = 1; frame <= 4; frame++)
        {
            Advance(console, frame);
            boundaries.Add(console.LastFrameCycle);
        }

        // Assert
        Assert.That(boundaries, Is.EqualTo(new long[] { 27392, 57173, 86954, 116734 }));
    }

    [Test]
    public void ntsc_rendering_should_shorten_alternate_frames_by_one_dot()
    {
        // Arrange
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(Image(0, 2, 1)), ntsc: true);
        console.Write(0x2001, 8);

        // Act
        Advance(console, 7);

        // Assert
        Assert.That(console.LastFrameCycle, Is.EqualTo(27392 + 2 * 89342 - 1));
    }

    [Test]
    public void default_clock_should_keep_the_dendy_frame_interval()
    {
        // Arrange
        var console = Start(0, 2, 1);
        console.Write(0x2001, 8);

        // Act
        Advance(console, 7);

        // Assert
        Assert.That(console.LastFrameCycle, Is.EqualTo(27392 + 6 * 35464));
    }

    [Test]
    public void reset_during_an_ntsc_frame_should_restart_at_the_vblank_boundary()
    {
        // Arrange
        var image = Image(0, 2, 1);
        image[16] = 0x4C;
        image[18] = 0x80;
        image[16 + 0x7FFD] = 0x80;
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(image), ntsc: true);
        var program = new Loop();
        console.RunFrame(program);
        console.ResetPressed = true;

        // Act
        console.RunFrame(program);
        var boundary = console.Cycles;
        console.RunFrame(program);
        var startup = console.LastFrameCycle;
        console.RunFrame(program);

        // Assert
        Assert.That(boundary, Is.EqualTo(57173));
        Assert.That(startup, Is.EqualTo(boundary + 27392));
        Assert.That(console.LastFrameCycle, Is.EqualTo(startup + 29781));
    }

    private sealed class Loop : IRecompiledProgram
    {
        public void Step(RecompiledMachine machine) => machine.JumpAbsolute(0x8000);
    }

    private void Advance(DendyConsole console, int frame)
    {
        while (console.Frame < frame && console.Cycles < 300000)
        {
            console.Read(0);
        }
        Assert.That(console.Frame, Is.EqualTo(frame));
    }
}
