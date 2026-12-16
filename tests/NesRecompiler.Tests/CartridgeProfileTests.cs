namespace NesRecompiler.Tests;

public sealed class CartridgeProfileTests
{
    [Test]
    public void comparator_should_expect_surom_for_legacy_mapper_one_with_512_kib_prg_and_chr_ram()
    {
        // Arrange
        var profile = new CartridgeProfile();
        var large = new byte[16 + 512 * 1024];
        Convert.FromHexString("4E45531A20001000").CopyTo(large, 0);
        var small = large[..(16 + 256 * 1024)];
        small[4] = 16;

        // Act
        var largeBoard = profile.Board(large);
        var smallBoard = profile.Board(small);

        // Assert
        Assert.That(largeBoard, Is.EqualTo("SuROM"));
        Assert.That(smallBoard, Is.EqualTo("SxROM"));
    }

    [Test]
    public void comparator_should_check_the_actual_board_for_each_supported_mapper()
    {
        // Arrange
        var profile = new CartridgeProfile();
        var boards = new[] { "NROM", "SxROM", "UxROM", "CNROM", "TxROM", "AxROM" };
        var mappers = new[] { 0, 1, 2, 3, 4, 7 };

        // Act
        var actual = mappers.Select(mapper =>
        {
            var image = new NromImage().Bytes;
            image[6] = (byte)(mapper << 4);
            return profile.Board(image);
        }).ToArray();

        // Assert
        Assert.That(actual, Is.EqualTo(boards));
    }

    [Test]
    public void comparator_should_reject_unknown_boards_even_when_low_mapper_bits_match()
    {
        // Arrange
        var profile = new CartridgeProfile();
        var image = new NromImage().Bytes;
        image[7] = 8;
        image[8] = 1;

        // Act
        Action readBoard = () => profile.Board(image);

        // Assert
        Assert.Throws<NotSupportedException>(readBoard);
    }

    [Test]
    public void comparator_should_read_both_gamepads_and_reject_keyboard_input()
    {
        // Arrange
        var profile = new CartridgeProfile();

        // Act
        var both = profile.Buttons("81,42");
        var single = profile.Buttons("20");
        Action unsupported = () => profile.Buttons("00,00,F2");

        // Assert
        Assert.That(both, Is.EqualTo(((byte)0x81, (byte)0x42)));
        Assert.That(single, Is.EqualTo(((byte)0x20, (byte)0)));
        Assert.Throws<FormatException>(unsupported);
    }
}
