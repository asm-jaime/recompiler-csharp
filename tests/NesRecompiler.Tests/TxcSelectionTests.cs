using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class TxcSelectionTests : BoardFixture
{
    [Test]
    public void txc_menu_should_match_independent_reset_and_interrupt_branches()
    {
        // Arrange
        var image = Menu();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 36, 36, 36 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x9000, 0xA000, 0xD000 }));
        Assert.That(games.Select(game => game.NmiVector), Is.EqualTo(new[] { 0x9071, 0xA054, 0xD054 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0x1000]), Is.EqualTo(new[] { 0x78, 0, 0 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0x2000]), Is.EqualTo(new[] { 0, 0x78, 0 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0x5000]), Is.EqualTo(new[] { 0, 0, 0x78 }));
        Assert.That(games.All(game => game.CharacterRom.Length == 32768), Is.True);
    }

    [Test]
    public void txc_menu_should_leave_an_incomplete_or_ambiguous_directory_unsplit()
    {
        // Arrange
        var image = Menu();
        var interrupt = image.ToArray();
        interrupt[16 + 0x99] = 0;
        var reset = image.ToArray();
        reset[16 + 0x2000] = 0;
        var cursor = image.ToArray();
        cursor[16 + 0x403] = 0;

        // Act
        var games = Games(image);
        var broken = new[] { interrupt, reset, cursor }.Select(Games).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(3));
        Assert.That(broken.All(children => children.Length == 0), Is.True);
    }

    [Test]
    public void sachen_should_extract_two_independent_programs_with_the_same_cold_start_latch()
    {
        // Arrange
        var image = Pair(1);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 150, 150 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x8040, 0x8040 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 0, 4 }));
        Assert.That(games.All(game => game.ProgramRom.Length == 32768), Is.True);
        Assert.That(games.All(game => game.CharacterRom.Length == 65536), Is.True);
        Assert.That(games.Select(game => game.ProgramRom.Span[0x54]), Is.EqualTo(new[] { 0x78, 0xA2 }));
    }

    [Test]
    public void sachen_should_require_two_distinct_programs_sharing_the_register_prologue()
    {
        // Arrange
        var image = Pair(0);
        var repeated = image.ToArray();
        repeated.AsSpan(16, 32768).CopyTo(repeated.AsSpan(16 + 32768));
        var alternate = image.ToArray();
        alternate[16 + 32768 + 0x46] = 1;
        var single = Image(150, 4, 8);

        // Act
        var games = Games(image);
        var rejected = new[] { repeated, alternate, single }.Select(Games).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(2));
        Assert.That(rejected.All(children => children.Length == 0), Is.True);
    }

    [Test]
    public void txc_selection_should_keep_only_programs_whose_graphics_banks_are_present()
    {
        // Arrange
        var image = ShortGraphics();
        var original = image.ToArray();

        // Act
        var games = Games(image);
        var fewer = Games(image[..^8192]);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x9000, 0xA000 }));
        Assert.That(games.Select(game => game.NmiVector), Is.EqualTo(new[] { 0x9071, 0xA054 }));
        Assert.That(fewer.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x9000 }));
        for (var index = 0; index < 2; index++)
        {
            var game = games[index];
            Assert.That(game.MapperNumber, Is.EqualTo(36));
            Assert.That(game.CharacterRom.Length, Is.LessThanOrEqualTo(24576));
            var table = game.ResetVector - 0x8000 + 0x20F;
            var console = DendyConsole.PowerOn(game);
            for (var bank = 0; bank <= index + 1; bank++)
            {
                console.Write(0x4200, game.ProgramRom.Span[table + bank]);
                Assert.That(Video(console, 0), Is.EqualTo(8 * bank));
            }
        }
        Assert.That(image, Is.EqualTo(original));
    }

    [Test]
    public void incomplete_txc_graphics_should_require_an_intact_selector_and_bounded_writes()
    {
        // Arrange
        var image = ShortGraphics();
        image[16 + 0x1203]++;
        image[16 + 0x2110] = 0xE6;
        image[16 + 0x2111] = 0x3B;
        var partial = ShortGraphics()[..^1];

        // Act
        var missing = Games(image);
        var incomplete = Games(partial);

        // Assert
        Assert.That(missing, Is.Empty);
        Assert.That(incomplete, Is.Empty);
    }

    private byte[] ShortGraphics()
    {
        var image = Menu()[..^8192];
        image[6] = 0x31;
        image[7] = 0;
        var bank = 0;
        foreach (var offset in new[] { 0x1000, 0x2000, 0x5000 })
        {
            bank++;
            new byte[] { 0xA9, 0, 0x85, 0x3B, 0xA9, (byte)bank, 0x85, 0x3B }.CopyTo(image, 16 + offset + 0x100);
            var high = (byte)(0x80 + (offset + 0x200) / 256);
            byte[] select = [0xA6, 0x3B, 0xBD, 0x0F, high, 0x9D, 0x0F, high,
                0x8D, 0, 0x42, 0x8D, 0x20, 0x41, 0x60, 128, 129, 130, 131, 132, 133, 134, 135];
            select.CopyTo(image, 16 + offset + 0x200);
        }
        return image;
    }

    private byte[] Menu()
    {
        var image = Image(36, 2, 4);
        byte[] start = [0x78, 0xD8, 0xA2, 0, 0x8E, 0, 0x20, 0x8E, 1, 0x20, 0xCA, 0x9A,
            0xAD, 2, 0x20, 0x30, 0xFB, 0xAD, 2, 0x20, 0x10, 0xFB];
        foreach (var offset in new[] { 0, 0x1000, 0x2000, 0x5000 })
        {
            start.CopyTo(image, 16 + offset);
        }
        byte[] interrupts = [0x48, 0xAD, 0xFE, 7, 0xC9, 1, 0xD0, 4, 0x68, 0x4C, 0x71, 0x90,
            0xAD, 0xFE, 7, 0xC9, 2, 0xD0, 4, 0x68, 0x4C, 0x54, 0xA0,
            0xAD, 0xFE, 7, 0xC9, 3, 0xD0, 4, 0x68, 0x4C, 0x54, 0xD0, 0x68, 0x40];
        interrupts.CopyTo(image, 16 + 0x8A);
        byte[] directory = [0xAD, 0xFD, 7, 0xC9, 3, 0xD0, 30,
            0xAD, 0xFE, 7, 0xC9, 1, 0xD0, 3, 0x4C, 0, 0x90,
            0xAD, 0xFE, 7, 0xC9, 2, 0xD0, 3, 0x4C, 0, 0xA0,
            0xAD, 0xFE, 7, 0xC9, 3, 0xD0, 3, 0x4C, 0, 0xD0, 0x60];
        directory.CopyTo(image, 16 + 0x400);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 32768 - 6), 0x808A);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 32768 - 4), 0x8000);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 32768 - 2), 0x8000);
        return image;
    }

    private byte[] Pair(byte selected)
    {
        var image = Image(150, 4, 8);
        byte[] latch = [0xA9, 5, 0x8D, 0, 0x41, 0xA9, selected, 0x8D, 1, 0x41];
        for (var bank = 0; bank < 2; bank++)
        {
            var offset = 16 + bank * 32768;
            latch.CopyTo(image, offset + 0x40);
            latch.CopyTo(image, offset + 0x4A);
            image[offset + 0x54] = 0x78;
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(offset + 32768 - 6), 0x8200);
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(offset + 32768 - 4), 0x8040);
        }
        image[16 + 32768 + 0x54] = 0xA2;
        return image;
    }

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(child => NromCartridge.FromINes(child)).ToArray();
}
