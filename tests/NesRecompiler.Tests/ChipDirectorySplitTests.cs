using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class ChipDirectorySplitTests : BoardFixture
{
    private const int Chip = 1024 * 1024;
    private const int Record = 16 + 0x4200;
    private const int Directory = 16 + Chip + 0x4400;

    private byte[] Collection()
    {
        var image = Image(235, 128, 0);
        byte[] header = [1, 0x4C, 0x50, 0xC0, 0, 0xC1, 0x50, 0xC0,
            9, 3, 1, 2, 1, 0, 5, 7, 0, 0xC4];
        header.CopyTo(image, 16 + 0x4000);
        header[0] = 3;
        header.CopyTo(image, 16 + Chip + 0x4000);
        foreach (var offset in new[] { 16, 16 + Chip })
        {
            image[offset + 0x4050] = 0x60;
            new byte[] { 0, 0xC2 }.CopyTo(image, offset + 0x4100);
            new byte[] { 2, 0, 0xFC, 0xFF, 0x50, 0xC0 }.CopyTo(image, offset + 0x4213);
            new byte[] { 0x20, 0xE0 }.CopyTo(image, offset + 3 * 32768 - 4);
        }
        new byte[] { 1, 0, 0, 0x10, 0, 0x30 }.CopyTo(image, Directory);
        image[Record + Chip + 20] = 0x38;
        return image;
    }

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

    [Test]
    public void mapper_235_should_follow_the_available_chip_directory_and_isolate_each_program()
    {
        // Arrange
        var image = Collection();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(2));
        Assert.That(games[0].ProgramRom.Length, Is.EqualTo(65536));
        Assert.That(games[0].ProgramRom.Span[32768], Is.EqualTo(8));
        Assert.That(games[0].ProgramRom.Span[49152], Is.EqualTo(10));
        Assert.That(games[1].ProgramRom.Span[32768], Is.EqualTo(138));
        Assert.That(games[1].ProgramRom.Span[49152], Is.EqualTo(138));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { true, false }));
    }

    [Test]
    public void mapper_235_should_keep_the_shared_decoder_and_only_referenced_compressed_data()
    {
        // Arrange
        var image = Collection();
        new byte[] { 0x4C, 0x59, 0xDF, 0x4C, 0xCB, 0xE4 }.CopyTo(image, 16 + 0x7FF0);
        new byte[] { 0x60, 7, 3, 15, 4, 255, 8, 0x60, 0xA2, 0, 0xC6, 0x11 }.CopyTo(image, 16 + 0x5D12);
        new byte[] { 0x48, 0x8A, 0x48, 0x98, 0x48, 0xBA }.CopyTo(image, 16 + 0x5F59);
        new byte[] { 0x68, 0xA8, 0x68, 0xAA, 0x68, 0x60 }.CopyTo(image, 16 + 0x65FA);
        new byte[] { 0x8D, 0, 0x80, 0x20, 0xF0, 0xFF, 0x8D, 2, 0x80, 0x60 }.CopyTo(image, 16 + 2 * 32768 + 16);
        new byte[] { 0, 0x81, 4, 0, 0 }.CopyTo(image, 16 + 2 * 32768 + 40);
        byte[] solid = [1, 0, 1, 0, 2, 0, 0, 0, 16, 0, 0, 0, 0x3F, 0xF0];
        solid.CopyTo(image, 16 + 4 * 32768 + 256);
        image[16 + 4 * 32768 + 256 + solid.Length] = 0x61;

        // Act
        var games = Games(image);
        var console = DendyConsole.PowerOn(games[0]);

        // Assert
        Assert.That(console.Read(0xFFF0), Is.EqualTo(0x4C));
        Assert.That(console.Read(0xDF59), Is.EqualTo(0x48));
        console.Write(0x8002, 0);
        Assert.That(console.Read(0x8010), Is.EqualTo(0x8D));
        console.Write(0x8004, 0);
        Assert.That(console.Read(0x810D), Is.EqualTo(0xF0));
        Assert.That(console.Read(0x810E), Is.Zero);
        Assert.That(games[1].ProgramRom.Span[0x7FF0], Is.Zero);
    }

    [Test]
    public void mapper_235_should_include_the_companion_bank_selected_by_a_ram_routine()
    {
        // Arrange
        var image = Collection();
        new byte[] { 0x4A, 0x4A, 0x29, 1, 9, 2, 0xAA, 0x9D, 0, 0, 0x60 }.CopyTo(image, 16 + 2 * 32768 + 40);
        new byte[] { 0xAE, 0xAE, 1, 0x8E, 0x8D, 1 }.CopyTo(image, 16 + 2 * 32768 + 64);

        // Act
        var games = Games(image);
        var console = DendyConsole.PowerOn(games[0]);

        // Assert
        console.Write(0x8002, 0);
        Assert.That(console.Read(0x8000), Is.EqualTo(8));
        console.Write(0x8003, 0);
        Assert.That(console.Read(0x8000), Is.EqualTo(12));
    }

    [Test]
    public void mapper_235_should_recognize_a_wrapped_classic_program_size_for_a_full_four_mib_image()
    {
        // Arrange
        var image = Image(235, 256, 0);
        Collection().AsSpan(16).CopyTo(image.AsSpan(16));

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(2));
        Assert.That(games[1].ProgramRom.Span[32768], Is.EqualTo(138));
    }

    [Test]
    public void mapper_235_should_preserve_distinct_options_while_ignoring_duplicate_menu_links()
    {
        // Arrange
        var image = Collection();
        new byte[] { 3, 0, 0, 0x10, 0, 0x13, 0, 0x15, 0, 0x10 }.CopyTo(image, Directory);
        image[Record + 18] = 1;
        new byte[] { 0x60, 0xC0, 7, 8 }.CopyTo(image, Record + 25);
        new byte[] { 0xA9, 0x35, 0x85, 0x38, 0x60 }.CopyTo(image, 16 + 0x4060);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { true, false, true }));
        Assert.That(games[2].ProgramRom.Span.IndexOf(new byte[] { 0x20, 0x60, 0xC0 }), Is.GreaterThan(0));
    }

    [Test]
    public void mapper_235_should_reject_a_directory_reference_to_a_missing_chip()
    {
        // Arrange
        var image = Collection();
        image[Directory + 3] = 0x20;

        // Act
        var split = new CartridgeSplitter();

        // Assert
        Assert.Throws<InvalidDataException>(() => split.Split(image));
    }

    [Test]
    public void mapper_235_should_leave_a_single_program_without_a_directory_alone()
    {
        // Arrange
        var image = Image(235, 128, 0);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games, Is.Empty);
    }

    [Test]
    public void mapper_235_should_expand_literals_transpose_and_reuse_the_first_block()
    {
        // Arrange
        var image = Collection();
        image[Record + 16] = 1;
        new byte[] { 0, 0x80, 4, 1, 0 }.CopyTo(image, Record + 25);
        byte[] data = [1, 0, 2, 0, 1, 0, 0, 0, 16, 0, 0x80, 0xFF, 0x80, 0xFC, 0x80, 0x80, 0, 0, 0, 0, 0, 0];
        data.CopyTo(image, 16 + 4 * 32768);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games[0].ProgramRom.Span.Slice(256, 16).ToArray(),
            Is.EqualTo(new byte[] { 0xC0, 0, 0, 0, 0, 0, 0, 0, 0xC0, 0, 0, 0, 0, 0, 0, 0 }));
    }

    [Test]
    public void mapper_235_should_rotate_a_packed_run_and_extend_a_solid_run_in_the_next_transfer()
    {
        // Arrange
        var image = Collection();
        image[Record + 16] = 2;
        new byte[] { 0, 0x80, 4, 0, 0, 0x80, 0x80, 4, 0, 0x10 }.CopyTo(image, Record + 25);
        byte[] packed = [1, 0, 2, 0, 2, 0, 4, 0, 16, 0, 0, 0xFF, 0x80, 0x7F, 0xA0, 0x12, 0x34, 0x56, 0x78];
        packed.CopyTo(image, 16 + 4 * 32768);
        byte[] solid = [1, 0, 1, 0, 2, 0, 0, 0, 16, 0, 0, 0, 0x3F, 0xF0];
        solid.CopyTo(image, 16 + 4 * 32768 + 128);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games[0].ProgramRom.Span[..8].ToArray(),
            Is.EqualTo(new byte[] { 0x1F, 0x2F, 0x3F, 0x4F, 0x5F, 0x6F, 0x7F, 0x8F }));
        Assert.That(games[0].ProgramRom.Span.Slice(16, 16).ToArray(), Is.All.EqualTo(255));
    }

    [Test]
    public void mapper_235_should_fetch_a_page_end_indirect_vector_from_the_same_page()
    {
        // Arrange
        var image = Collection();
        image[Record + 21] = 0xFF;
        image[Record + 22] = 0xBF;
        image[16 + 2 * 32768 + 0x3F00] = 0xA3;

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games[0].ProgramRom.Span.IndexOf(new byte[] { 0x6C, 0xFF, 0xBF }), Is.GreaterThan(0));
    }

    [Test]
    public void mapper_235_should_validate_the_bit_stream_bounds_before_making_a_project()
    {
        // Arrange
        var image = Collection();
        image[Record + 16] = 1;
        new byte[] { 0, 0x80, 4, 1, 0 }.CopyTo(image, Record + 25);
        new byte[] { 1, 0, 1, 0, 0, 0, 0, 0, 16, 0 }.CopyTo(image, 16 + 4 * 32768);

        // Act
        var split = new CartridgeSplitter();

        // Assert
        Assert.Throws<InvalidDataException>(() => split.Split(image));
    }
}
