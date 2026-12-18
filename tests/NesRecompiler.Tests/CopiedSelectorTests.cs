using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class CopiedSelectorTests : BoardFixture
{
    private const int Character = 16 + 65536;
    private const int Group = Character + 0x1700;
    private const int Argument = Character + 0x1800;
    private const int Dispatch = Character + 0x1920;

    [Test]
    public void graphics_selector_should_map_banks_and_keep_each_distinct_ram_setting()
    {
        // Arrange
        var image = Menu();
        var original = image.ToArray();
        var layout = new CartridgeLayout(16, 65536, 32768, 217, 0, 0, 0, 1);

        // Act
        var games = new CartridgeSplitter().Split(image, layout);
        var cards = games.Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(cards.Select(card => card.MapperNumber), Is.EqualTo(new[] { 0, 0, 0, 0, 0, 0 }));
        Assert.That(cards.Select(card => card.ProgramRom.Span[0]), Is.EqualTo(new[] { 0, 2, 2, 2, 4, 4 }));
        Assert.That(cards.Select(card => card.CharacterRom.Span[0]), Is.EqualTo(new[] { 8, 16, 16, 16, 24, 24 }));
        Assert.That(cards.Select(card => card.ProgramRom.Length / 16384), Is.EqualTo(new[] { 1, 1, 1, 1, 2, 2 }));
        Assert.That(cards.All(card => card.ResetVector == 0x7000), Is.True);
        Assert.That(cards[0].Trainer.Span[..8].ToArray(), Is.EqualTo(new byte[] { 0xA9, 6, 0x8D, 0xFF, 7, 0x4C, 8, 0x80 }));
        Assert.That(cards[1].Trainer.Span[..8].ToArray(), Is.EqualTo(new byte[] { 0xA9, 2, 0x8D, 0xB8, 1, 0x4C, 0x24, 0xC5 }));
        Assert.That(cards[2].Trainer.Span[1], Is.EqualTo(4));
        Assert.That(cards[3].Trainer.Span[1], Is.EqualTo(130));
        Assert.That(cards[4].Trainer.Span.IndexOf(new byte[] { 0xA9, 2, 0x8D, 4, 7 }), Is.Positive);
        Assert.That(cards[5].Trainer.Span.IndexOf(new byte[] { 0xA9, 11, 0x8D, 4, 7 }), Is.Positive);
        Assert.That(image, Is.EqualTo(original));
    }

    [Test]
    public void clean_and_dirty_address_headers_should_follow_the_verified_copy_routine()
    {
        // Arrange
        var image = Menu();
        var clean = image.ToArray();
        clean[7] = 0xC0;
        var alternate = image.ToArray();
        alternate[6] = 0x91;
        alternate[7] = 0xD0;

        // Act
        var raw = new CartridgeSplitter().Split(image);
        var regular = new CartridgeSplitter().Split(clean);
        var corrected = new CartridgeSplitter().Split(alternate);

        // Assert
        Assert.That(raw, Has.Length.EqualTo(6));
        Assert.That(regular, Is.EqualTo(raw));
        Assert.That(corrected, Is.EqualTo(raw));
    }

    [Test]
    public void graphics_selector_should_require_linked_tables_and_confine_argument_patches_to_the_copy()
    {
        // Arrange
        var image = Menu();
        var layout = new CartridgeLayout(16, 65536, 32768, 217, 0, 0, 0, 1);
        var invalid = new[] { Group, Dispatch + 10, Character + 0x1051, Character + 0x19CB,
            Character + 0x19E5, Character + 0x1A24, Character + 0x1B21, 16 + 0x3222 };
        var candidates = invalid.Select(position =>
        {
            var candidate = image.ToArray();
            candidate[position] = 0x3F;
            return candidate;
        }).ToArray();

        // Act
        var games = new CartridgeSplitter().Split(image, layout);
        var rejected = candidates.Select(candidate => new CartridgeSplitter().Split(candidate, layout)).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(6));
        Assert.That(rejected.All(result => result.Length == 0), Is.True);
    }

    [Test]
    public void selectors_should_keep_the_lower_program_when_interrupt_and_reset_jump_into_shared_code()
    {
        // Arrange
        var image = Menu();
        var lower = image.AsSpan(16, 16384);
        var upper = image.AsSpan(16 + 16384, 16384);
        BinaryPrimitives.WriteUInt16LittleEndian(upper[^6..], 0x9E10);
        BinaryPrimitives.WriteUInt16LittleEndian(upper[^4..], 0x9E32);
        byte[] interrupt = [0x48, 0xAD, 0x21, 1, 0xF0, 12, 0xC9, 32, 0xF0, 4, 0x68, 0x4C, 0x30, 0xDA,
            0x68, 0x4C, 0xA8, 0x8D, 0x68, 0x4C, 0x92, 0x80];
        interrupt.CopyTo(lower[0x1E10..]);
        byte[] reset = [0x78, 0xD8, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, 0x4C, 0, 0xA0];
        reset.CopyTo(lower[0x1E32..]);

        // Act
        var games = new CartridgeSplitter().Split(image);
        var child = NromCartridge.FromINes(games[1]);

        // Assert
        Assert.That(child.ProgramRom.Length, Is.EqualTo(32768));
        Assert.That(child.ProgramRom.Span[0], Is.Zero);
        Assert.That(child.ProgramRom.Span[16384], Is.EqualTo(2));
        Assert.That(child.NmiVector, Is.EqualTo(0x9E10));
        Assert.That(child.ProgramRom.Span.Slice(0x1E10, interrupt.Length).ToArray(), Is.EqualTo(interrupt));
        Assert.That(child.CharacterRom.Span[0], Is.EqualTo(16));
        Assert.That(child.Trainer.Span[..8].ToArray(), Is.EqualTo(new byte[] { 0xA9, 2, 0x8D, 0xB8, 1, 0x4C, 0x24, 0xC5 }));
    }

    private byte[] Menu()
    {
        var image = Image(204, 4, 4);
        image[6] |= 1;
        image[7] |= 1;
        image[Character + 31] = 1;
        byte[] copy = [0x20, 0, 0xB1, 0xA0, 0, 0xA9, 0x18, 0x8D, 6, 0x20, 0xA9, 0, 0x85, 8,
            0x8D, 6, 0x20, 0xA9, 3, 0x85, 9, 0xAD, 7, 0x20, 0xAD, 7, 0x20, 0x91, 8, 0xC8, 0xD0, 248,
            0xE6, 9, 0xA5, 9, 0xC9, 7, 0xD0, 240, 0x4C, 0x20, 4];
        copy.CopyTo(image, Character + 0x1030);
        byte[] template = [0xA9, 0, 0x20, 0, 0, 0x8D, 0, 0x80, 0x4C, 0, 0xC0];
        template.CopyTo(image, 16 + 0x3220);
        byte[] code = [0x78, 0xD8, 0x20, 0, 0xB1, 0xA2, 255, 0xE8, 0xBD, 0x20, 0xB2, 0x9D, 0, 4,
            0xE0, 15, 0xD0, 245, 0xA9, 0, 0x85, 0, 0xA9, 3, 0x85, 1, 0xA4, 0x18, 0xB1, 0, 0x8D, 1, 4,
            0xA9, 0, 0x85, 0, 0xA9, 7, 0x85, 1, 0xA4, 0x18, 0xB1, 0, 0x0A, 0xA8,
            0xB9, 0xCA, 4, 0x8D, 6, 4, 0xB9, 0xCB, 4, 0x8D, 7, 4, 0xB9, 0xE4, 4, 0x8D, 9, 4,
            0xB9, 0xE5, 4, 0x8D, 10, 4, 0x98, 0xAA, 0xBC, 0xB0, 4, 0xBD, 0xB1, 4, 0x8C, 3, 4,
            0x8D, 4, 4, 0xC9, 5, 0xF0, 5, 0xA9, 0x8D, 0x8D, 2, 4];
        code.CopyTo(image, Dispatch);
        byte[] groups = [0, 1, 1, 2, 3, 3];
        byte[] arguments = [6, 2, 4, 2, 0, 1];
        for (var index = 0; index < 255; index++)
        {
            image[Group + index] = groups[index % groups.Length];
            image[Argument + index] = arguments[index % arguments.Length];
        }
        Row(image, 0, 0x07FF, 0xA101, 0x8008);
        Row(image, 1, 0x01B8, 0xA102, 0xC524);
        Row(image, 2, 0x0518, 0xA102, 0xC524);
        Row(image, 3, 0x0500, 0xA107, 0x800A);
        byte[] setup = [0x48, 0xA2, 48, 0xBD, 0xF0, 5, 0x9D, 0x80, 1, 0xCA, 0x10, 247, 0x68, 0xAA,
            0xA9, 5, 0x48, 0xBD, 0x20, 6, 0x48, 0x60];
        setup.CopyTo(image, Character + 0x1A00);
        byte[] shift = [9, 0x80, 0x8D, 0xB8, 1, 0x60];
        shift.CopyTo(image, Character + 0x1A18);
        byte[] patch = [0xA9, 11, 0x8D, 0x81, 1, 0x60];
        patch.CopyTo(image, Character + 0x1A20);
        byte[] body = [0xA9, 2, 0x8D, 4, 7, 0x60];
        body.CopyTo(image, Character + 0x1AF0);
        image[Character + 0x1B20] = 0x24;
        image[Character + 0x1B21] = 0x1F;
        return image;
    }

    private void Row(byte[] image, int group, ushort destination, ushort address, ushort entry)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Character + 0x19B0 + group * 2), destination);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Character + 0x19CA + group * 2), address);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Character + 0x19E4 + group * 2), entry);
    }
}
