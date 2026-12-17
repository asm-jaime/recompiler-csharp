namespace NesRecompiler.Tests;

public sealed class CamericaSplitTests
{
    private byte[] Collection()
    {
        var image = new byte[16 + 3 * 262144];
        "NES\x1A"u8.CopyTo(image);
        image[4] = 48;
        image[6] = 0x81;
        image[7] = 0x60;
        for (var group = 0; group < 3; group++)
        {
            var start = 16 + group * 262144;
            Array.Fill(image, (byte)(group + 1), start, 262144);
            image[start + 262144 - 3] = 0xC0;
        }
        return image;
    }

    [Test]
    public void camerica_split_should_follow_explicit_menu_order_and_change_only_the_requested_reset_vector()
    {
        // Arrange
        var image = Collection();
        var original = image.ToArray();

        // Act
        var games = new CamericaSplit().Extract(image, ["2", "0@D123", "1"]);

        // Assert
        Assert.That(image, Is.EqualTo(original));
        Assert.That(games, Has.Length.EqualTo(3));
        foreach (var game in games)
        {
            Assert.That(game, Has.Length.EqualTo(16 + 262144));
            Assert.That(game[..16], Is.EqualTo(Convert.FromHexString("4E45531A100071400000000000000000")));
        }
        Assert.That(games[0][16..], Is.EqualTo(image[(16 + 2 * 262144)..]));
        Assert.That(games[2][16..], Is.EqualTo(image[(16 + 262144)..(16 + 2 * 262144)]));
        var firstGroup = image[16..(16 + 262144)];
        firstGroup[^4] = 0x23;
        firstGroup[^3] = 0xD1;
        Assert.That(games[1][16..], Is.EqualTo(firstGroup));
    }

    [Test]
    public void camerica_split_should_accept_a_legacy_collection_header_and_keep_horizontal_mirroring()
    {
        // Arrange
        var image = Collection();
        image[6] = 0x70;
        image[7] = 0x40;
        image[15] = 0x99;

        // Act
        var games = new CamericaSplit().Extract(image, ["1", "2", "0"]);

        // Assert
        Assert.That(games[0][6], Is.EqualTo(0x70));
        Assert.That(games[0][15], Is.Zero);
        Assert.That(games[0][16], Is.EqualTo(2));
        Assert.That(games[0][^3], Is.EqualTo(0xC0));
    }

    [Test]
    public void camerica_split_should_reject_ambiguous_sections_and_invalid_selections()
    {
        // Arrange
        var image = Collection();
        var split = new CamericaSplit();
        string[] order = ["0", "1", "2"];

        // Act
        Action truncated = () => split.Extract(image[..^1], order);
        Action extra = () => split.Extract([.. image, 0], order);
        Action outside = () => split.Extract(image, ["0", "1", "3"]);
        Action missing = () => split.Extract(image, []);
        Action invalidReset = () => split.Extract(image, ["0@8000", "1", "2"]);

        // Assert
        Assert.Throws<InvalidDataException>(() => truncated());
        Assert.Throws<InvalidDataException>(() => extra());
        Assert.Throws<InvalidDataException>(() => outside());
        Assert.Throws<InvalidDataException>(() => missing());
        Assert.Throws<InvalidDataException>(() => invalidReset());
        foreach (var (index, value) in new[] { (0, 0), (4, 47), (5, 1), (6, 0x85), (6, 0x83),
            (6, 0x89), (7, 0x68), (7, 0x20), (16 + 262144 - 3, 0x02) })
        {
            var invalid = image.ToArray();
            invalid[index] = (byte)value;
            Assert.Throws<InvalidDataException>(() => split.Extract(invalid, order));
        }
    }
}
