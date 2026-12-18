using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class Mmc3PageCountTests : BoardFixture
{
    [Test]
    public void mmc3_should_map_each_complete_page_and_keep_the_two_fixed_pages_at_the_end()
    {
        // Arrange
        var image = Image(4, 3, 2);
        var cartridge = NromCartridge.FromINes(image);
        var console = DendyConsole.PowerOn(cartridge);

        // Act
        var initial = Banks(console);
        console.Write(0x8000, 6);
        console.Write(0x8001, 3);
        console.Write(0x8000, 7);
        console.Write(0x8001, 8);
        var switched = Banks(console);
        console.Write(0x8000, 0x46);

        // Assert
        Assert.That(initial, Is.EqualTo(new[] { 0, 1, 4, 5 }));
        Assert.That(switched, Is.EqualTo(new[] { 3, 2, 4, 5 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 4, 2, 3, 5 }));
    }

    [Test]
    public void mmc3_should_wrap_database_program_pages_by_the_actual_count()
    {
        // Arrange
        var image = Image(4, 31, 2);
        var layout = new CartridgeLayout(16, 31 * 16384, 16384, 4, 0, 8192, 0, 0);
        var console = DendyConsole.PowerOn(NromCartridge.FromImage(image, layout));

        // Act
        console.Write(0x8000, 6);
        console.Write(0x8001, 62);
        console.Write(0x8000, 7);
        console.Write(0x8001, 27);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 0, 27, 60, 61 }));
        Assert.That(console.Peek(0xA000), Is.EqualTo(27));
    }

    [Test]
    public void mmc3_should_reject_missing_pages_zero_pages_and_incomplete_headers()
    {
        // Arrange
        var image = Image(4, 31, 2);
        var truncated = image.AsSpan(0, image.Length - 16385).ToArray();
        var empty = Image(4, 0, 2);

        // Act
        var game = NromCartridge.FromINes(image);
        Action missing = () => NromCartridge.FromINes(truncated);
        Action zero = () => NromCartridge.FromINes(empty);
        Action header = () => NromCartridge.FromINes(image.AsSpan(0, 15));

        // Assert
        Assert.That(game.ProgramRom.Length, Is.EqualTo(31 * 16384));
        Assert.That(missing, Throws.TypeOf<InvalidDataException>().With.Message.Contains("PRG"));
        Assert.That(zero, Throws.TypeOf<NotSupportedException>());
        Assert.That(header, Throws.TypeOf<InvalidDataException>());
    }
}
