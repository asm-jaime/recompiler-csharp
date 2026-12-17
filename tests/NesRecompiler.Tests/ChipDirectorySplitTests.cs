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

    private void InstallDecoder(byte[] image)
    {
        new byte[] { 0x4C, 0x59, 0xDF, 0x4C, 0xCB, 0xE4 }.CopyTo(image, 16 + 0x7FF0);
        new byte[] { 0x60, 7, 3, 15, 4, 255, 8, 0x60, 0xA2, 0, 0xC6, 0x11 }.CopyTo(image, 16 + 0x5D12);
        new byte[] { 0x48, 0x8A, 0x48, 0x98, 0x48, 0xBA }.CopyTo(image, 16 + 0x5F59);
        new byte[] { 0x68, 0xA8, 0x68, 0xAA, 0x68, 0x60 }.CopyTo(image, 16 + 0x65FA);
    }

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
    public void mapper_235_should_copy_the_shared_stack_page_subroutine_before_entering_a_game()
    {
        // Arrange
        var image = Collection();
        byte[] install = [0xA0, 0x20, 0xB9, 0xFF, 0xDC, 0x99, 0x9F, 1, 0xB9, 0x1F, 0xDD, 0x99, 0xCF, 1,
            0x88, 0xD0, 0xF1];
        byte[] routine = [0xA9, 0x74, 0x85, 0x2A, 0x60];
        byte[] game = [0x20, 0xD0, 1, 0xA9, 0x55, 0x85, 0x2B, 0x4C, 0x27, 0xE0];
        install.CopyTo(image, 16 + 0x5C00);
        routine.CopyTo(image, 16 + 0x5D20);
        game.CopyTo(image, 16 + 2 * 32768 + 0x6020);
        var cartridge = Games(image)[0];
        var console = DendyConsole.PowerOn(cartridge);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileFullGame(cartridge));

        // Act
        while (console.Cpu.Cycles < 110000 && console.Peek(0x2B) != 0x55)
        {
            program.Step(console.Cpu);
        }

        // Assert
        Assert.That(console.Peek(0x2A), Is.EqualTo(0x74));
        Assert.That(console.Peek(0x2B), Is.EqualTo(0x55));
    }

    [Test]
    public void mapper_235_should_make_the_duplicated_ram_helpers_available_at_all_three_aliases()
    {
        // Arrange
        var image = Collection();
        byte[] install = [0xA0, 0x20, 0xB9, 0xFF, 0xDC, 0x99, 0x9F, 1, 0xB9, 0x1F, 0xDD, 0x99, 0xCF, 1,
            0x88, 0xD0, 0xF1];
        byte[] aliases = [0xA0, 0x30, 0xB9, 0x9F, 1, 0x99, 0x6F, 1, 0x99, 0x3F, 1, 0x99, 0x0F, 1, 0x88, 0xD0, 0xF1];
        byte[] game = [0x20, 0x16, 1, 0x20, 0x46, 1, 0x20, 0x76, 1, 0x4C, 0x29, 0xE0];
        install.CopyTo(image, 16 + 0x5C00);
        aliases.CopyTo(image, 16 + 0x5C80);
        new byte[] { 0xE6, 0x2B, 0x60 }.CopyTo(image, 16 + 0x5D06);
        game.CopyTo(image, 16 + 2 * 32768 + 0x6020);
        var cartridge = Games(image)[0];
        var console = DendyConsole.PowerOn(cartridge);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileFullGame(cartridge));

        // Act
        while (console.Cpu.Cycles < 110000 && console.Peek(0x2B) < 3)
        {
            program.Step(console.Cpu);
        }

        // Assert
        Assert.That(console.Peek(0x2B), Is.EqualTo(3));
    }

    [Test]
    public void mapper_235_should_keep_the_shared_decoder_and_only_referenced_compressed_data()
    {
        // Arrange
        var image = Collection();
        InstallDecoder(image);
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
    public void mapper_235_should_preserve_a_bank_called_and_restored_by_absolute_stores()
    {
        // Arrange
        var image = Collection();
        byte[] swap = [0x8D, 3, 0x80, 0x20, 0, 0xFE, 0x8D, 2, 0xA0, 0x60];
        swap.CopyTo(image, 16 + 2 * 32768 + 0x7100);
        image[16 + 3 * 32768 + 0x7E00] = 0xAA;

        // Act
        var console = DendyConsole.PowerOn(Games(image)[0]);
        console.Write(0x8003, 0);
        var partner = console.Read(0xFE00);
        console.Write(0xA002, 0);

        // Assert
        Assert.That(partner, Is.EqualTo(0xAA));
        Assert.That(console.Read(0xF100), Is.EqualTo(0x8D));
    }

    [Test]
    public void mapper_235_should_keep_the_page_selected_by_the_startup_routine_for_a_ram_call()
    {
        // Arrange
        var image = Collection();
        byte[] setup = [0xA9, 5, 0x8D, 0x77, 1, 0xA9, 0, 0x8D, 0x7A, 1, 0xA9, 0xBF, 0x8D, 0x7B, 1, 0x60];
        setup.CopyTo(image, 16 + 0x4050);
        new byte[] { 0x20, 0x76, 1, 0x60 }.CopyTo(image, 16 + 2 * 32768 + 256);
        image[16 + 5 * 32768 + 0x3F00] = 0x31;

        // Act
        var console = DendyConsole.PowerOn(Games(image)[0]);
        console.Write(0x8005, 0);

        // Assert
        Assert.That(console.Read(0xBF00), Is.EqualTo(0x31));
    }

    [Test]
    public void mapper_235_should_follow_a_game_that_rewrites_the_bank_and_call_in_a_ram_stub()
    {
        // Arrange
        var image = Collection();
        byte[] setup = [0xA0, 10, 0xB9, 0x6F, 0xC0, 0x99, 0, 1, 0x88, 0xD0, 0xF7, 0x60];
        byte[] stub = [0x8D, 0, 0x80, 0x20, 0, 0xF4, 0x8D, 2, 0x80, 0x60];
        byte[] patch = [0xA9, 0x28, 0x8D, 5, 1, 0xA9, 0xFE, 0x8D, 6, 1, 0xA9, 6, 0x8D, 2, 1,
            0xBA, 0x8E, 11, 1, 0xA2, 0xFF, 0x9A, 0x20, 1, 1];
        setup.CopyTo(image, 16 + 0x4050);
        stub.CopyTo(image, 16 + 0x4070);
        patch.CopyTo(image, 16 + 2 * 32768 + 120);
        image[16 + 6 * 32768 + 0x7E28] = 0x71;

        // Act
        var console = DendyConsole.PowerOn(Games(image)[0]);
        console.Write(0x8006, 0);

        // Assert
        Assert.That(console.Read(0xFE28), Is.EqualTo(0x71));
    }

    [Test]
    public void mapper_235_should_resolve_decoder_calls_patched_into_an_alias()
    {
        // Arrange
        var image = Collection();
        InstallDecoder(image);
        byte[] patch = [0xA9, 0xF3, 0x8D, 0x4A, 1, 0xA2, 2, 0x20, 0x46, 1];
        patch.CopyTo(image, 16 + 2 * 32768 + 30);

        // Act
        var console = DendyConsole.PowerOn(Games(image)[0]);

        // Assert
        Assert.That(console.Read(0xFFF3), Is.EqualTo(0x4C));
        Assert.That(console.Read(0xDF59), Is.EqualTo(0x48));
    }

    [Test]
    public void mapper_235_should_keep_a_program_in_the_startup_bank_separate_from_other_bank_stubs()
    {
        // Arrange
        var image = Collection();
        image[Record + 19] = 0;
        new byte[] { 0x20, 0xE0 }.CopyTo(image, 16 + 32768 - 4);
        byte[] stub = [0x8D, 3, 0x80, 0x20, 0, 0xFE, 0x8D, 0, 0x80, 0x60];
        stub.CopyTo(image, 16 + 0x7100);

        // Act
        var game = Games(image)[0];

        // Assert
        Assert.That(game.ProgramRom.Span[32768 + 0x7100], Is.EqualTo(0x8D));
    }

    [Test]
    public void mapper_235_should_keep_a_decoder_called_through_setup_code_on_another_chip()
    {
        // Arrange
        var image = Collection();
        image[Record + Chip + 20] = 0;
        InstallDecoder(image);
        byte[] setup = [0xA0, 10, 0xB9, 0x8F, 0xC0, 0x99, 0, 1, 0x88, 0xD0, 0xF7, 0xAD, 0x1E, 1,
            0x29, 0xF7, 0x8D, 0x18, 1, 0x8D, 9, 1, 0xA9, 0x80, 0x8D, 0x1A, 1, 0xA9, 0xC0, 0x8D, 0x1B, 1, 0x60];
        setup.CopyTo(image, 16 + Chip + 0x4050);
        new byte[] { 0x20, 1, 1, 0x60 }.CopyTo(image, 16 + Chip + 0x4080);
        new byte[] { 0x8D, 0, 0x80, 0x20, 0xF0, 0xFF, 0x8D, 0, 0x80, 0x60 }.CopyTo(image, 16 + Chip + 0x4090);
        new byte[] { 0x20, 0x16, 1 }.CopyTo(image, 16 + Chip + 2 * 32768 + 250);

        // Act
        var console = DendyConsole.PowerOn(Games(image)[1]);
        var decoder = console.Read(0xFFF0);
        console.Write(0x8200, 0);

        // Assert
        Assert.That(decoder, Is.EqualTo(0x4C));
        Assert.That(console.Read(0xC080), Is.EqualTo(0x20));
    }

    [Test]
    public void mapper_235_should_follow_a_decoder_request_from_a_companion_bank()
    {
        // Arrange
        var image = Collection();
        InstallDecoder(image);
        byte[] first = [0x8D, 3, 0x80, 0x20, 0, 0xFE, 0x8D, 2, 0xA0, 0x60];
        byte[] second = [0x8D, 0, 0x80, 0x20, 0xF0, 0xFF, 0x8D, 3, 0x80, 0x60];
        first.CopyTo(image, 16 + 2 * 32768 + 0x7100);
        second.CopyTo(image, 16 + 3 * 32768 + 0x7E90);

        // Act
        var console = DendyConsole.PowerOn(Games(image)[0]);

        // Assert
        Assert.That(console.Read(0xFFF0), Is.EqualTo(0x4C));
        Assert.That(console.Read(0xDF59), Is.EqualTo(0x48));
    }

    [Test]
    public void mapper_235_should_keep_a_fixed_service_bank_for_a_mirrored_program()
    {
        // Arrange
        var image = Collection();
        image[Record + Chip + 19] = 0;
        image[Record + Chip + 20] = 8;
        new byte[] { 0, 0xA0 }.CopyTo(image, 16 + Chip + 16384 - 4);
        new byte[] { 0x8D, 24, 0x80, 0x20, 0xF0, 0xFF, 0x8D, 0, 0x80, 0x60 }.CopyTo(image, 16 + Chip + 250);
        image[16 + 24 * 32768 + 0x7FF0] = 0x4C;

        // Act
        var console = DendyConsole.PowerOn(Games(image)[1]);
        console.Write(0x8018, 0);
        var call = console.Read(0xFFF0);
        console.Write(0x8A00, 0);

        // Assert
        Assert.That(call, Is.EqualTo(0x4C));
        Assert.That(console.Read(0x80FA), Is.EqualTo(0x8D));
        Assert.That(console.Read(0xC0FA), Is.EqualTo(0x8D));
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
