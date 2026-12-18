using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class ConyMenuTests : BoardFixture
{
    private const int GroupSize = 262144;
    private const int Directory = 16 + GroupSize - 1024;

    [Test]
    public void cony_menu_should_restore_the_indirect_entry_and_extract_matching_program_and_graphics()
    {
        // Arrange
        var image = Menu();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 83, 83, 83, 83 }));
        Assert.That(games.All(game => game.Submapper == 0 && game.ProgramRom.Length == GroupSize), Is.True);
        Assert.That(games.All(game => game.CharacterRom.Length == GroupSize), Is.True);
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 0, 64, 32, 96 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[1]), Is.EqualTo(new[] { 1, 3, 2, 4 }));
        Assert.That(games.All(game => game.ResetVector == 0xFF60), Is.True);
        Assert.That(games.All(game => game.Read(game.ResetVector) == 0x78), Is.True);
        Assert.That(games.Select(Entry), Is.EqualTo(new[] { 0xC100, 0xC300, 0xC200, 0xC400 }));
    }

    [Test]
    public void cony_menu_should_reject_repeated_groups_missing_code_and_invalid_vector_pointers()
    {
        // Arrange
        var image = Menu();
        var duplicate = image.ToArray();
        duplicate[Directory + 0xE0] = 0x50;
        var missing = image.ToArray();
        missing[16 + GroupSize * 4 - 16] = 0;
        var badCopy = image.ToArray();
        badCopy[16 + GroupSize - 160 + 18] = 5;
        var invalid = image.ToArray();
        invalid[16 + GroupSize * 2 - 14] = 0x30;
        var badBank = image.ToArray();
        badBank[16 + GroupSize * 2 - 160 + 11]++;

        // Act
        var games = Games(image);
        var rejected = new[] { duplicate, missing, badCopy, invalid, badBank }.Select(Games).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(4));
        Assert.That(rejected.All(children => children.Length == 0), Is.True);
    }

    [Test]
    public void cony_menu_should_keep_the_selected_battery_backed_ram_independent()
    {
        // Arrange
        var image = Menu();
        image[6] |= 2;

        // Act
        var games = Games(image);
        var consoles = games.Select(game => DendyConsole.PowerOn(game)).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(4));
        Assert.That(games.All(game => game.BatteryBacked), Is.True);
        Assert.That(consoles.All(console => console.ProgramRam.Length == 8192), Is.True);
        consoles[0].Write(0x6000, 0xAE);
        Assert.That(consoles[0].Peek(0x6000), Is.EqualTo(0xAE));
        Assert.That(consoles[1].Peek(0x6000), Is.Not.EqualTo(0xAE));
    }

    private int Entry(NromCartridge game)
    {
        var console = DendyConsole.PowerOn(game);
        Assert.That(console.Peek(0xFF61), Is.EqualTo(0xA9));
        Assert.That(console.Peek(0xFF62), Is.Zero);
        for (ushort position = 0xFF63; position < 0xFF6C; position += 3)
        {
            Assert.That(console.Peek(position), Is.EqualTo(0x8D));
            var target = console.Peek((ushort)(position + 1)) | (console.Peek((ushort)(position + 2)) << 8);
            console.Write((ushort)target, 0);
        }
        Assert.That(console.Peek(0xFF6C), Is.EqualTo(0x4C));
        var entry = console.Peek(0xFF6D) | (console.Peek(0xFF6E) << 8);
        Assert.That(console.Peek((ushort)entry), Is.EqualTo(0x78));
        return entry;
    }

    private byte[] Menu()
    {
        var image = Image(83, 64, 128, 2);
        byte[] copy = [0x78, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 0xFF, 0xB1, 0x8D, 0, 0xB0, 0xA2, 0,
            0xBD, 0, 0xFC, 0x9D, 0, 2, 0xBD, 0, 0xFD, 0x9D, 0, 3, 0xBD, 0, 0xFE, 0x9D, 0, 4,
            0xE8, 0xD0, 0xEB, 0x4C, 0, 2];
        copy.CopyTo(image, 16 + GroupSize - 160);
        byte[] selection = [0xC0, 4, 0x90, 2, 0xA0, 0, 0x84, 0x2C, 0xA5, 0xF5, 0x29, 0xD0, 0xD0, 3, 0x4C, 0x72, 2,
            0xA4, 0x2C, 0x98, 0x18, 0x69, 0x60, 0x8D, 3, 0x51, 0xB9, 0xE0, 2, 0x8D, 0, 0xB0,
            0xB9, 0xE4, 2, 0x8D, 0, 0x81];
        selection.CopyTo(image, Directory + 0x80);
        new byte[] { 0x6C, 0xF1, 0xFF, 0, 0xA0, 0x50, 0xF0 }.CopyTo(image, Directory + 0xDD);
        for (var group = 0; group < 4; group++)
        {
            var end = 16 + GroupSize * (group + 1);
            copy.AsSpan(0, 12).CopyTo(image.AsSpan(end - 160));
            image[end - 16] = 0x4C;
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(end - 15), (ushort)(0xC100 + group * 256));
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(end - 4), 0xFF60);
            image[end - 16384 + 256 * (group + 1)] = 0x78;
            image[16 + GroupSize * (group + 4) + 1] = (byte)(group + 1);
        }
        return image;
    }

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(child => NromCartridge.FromINes(child)).ToArray();
}
