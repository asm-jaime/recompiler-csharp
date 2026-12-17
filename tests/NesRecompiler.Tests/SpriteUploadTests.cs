namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void sprite_links_should_ignore_dma_during_rendering_and_resume_when_blanked()
    {
        // Arrange
        var cartridge = Cartridge("""
            a2 1b a0 00 88 d0 fd ca d0 f8
            a9 18 8d 01 20 a9 02 8d 14 40
            a9 00 8d 01 20 8d 03 20 a9 03 8d 14 40
            4c 21 80
            """);

        // Act
        var files = Trace(cartridge, 2);
        var links = files["sprites.tsv"].Split('\n');

        // Assert
        Assert.That(links, Has.Length.EqualTo(257));
        Assert.That(links, Has.Some.StartsWith("0\tY\t0300\t0300\t"));
        Assert.That(links, Has.Some.StartsWith("63\tX\t03FF\t03FF\t"));
        Assert.That(files["fields.tsv"].Split('\n').Single(row => row.StartsWith("0200\t")),
            Does.Contain("SpriteBuffer"));
    }

    [Test]
    public void sprite_links_should_ignore_rendered_writes_to_a_mirrored_port()
    {
        // Arrange
        var cartridge = Cartridge("""
            a2 1b a0 00 88 d0 fd ca d0 f8
            a9 08 8d 01 20 ad 11 02 8d 0c 20
            a9 00 8d 01 20 ad 22 02 8d 04 20
            4c 20 80
            """);

        // Act
        var links = Trace(cartridge, 2)["sprites.tsv"];

        // Assert
        Assert.That(links, Does.Not.Contain("0211"));
        Assert.That(links, Does.Contain("0222"));
    }
}
