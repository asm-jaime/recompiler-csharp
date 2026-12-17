using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class DatabaseMemoryTests : BoardFixture
{
    [Test]
    public void short_program_ram_should_mirror_across_the_cpu_window()
    {
        // Arrange
        var layout = new CartridgeLayout(16, 32768, 8192, 0, 0, 2048, 0, 0);
        var console = DendyConsole.PowerOn(NromCartridge.FromImage(Image(0, 2, 1), layout));

        // Act
        console.Write(0x7FFF, 0x75);
        var mirrored = console.Read(0x67FF);

        // Assert
        Assert.That(console.ProgramRam, Has.Length.EqualTo(2048));
        Assert.That(mirrored, Is.EqualTo(0x75));
        Assert.That(console.Peek(0x6FFF), Is.EqualTo(0x75));
    }

    [Test]
    public void mmc5_should_keep_high_ram_banks_addressable_with_small_database_ram()
    {
        // Arrange
        var layout = new CartridgeLayout(16, 131072, 8192, 5, 0, 8192, 0, 0);
        var console = DendyConsole.PowerOn(NromCartridge.FromImage(Image(5, 8, 1), layout));
        console.Write(0x5102, 2);
        console.Write(0x5103, 1);
        console.Write(0x5114, 7);

        // Act
        console.Write(0x8100, 0x37);
        var result = console.Read(0x8100);

        // Assert
        Assert.That(result, Is.EqualTo(0x37));
    }

    [Test]
    public void mmc3_should_use_upper_banks_of_database_character_ram()
    {
        // Arrange
        var layout = new CartridgeLayout(16, 131072, 0, 4, 0, 8192, 32768, 0);
        var console = DendyConsole.PowerOn(NromCartridge.FromImage(Image(4, 8, 0), layout));
        console.Write(0x8000, 2);
        console.Write(0x8001, 24);

        // Act
        Store(console, 0x1000, 0x42);
        console.Write(0x8001, 0);
        Store(console, 0x1000, 0x73);
        console.Write(0x8001, 24);

        // Assert
        Assert.That(Video(console, 0x1000), Is.EqualTo(0x42));
    }

    [Test]
    public void multicart_submapper_one_should_keep_external_prg_ram()
    {
        // Arrange
        var layout = new CartridgeLayout(16, 131072, 0, 176, 1, 8192, 8192, 0);
        var console = DendyConsole.PowerOn(NromCartridge.FromImage(Image(176, 8, 0), layout));

        // Act
        console.Write(0x6000, 0x42);
        console.Write(0x6001, 0x73);

        // Assert
        Assert.That(console.Read(0x6000), Is.EqualTo(0x42));
    }
}
