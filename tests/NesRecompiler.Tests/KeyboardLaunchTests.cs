using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class KeyboardLaunchTests : BoardFixture
{
    private const int Menu = 16;
    private const int Bank = 32768;
    private const int Cursor = 0x61;
    private const int Keys = 0x1A0;
    private const int Table = 0x400;
    private const int Installer = 0x7000;

    [Test]
    public void desktop_shortcuts_should_follow_the_menu_bank_and_enter_the_shared_keyboard_dispatch()
    {
        // Arrange
        var image = Desktop(241, 3);
        var original = image.ToArray();
        var direct = Desktop(178, 0);

        // Act
        var games = new CartridgeSplitter().Split(image);
        var second = new CartridgeSplitter().Split(direct);

        // Assert
        Assert.That(games, Has.Length.EqualTo(4));
        Assert.That(second, Has.Length.EqualTo(4));
        for (byte index = 0; index < games.Length; index++)
        {
            var expected = new byte[] { 0xA9, (byte)(65 + index), 0x85, 0x29, 0x4C, 0, 0x82 };
            var card = NromCartridge.FromINes(games[index]);
            Assert.That(card.MapperNumber, Is.EqualTo(241));
            Assert.That(card.ProgramRom.Length, Is.EqualTo(Bank * 4));
            Assert.That(card.ResetVector, Is.EqualTo(0xF000));
            Assert.That(card.ProgramRom.Span.Slice(3 * Bank + Cursor, 7).ToArray(), Is.EqualTo(expected));
            Assert.That(second[index].AsSpan(Menu + Cursor, 7).ToArray(), Is.EqualTo(expected));
            Assert.That(NromCartridge.FromINes(second[index]).MapperNumber, Is.EqualTo(178));
            Assert.That(new CartridgeSplitter().Split(games[index]), Is.Empty);
        }
        Assert.That(image, Is.EqualTo(original));
    }

    [Test]
    public void desktop_shortcuts_should_check_both_case_ranges_the_loader_and_the_matching_pointers()
    {
        // Arrange
        var image = Desktop(241, 3);
        var start = Menu + 3 * Bank;
        var wrongKey = image.ToArray();
        wrongKey[start + Keys + 25] = 0x19;
        var oneCase = image.ToArray();
        oneCase[start + Keys + 18]++;
        var noMenu = image.ToArray();
        noMenu[Menu + Installer + 25] = 2;
        var noPointer = image.ToArray();
        noPointer[start + Table + 5] = 0;
        var unrelated = image.ToArray();
        unrelated[start + 0x201] = 0x31;
        var noEntry = image.ToArray();
        noEntry[start + Cursor] = 0;

        // Act
        var games = new CartridgeSplitter().Split(image);
        var invalid = new[] { wrongKey, oneCase, noMenu, noPointer, unrelated, noEntry }
            .Select(candidate => new CartridgeSplitter().Split(candidate)).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(4));
        Assert.That(invalid.All(selection => selection.Length == 0), Is.True);
    }

    [Test]
    public void indexed_keyboard_should_install_the_bank_writer_before_starting_each_letter()
    {
        // Arrange
        var image = Installed();
        var original = image.ToArray();

        // Act
        var games = new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(4));
        for (byte index = 0; index < games.Length; index++)
        {
            Assert.That(games[index].AsSpan(Menu + 0x312, 8).ToArray(),
                Is.EqualTo(new byte[] { 0xA9, index, 0x8D, 7, 1, 0x4C, 0, 0x82 }));
            Assert.That(NromCartridge.FromINes(games[index]).ResetVector, Is.EqualTo(0xF000));
            Assert.That(games[index].AsSpan(Menu + Installer, 48).SequenceEqual(original.AsSpan(Menu + Installer, 48)),
                Is.True);
            Assert.That(new CartridgeSplitter().Split(games[index]), Is.Empty);
        }
        Assert.That(image, Is.EqualTo(original));
    }

    [Test]
    public void indexed_keyboard_should_verify_both_table_addresses_the_cursor_and_reset_target()
    {
        // Arrange
        var image = Installed();
        var target = image.ToArray();
        target[Menu + Installer + 26]++;
        var next = image.ToArray();
        next[Menu + 0x21D]++;
        var cursor = image.ToArray();
        cursor[Menu + 0x180 + 12]++;
        var invalidTarget = image.ToArray();
        invalidTarget[Menu + 0x227] = 0;
        var noService = image.ToArray();
        noService[Menu + Installer + 32] = 0;

        // Act
        var games = new CartridgeSplitter().Split(image);
        var invalid = new[] { target, next, cursor, invalidTarget, noService }
            .Select(candidate => new CartridgeSplitter().Split(candidate)).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(4));
        Assert.That(invalid.All(selection => selection.Length == 0), Is.True);
    }

    [Test]
    public void waixing_letter_bank_table_should_enter_each_handler_through_the_original_loader()
    {
        // Arrange
        var image = Waixing();
        var original = image.ToArray();

        // Act
        var games = new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(4));
        for (byte index = 0; index < games.Length; index++)
        {
            var card = NromCartridge.FromINes(games[index]);
            Assert.That(card.MapperNumber, Is.EqualTo(178));
            Assert.That(card.ProgramRom.Span.Slice(0x180, 4).ToArray(),
                Is.EqualTo(new byte[] { 0xA9, (byte)(65 + index), 0xF0, 0xF9 }));
            Assert.That(new CartridgeSplitter().Split(games[index]), Is.Empty);
        }
        Assert.That(image, Is.EqualTo(original));
    }

    [Test]
    public void waixing_letter_bank_table_should_match_key_count_both_tables_and_ram_writers()
    {
        // Arrange
        var image = Waixing();
        var count = image.ToArray();
        count[Menu + 0x189]++;
        var destination = image.ToArray();
        destination[Menu + 0x21B]++;
        var wrongCall = image.ToArray();
        wrongCall[Menu + 0x323]++;
        var outside = image.ToArray();
        outside[Menu + 0x222] = 7;
        var twice = image.ToArray();
        twice[Menu + 0x182] = 0;

        // Act
        var games = new CartridgeSplitter().Split(image);
        var invalid = new[] { count, destination, wrongCall, outside, twice }
            .Select(candidate => new CartridgeSplitter().Split(candidate)).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(4));
        Assert.That(invalid.All(selection => selection.Length == 0), Is.True);
    }

    [Test]
    public void desktop_shortcuts_should_accept_dispatchers_that_take_the_key_in_the_accumulator()
    {
        // Arrange
        var image = Desktop(178, 0);
        image[Menu + Keys + 11] = 13;
        image[Menu + Keys + 27] = 13;
        var noSubtract = image.ToArray();
        noSubtract[Menu + 0x20F] = 61;

        // Act
        var games = new CartridgeSplitter().Split(image);
        var invalid = new CartridgeSplitter().Split(noSubtract);

        // Assert
        Assert.That(games, Has.Length.EqualTo(4));
        Assert.That(games[3].AsSpan(Menu + Cursor, 7).ToArray(),
            Is.EqualTo(new byte[] { 0xA9, 68, 0x85, 0x29, 0x4C, 13, 0x82 }));
        Assert.That(invalid, Is.Empty);
    }

    [Test]
    public void desktop_should_ignore_secondary_ready_checks_after_a_choice_is_installed()
    {
        // Arrange
        var image = Desktop(241, 2);
        var start = Menu + 2 * Bank;
        image.AsSpan(start + Cursor, 7).CopyTo(image.AsSpan(start + Cursor + 44));

        // Act
        var games = new CartridgeSplitter().Split(image);
        var repeated = games.Select(game => new CartridgeSplitter().Split(game)).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(4));
        Assert.That(repeated.All(result => result.Length == 0), Is.True);
    }

    [Test]
    public void letter_bank_menu_should_skip_the_blocking_keyboard_scan_before_the_second_startup()
    {
        // Arrange
        var image = Waixing();
        byte[] start = [0x78, 0xD8, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20];
        start.CopyTo(image, Menu);
        byte[] title = [0xA9, 0x90, 0x8D, 0, 0x20, 0x85, 2, 0xA9, 14, 0x8D, 1, 0x20,
            0x20, 0x70, 0x82, 0x20, 0x40, 0x80, 0x20, 0x70, 0x80, 0x4C, 0, 0x81];
        title.CopyTo(image, Menu + 0x20);
        byte[] wait = [0xA9, 0, 0x85, 12, 0x20, 0x10, 0x84, 0x20, 0x50, 0x85, 0xB0, 251, 0x60];
        wait.CopyTo(image, Menu + 0x70);
        byte[] reset = [0x78, 0xD8, 0xA2, 0xEF, 0x9A, 0xA9, 0, 0x8D, 1, 0x20,
            0x85, 1, 0x8D, 0, 0x20, 0x85, 0];
        reset.CopyTo(image, Menu + 0x100);
        var unlinked = image.ToArray();
        unlinked[Menu + 0x70 + 11]--;

        // Act
        var games = new CartridgeSplitter().Split(image);
        var intact = new CartridgeSplitter().Split(unlinked);

        // Assert
        Assert.That(games, Has.Length.EqualTo(4));
        Assert.That(intact, Has.Length.EqualTo(4));
        Assert.That(games.All(game => game.AsSpan(Menu + 0x32, 3) is [0x4C, 0, 0x81]), Is.True);
        Assert.That(intact.All(game => game.AsSpan(Menu + 0x32, 3) is [0x20, 0x70, 0x80]), Is.True);
        Assert.That(games.Select(game => game[Menu + 0x181]), Is.EqualTo(new[] { 65, 66, 67, 68 }));
    }

    private byte[] Desktop(int board, int bank)
    {
        var image = Image(board, 8, 0);
        var start = Menu + Bank * bank;
        if (bank != 0)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Menu + Bank - 4), 0xF000);
            byte[] install = [0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, 0xA0, 0, 0xB9, 24, 0xF0,
                0x99, 0, 3, 0xC8, 0xC0, 32, 0xD0, 0xF5, 0x4C, 0, 3, 0xA9, (byte)bank, 0x8D, 0, 0x80,
                0x6C, 0xFC, 0xFF];
            install.CopyTo(image, Menu + Installer);
        }
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(start + Bank - 4), 0x8010);
        byte[] reset = [0x78, 0xD8, 0xA2, 0xFF, 0x9A];
        reset.CopyTo(image, start + 16);
        byte[] ready = [0xAD, 0x80, 1, 0xC9, 0x5A, 0xF0, 23, 0xA9, 32, 0x85, 0x29];
        ready.CopyTo(image, start + Cursor);
        byte[] choices = [0xC9, 65, 0x90, 25, 0xC9, 69, 0xB0, 5, 0x85, 0x29, 0x4C, 0, 0x82, 0xC9, 97,
            0x90, 12, 0xC9, 101, 0xB0, 8, 0x38, 0xE9, 32, 0x85, 0x29, 0x4C, 0, 0x82];
        choices.CopyTo(image, start + Keys);
        byte[] select = [0xA5, 0x29, 0xC9, 0, 0xD0, 7, 0x20, 0x33, 0x80, 0x20, 0x45, 0x80, 0x60, 0x38, 0xE9, 65,
            0x0A, 0xAA, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, 0x8D, 0x15, 0x40, 0xBD, 0, 0x84,
            0x85, 2, 0xE8, 0xBD, 0, 0x84, 0x85, 3, 0x6C, 2, 0];
        select.CopyTo(image, start + 0x200);
        Entries(image, start + Table);
        return image;
    }

    private byte[] Installed()
    {
        var image = Image(241, 8, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Menu + Bank - 4), 0xF000);
        byte[] reset = [0xD8, 0x78, 0xA2, 16, 0xA0, 0, 0xB9, 32, 0xF0, 0x99, 0xD0, 1, 0xC8, 0xCA, 0xD0, 0xF6,
            0xA9, 0, 0x8D, 0, 0x48, 0x8D, 3, 0x48, 0x4C, 0, 0x83];
        reset.CopyTo(image, Menu + Installer);
        byte[] service = [0x8D, 0, 0x80, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA,
            0xEA, 0xEA, 0xEA, 0x60];
        service.CopyTo(image, Menu + Installer + 32);
        byte[] choices = [0xC9, 65, 0x90, 35, 0xC9, 69, 0xB0, 31, 0x38, 0xE9, 65, 0x8D, 7, 1,
            0xA0, 0, 0x8C, 0, 0x20, 0x8C, 1, 0x20];
        choices.CopyTo(image, Menu + 0x180);
        byte[] launch = [0xAD, 7, 1, 0x85, 0x11, 0x20, 0x40, 0x80, 0xA9, 0, 0x8D, 0x15, 0x40, 0x8D, 0, 0x20,
            0x8D, 1, 0x20, 0xA5, 0x11, 0x0A, 0xAA, 0xBD, 0x24, 0x82, 0x85, 0x19, 0xBD, 0x25, 0x82,
            0x85, 0x1A, 0x6C, 0x19, 0];
        launch.CopyTo(image, Menu + 0x200);
        Entries(image, Menu + 0x224);
        byte[] boot = [0x78, 0xD8, 0xA9, 0x40, 0x8D, 0x17, 0x40, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20,
            0xA2, 0xEF, 0x9A, 0xAD, 4, 1, 0xC9, 0x93, 0xF0, 27, 0x20, 0x10, 0x87];
        boot.CopyTo(image, Menu + 0x300);
        return image;
    }

    private byte[] Waixing()
    {
        var image = Image(178, 8, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Menu + Bank - 4), 0x8000);
        byte[] key = [0xA5, 0x14, 0xF0, 0xF9, 0xC9, 65, 0x90, 245, 0xC9, 69, 0xB0, 6,
            0x38, 0xE9, 65, 0x4C, 0x9D, 0x81, 0xC9, 97, 0x90, 231, 0xC9, 101, 0xB0, 227, 0x38, 0xE9, 97,
            0x85, 0x22, 0xA9, 0, 0x8D, 1, 0x20, 0x8D, 0, 0x20];
        key.CopyTo(image, Menu + 0x180);
        byte[] dispatch = [0xA6, 0x22, 0xBD, 0x22, 0x82, 0x85, 0x16, 0xA5, 0x22, 0x0A, 0xAA,
            0xBD, 0x26, 0x82, 0x85, 6, 0xBD, 0x27, 0x82, 0x85, 7, 0xA0, 0, 0xB1, 6, 0x99, 0, 4,
            0xC8, 0xD0, 0xF8, 0x4C, 0, 4, 1, 2, 3, 1];
        dispatch.CopyTo(image, Menu + 0x200);
        for (var choice = 0; choice < 4; choice++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Menu + 0x226 + 2 * choice), (ushort)(0x8300 + choice * 16));
            byte[] handler = [0xA5, 0x16, 0x20, 0x70, 1, 0x4C, 0, 0x80];
            handler.CopyTo(image, Menu + 0x300 + 16 * choice);
        }
        return image;
    }

    private void Entries(byte[] image, int start)
    {
        for (var index = 0; index < 4; index++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(start + index * 2), (ushort)(0x8500 + index * 16));
        }
    }
}
