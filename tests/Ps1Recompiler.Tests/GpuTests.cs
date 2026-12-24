using FluentAssertions;
using Ps1Recompiler.Runtime.Hardware;

namespace Ps1Recompiler.Tests;

public sealed class GpuTests
{
    private Gpu Create()
    {
        var gpu = new Gpu(new Interrupts(), new VideoTiming(), new Scheduler());
        gpu.WriteCommand(0xE3000000);
        gpu.WriteCommand(0xE407FFFF);
        return gpu;
    }

    [Test]
    public void adjoining_triangles_should_fill_a_rectangle_without_gaps_or_overlap()
    {
        // Arrange
        var gpu = Create();

        // Act
        foreach (var word in new uint[] { 0xE1000020, 0x2A080808, 0x000A000A, 0x000A001E, 0x0019000A, 0x0019001E })
        {
            gpu.WriteCommand(word);
        }

        // Assert
        var filled = Enumerable.Range(0, gpu.Memory.Length).Where(index => gpu.Memory[index] != 0).ToArray();
        filled.Should().HaveCount(20 * 15);
        filled.Should().OnlyContain(index => gpu.Memory[index] == 0x0421);
        filled.Should().OnlyContain(index => index % 1024 >= 10 && index % 1024 < 30 && index / 1024 >= 10 && index / 1024 < 25);
    }

    [Test]
    public void textured_rectangle_should_look_up_the_palette_and_skip_transparent_texels()
    {
        // Arrange
        var gpu = Create();
        foreach (var word in new uint[] { 0xA0000000, 0x00000040, 0x00010001, 0x00000210, 0xA0000000, 0x01000000, 0x00010004, 0x7FFF0000, 0x0000001F })
        {
            gpu.WriteCommand(word);
        }

        gpu.WriteCommand(0xE1000001);

        // Act
        foreach (var word in new uint[] { 0x65808080, 0x000A0064, 0x40000000, 0x00010004 })
        {
            gpu.WriteCommand(word);
        }

        // Assert
        gpu.Memory.AsSpan(10 * 1024 + 100, 4).ToArray().Should().Equal(0, 0x7FFF, 0x001F, 0);
    }
}
