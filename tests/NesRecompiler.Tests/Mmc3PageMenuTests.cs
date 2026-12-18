using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class Mmc3PageMenuTests : BoardFixture
{
    [Test]
    public void mapper_49_should_keep_page_mode_and_extract_mmc3_banks_in_cursor_order()
    {
        // Arrange
        var image = Menu(49, 4, 0x340, 0x360, 0x350, 0x370);
        var source = 16 + 0x1F800;
        new byte[] { 0xA9, 0, 0x85, 0, 0xEA, 0xA9, 0, 0x8D, 0, 0x68, 0x4C, 0, 0x80 }
            .CopyTo(image, source + 0x40);
        for (var bank = 1; bank < 4; bank++)
        {
            var register = (byte)(1 | (bank << 6));
            new byte[] { 0xA9, register, 0x8D, register, 0x68, 0xA9, 0, 0x8D, 1, 0xA0, 0x6C, 0xFC, 0xFF }
                .CopyTo(image, source + 0x40 + bank * 16);
        }

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 49, 4, 4, 4 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x8000, 0xE003, 0xE002, 0xE004 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 0, 32, 16, 48 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 0, 0, 128, 128 }));
        Assert.That(games.All(game => game.ProgramRom.Length == 131072 && game.CharacterRom.Length == 131072), Is.True);
        var console = DendyConsole.PowerOn(games[0]);
        console.Write(0x6800, 0x20);
        Assert.That(Bank(console, 0x8000), Is.EqualTo(8));
    }

    [Test]
    public void mapper_134_should_resolve_direct_and_indirect_exits_from_the_locked_groups()
    {
        // Arrange
        var image = Menu(134, 5, 0x390, 0x380);
        var source = 16 + 0x3F700;
        new byte[] { 0xA9, 0, 0x8D, 1, 0x60, 0xA9, 0x80, 0x8D, 0, 0x60, 0x4C, 0x18, 0xFE }
            .CopyTo(image, source + 0x80);
        new byte[] { 0xA9, 0x22, 0x8D, 1, 0x60, 0xA9, 0x80, 0x8D, 0, 0x60, 0x6C, 0xFC, 0xFF }
            .CopyTo(image, source + 0x90);
        image[16 + 524288 + 262144] = 17;

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 4, 4 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 32, 0 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 17, 0 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xE004, 0xFE18 }));
        Assert.That(games.All(game => game.ProgramRom.Length == 262144 && game.CharacterRom.Length == 262144), Is.True);
    }

    [Test]
    public void mmc3_page_menu_should_require_the_copy_loop_and_all_referenced_launchers()
    {
        // Arrange
        var image = Menu(134, 5, 0x380, 0x390);
        var source = 16 + 0x3F700;
        new byte[] { 0xA9, 0, 0x8D, 1, 0x60, 0xA9, 0x80, 0x8D, 0, 0x60, 0x4C, 0x18, 0xFE }
            .CopyTo(image, source + 0x80);
        var incomplete = image.ToArray();
        new byte[] { 0xA9, 0x22, 0x8D, 1, 0x60, 0xA9, 0x80, 0x8D, 0, 0x60, 0x6C, 0xFC, 0xFF }
            .CopyTo(incomplete, source + 0x90);
        incomplete[source + 0x48] = 0;

        // Act
        var missingLauncher = Games(image);
        var missingCopy = Games(incomplete);

        // Assert
        Assert.That(missingLauncher, Is.Empty);
        Assert.That(missingCopy, Is.Empty);
    }

    [Test]
    public void gn45_should_use_the_selected_program_bank_for_the_menu_and_lock_by_address()
    {
        // Arrange
        var image = BankedMenu(366, 0x388, 0x380);
        byte[] choices = [0xA9, 0xFB, 0x8D, 0x81, 0x68, 0x4C, 0x80, 0xFE,
            0xA9, 0xFF, 0x8D, 0x91, 0x68, 0x6C, 0xFC, 0xFF];
        choices.CopyTo(image, 16 + 0xBC80);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xE002, 0xFE80 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 16, 0 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 128, 0 }));
        Assert.That(games.All(game => game.MapperNumber == 4), Is.True);
    }

    [Test]
    public void gn45_should_read_a_graphics_menu_and_follow_its_alternate_vector()
    {
        // Arrange
        var image = Menu(366, 4, 0x390, 0x380);
        var source = 16 + 0x3F800;
        var target = 16 + 524288 + 0x1800;
        image.AsSpan(source, 1024).CopyTo(image.AsSpan(target));
        image.AsSpan(source, 1024).Clear();
        byte[] loader = [0xA9, 0, 0x8D, 0, 0x80, 0xA9, 6, 0x8D, 1, 0x80, 0xA9, 1, 0x8D, 0, 0x80,
            0xA9, 8, 0x8D, 1, 0x80, 0xA9, 0, 0x85, 0, 0xA9, 3, 0x85, 1, 0xA9, 0, 0x8D, 6, 0x20,
            0xA0, 0, 0x8C, 6, 0x20, 0xAD, 7, 0x20, 0xAD, 7, 0x20, 0x91, 0, 0xC8, 0xD0, 0xF8];
        loader.CopyTo(image, 16 + 0xBE00);
        new byte[] { 0xA9, 0xA0, 0x8D, 0x80, 0x68, 0x6C, 0xF0, 0xFF }.CopyTo(image, target + 0x80);
        new byte[] { 0xA9, 0xB0, 0x8D, 0xA0, 0x68, 0x6C, 0xFC, 0xFF }.CopyTo(image, target + 0x90);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 131072 - 16), 0xC105);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 32, 0 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xE003, 0xC105 }));
    }

    [Test]
    public void mapper_348_should_pair_a_normal_group_with_a_small_game_in_the_last_group()
    {
        // Arrange
        var image = BankedMenu(348, 0x380, 0x398);
        new byte[] { 0xA9, 0x84, 0x8D, 0x84, 0x68, 0x6C, 0xFC, 0xFF }.CopyTo(image, 16 + 0xBC80);
        new byte[] { 0xA9, 1, 0x4C, 0xD0, 0x9F }.CopyTo(image, 16 + 0xBC98);
        byte[] launch = [0x48, 0x0A, 0x0A, 0x20, 0xF0, 0x9F, 0xA9, 0, 0x8D, 0, 0xA0, 0x68, 0x4C, 0xC0, 3];
        launch.CopyTo(image, 16 + 0x1BFD0);
        new byte[] { 0x0A, 0x0A, 0x4C, 0xB0, 0x9F }.CopyTo(image, 16 + 0x1BFF0);
        new byte[] { 0x0A, 0xA2, 0, 0x8E, 0, 0x80, 0x8D, 1, 0x80 }.CopyTo(image, 16 + 0x1BFB0);
        byte[] bank = [0x0A, 0x0A, 0xA2, 6, 0x8E, 0, 0x80, 0x8D, 1, 0x80, 9, 1, 0xE8, 0x8E, 0, 0x80,
            0x8D, 1, 0x80, 0xA9, 0x1C, 0x8D, 0x1C, 0x68, 0x6C, 0xFC, 0xFF];
        bank.CopyTo(image, 16 + 0xBCC0);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 56 * 8192 - 4), 0xC050);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 4, 0 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 16, 52 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 128, 160 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xE002, 0xC050 }));
        Assert.That(games[1].ProgramRom.Length, Is.EqualTo(32768));
        Assert.That(games[1].VerticalMirroring, Is.True);
    }

    private byte[] BankedMenu(int mapper, params ushort[] addresses)
    {
        var image = Menu(mapper, 4, addresses);
        var source = 16 + 0x3F800;
        image.AsSpan(source, 1024).CopyTo(image.AsSpan(16 + 0xBC00));
        image.AsSpan(source, 1024).Clear();
        var fixedBank = 16 + 0x1C000;
        new byte[] { 0xA9, 0x15, 0x8D, 1, 0x80, 0x4C, 0, 0xFF }.CopyTo(image, fixedBank + 0x3FC8);
        new byte[] { 0xA9, 6, 0x8D, 0, 0x80, 0xA9, 0x1D, 0x8D, 1, 0x80 }.CopyTo(image, fixedBank + 0x3F00);
        byte[] copy = [0xA2, 0, 0xBD, 0, 0xBC, 0x9D, 0, 3, 0xBD, 0, 0xBD, 0x9D, 0, 4,
            0xBD, 0, 0xBE, 0x9D, 0, 5, 0xBD, 0, 0xBF, 0x9D, 0, 6, 0xBD, 0, 0x9F, 0x9D, 0, 7, 0xE8, 0xD0, 0xDF];
        copy.CopyTo(image, fixedBank + 0x3F50);
        return image;
    }

    private byte[] Menu(int mapper, int count, params ushort[] addresses)
    {
        var image = Image(mapper, 32, 64);
        for (var index = 1; index <= 4; index++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 131072 * index - 4), (ushort)(0xE000 + index));
        }
        var end = mapper switch { 49 => 0x20000, _ => 0x40000 };
        var page = 0xFC - count;
        var source = 16 + end - (256 * (0x100 - page));
        var copy = new List<byte> { 0xA2, 0 };
        for (var index = 0; index < count; index++)
        {
            copy.AddRange([0xBD, 0, (byte)(page + index), 0x9D, 0, (byte)(3 + index)]);
        }
        copy.AddRange([0xE8, 0xD0, (byte)(253 - count * 6)]);
        var position = mapper switch { 49 => 16 + end - 128, _ => source + 0x48 };
        copy.CopyTo(image, position);
        byte[] read = [0xA5, 0x33, 0x0A, 0xA8, 0xB9, 0xDC, 3, 0x85, 1, 0xC8, 0xB9, 0xDC, 3, 0x85, 0,
            0xA0, 0, 0xB1, 0, 0x99, 0, 3, 0xC8, 0xC0, 20, 0x90, 0xF6];
        read.CopyTo(image, source + 0x210);
        byte[] limit = [0x0A, 0x0A, 0x18, 0x69, 4, 0xA8, 0xB9, 0x6A, 6, 0x95, 0x3B, 0xCA, 0x88, 0xD0, 0xF7];
        limit.CopyTo(image, source + 0x330);
        image[source + 0x36B] = (byte)(addresses.Length - 1);
        image[source + 0x36C] = (byte)addresses.Length;
        for (var index = 0; index < addresses.Length; index++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(image.AsSpan(source + 0xDC + 2 * index), addresses[index]);
        }
        return image;
    }

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(data => NromCartridge.FromINes(data)).ToArray();
}
