using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class JySwitchTests : BoardFixture
{
    [Test]
    public void jy_switch_should_lock_the_initial_choice_and_bypass_the_selection_prompt()
    {
        // Arrange
        var image = Pair();
        var original = image.ToArray();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(2));
        Assert.That(games.All(game => game.MapperNumber == 211 && game.ResetVector == 0xE080), Is.True);
        Assert.That(games.All(game => game.CharacterRom.Length == 262144), Is.True);
        Assert.That(games[0].ProgramRom.Span.Slice(0x502, 3).ToArray(), Is.EqualTo(new byte[] { 0xA9, 0x80, 0xEA }));
        Assert.That(games[0].ProgramRom.Span.Slice(0x652, 3).ToArray(), Is.EqualTo(new byte[] { 0xA9, 0x80, 0xEA }));
        Assert.That(games[1].ProgramRom.Span.Slice(0x502, 3).ToArray(), Is.EqualTo(new byte[] { 0xA9, 0xC0, 0xEA }));
        Assert.That(games[1].ProgramRom.Span.Slice(0x652, 3).ToArray(), Is.EqualTo(new byte[] { 0xA9, 0xC0, 0xEA }));
        Assert.That(games[1].ProgramRom.Span.Slice(0x200, 3).ToArray(), Is.EqualTo(new byte[] { 0xAD, 0, 0x50 }));
        Assert.That(image, Is.EqualTo(original));
    }

    [Test]
    public void jy_switch_should_require_both_branches_and_matching_choice_storage()
    {
        // Arrange
        var image = Pair();
        var one = image.ToArray();
        one[16 + 0x504] = 0x51;
        var two = image.ToArray();
        two[16 + 0x657] = 0;
        var unrelated = image.ToArray();
        unrelated[16 + 0x65D]++;

        // Act
        var games = Games(image);
        var rejected = new[] { one, two, unrelated }.Select(Games).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(2));
        Assert.That(rejected.All(children => children.Length == 0), Is.True);
    }

    private byte[] Pair()
    {
        var image = Image(211, 16, 32);
        byte[] read = [0xAD, 0, 0x50];
        byte[] initial = [0xA2, 0, 0xAD, 0, 0x50, 0x29, 0x40, 0xD0, 1, 0xE8, 0x86, 0x23];
        byte[] prompt = [0xA0, 0, 0xAD, 0, 0x50, 0x10, 21, 0x29, 0x40, 0xD0, 9, 0xC8, 0x84, 0x23,
            0xA9, 4, 0x8D, 0x50, 4, 0x60, 0x84, 0x23, 0xA9, 9, 0x8D, 0x50, 4, 0x60];
        read.CopyTo(image, 16 + 0x200);
        initial.CopyTo(image, 16 + 0x500);
        prompt.CopyTo(image, 16 + 0x650);
        image[16 + 262144 - 4] = 0x80;
        image[16 + 262144 - 3] = 0xE0;
        return image;
    }

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(child => NromCartridge.FromINes(child)).ToArray();
}
