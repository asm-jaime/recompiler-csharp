using System.Security.Cryptography;
using System.Text;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class CartridgeDatabaseTests
{
    [Test]
    public void database_should_resolve_a_mislabeled_multicart_and_preserve_the_original_image()
    {
        // Arrange
        var image = new NromImage(8).Bytes;
        image[6] = 1;
        image[7] = 0xF1;
        image[16 + 131072 - 3] = 0xC0;
        var original = image.ToArray();
        var database = Database(image[16..], 131072, 176, 1);

        // Act
        var layout = database.Find(image);
        var cartridge = NromCartridge.FromImage(image, layout);

        // Assert
        Assert.That(layout, Is.Not.Null);
        Assert.That(cartridge.MapperNumber, Is.EqualTo(176));
        Assert.That(cartridge.Submapper, Is.EqualTo(1));
        Assert.That(cartridge.ProgramRom.Length, Is.EqualTo(131072));
        Assert.That(cartridge.CharacterRom.Length, Is.EqualTo(8192));
        Assert.That(cartridge.ImageSha256, Is.EqualTo(Convert.ToHexString(SHA256.HashData(original))));
        Assert.That(cartridge.VerticalMirroring, Is.False);
        Assert.That(image, Is.EqualTo(original));
    }

    [Test]
    public void database_should_match_a_headerless_payload_only_when_size_and_digest_agree()
    {
        // Arrange
        var data = new NromImage().Bytes[16..];
        data[0] = 0xEA;
        data[16384] = 0x77;
        var database = Database(data, 16384, 0, 0);
        var changed = data.ToArray();
        changed[42]++;

        // Act
        var layout = database.Find(data);
        var cartridge = NromCartridge.FromImage(data, layout);
        var modified = database.Find(changed);
        var truncated = database.Find(data[..^1]);

        // Assert
        Assert.That(layout!.HeaderSize, Is.Zero);
        Assert.That(cartridge.Read(0x8000), Is.EqualTo(0xEA));
        Assert.That(cartridge.CharacterRom.Span[0], Is.EqualTo(0x77));
        Assert.That(modified, Is.Null);
        Assert.That(truncated, Is.Null);
    }

    [Test]
    public void database_should_reject_conflicting_layouts_and_incorrect_section_digests()
    {
        // Arrange
        var data = new NromImage().Bytes[16..];
        var first = Entry(data, 16384, 0, 0);
        var second = Entry(data, 16384, 1, 0);
        var conflict = Read(first + second);
        var damaged = Read(first.Replace(Digest(data[..16384]), new string('0', 40)));

        // Act
        var ambiguous = conflict.Find(data);
        var inconsistent = damaged.Find(data);

        // Assert
        Assert.That(ambiguous, Is.Null);
        Assert.That(inconsistent, Is.Null);
    }

    [Test]
    public void database_should_leave_an_unmatched_header_to_the_normal_loader()
    {
        // Arrange
        var image = new NromImage().Bytes;
        var database = Database(image[16..], 16384, 1, 0);
        image[100] = 1;

        // Act
        var cartridge = NromCartridge.FromImage(image, database.Find(image));

        // Assert
        Assert.That(cartridge.MapperNumber, Is.Zero);
        Assert.That(cartridge.ProgramRom.Span[84], Is.EqualTo(1));
    }

    [Test]
    public void database_should_reject_a_size_mismatch_before_slicing_the_image()
    {
        // Arrange
        var image = new NromImage().Bytes;
        var layout = new CartridgeLayout(16, 32768, 8192, 0, 0, 0, 0, 0);

        // Act
        Action load = () => NromCartridge.FromImage(image, layout);

        // Assert
        Assert.That(load, Throws.TypeOf<InvalidDataException>().With.Message.Contains("layout"));
    }

    [Test]
    public void database_should_verify_the_payload_after_a_copier_prefix_and_keep_the_whole_image_identity()
    {
        // Arrange
        var image = CopierImage();
        var database = Database(image[272..], 131072, 4, 0);
        var original = image.ToArray();

        // Act
        var layout = database.Find(image);
        var cartridge = NromCartridge.FromImage(image, layout);

        // Assert
        Assert.That(layout?.HeaderSize, Is.EqualTo(272));
        Assert.That(new CartridgeSplitter().Split(image, layout), Is.Empty);
        Assert.That(cartridge.MapperNumber, Is.EqualTo(4));
        Assert.That(cartridge.ProgramRom.ToArray(), Is.EqualTo(original[272..(272 + 131072)]));
        Assert.That(cartridge.CharacterRom.ToArray(), Is.EqualTo(original[(272 + 131072)..]));
        Assert.That(cartridge.ImageSha256, Is.EqualTo(Convert.ToHexString(SHA256.HashData(original))));
        Assert.That(image, Is.EqualTo(original));
    }

    [Test]
    public void copier_prefix_should_require_the_matching_header_padding_and_exact_payload()
    {
        // Arrange
        var image = CopierImage();
        var database = Database(image[272..], 131072, 4, 0);
        var layout = new CartridgeLayout(272, 131072, 8192, 4, 0, 0, 0, 0);
        var invalid = new List<byte[]>();
        foreach (var offset in new[] { 4, 6, 7, 16, 23, 24, 271 })
        {
            var changed = image.ToArray();
            changed[offset] ^= 4;
            invalid.Add(changed);
        }
        var corrupt = image.ToArray();
        corrupt[^1]++;

        // Act
        var matches = invalid.Append(corrupt).Select(candidate => database.Find(candidate)).ToArray();
        var loaders = invalid.Select(candidate => (Action)(() => NromCartridge.FromImage(candidate, layout)));
        var splitters = invalid.Select(candidate => (Action)(() => new CartridgeSplitter().Split(candidate, layout)));

        // Assert
        Assert.That(matches, Is.All.Null);
        foreach (var load in loaders.Concat(splitters))
        {
            Assert.That(load, Throws.TypeOf<InvalidDataException>());
        }
    }

    private byte[] CopierImage()
    {
        var data = new NromImage(8).Bytes;
        data[6] = 0x61;
        data[16] = 0x78;
        data[^1] = 0x45;
        var image = new byte[data.Length + 256];
        data.AsSpan(0, 16).CopyTo(image);
        image.AsSpan(24, 248).Fill(0xFF);
        data.AsSpan(16).CopyTo(image.AsSpan(272));
        return image;
    }

    private CartridgeDatabase Database(byte[] bytes, int programSize, int mapper, int submapper) =>
        Read(Entry(bytes, programSize, mapper, submapper));

    private CartridgeDatabase Read(string entries)
    {
        using var xml = new MemoryStream(Encoding.UTF8.GetBytes($"<nes20db>{entries}</nes20db>"));
        return new CartridgeDatabase(xml);
    }

    private string Entry(byte[] bytes, int programSize, int mapper, int submapper) => $$"""
        <game>
          <prgrom size="{{programSize}}" sha1="{{Digest(bytes[..programSize])}}" />
          <chrrom size="{{bytes.Length - programSize}}" sha1="{{Digest(bytes[programSize..])}}" />
          <rom size="{{bytes.Length}}" sha1="{{Digest(bytes)}}" />
          <pcb mapper="{{mapper}}" submapper="{{submapper}}" mirroring="H" battery="0" />
          <console type="0" region="0" />
        </game>
        """;

    private string Digest(byte[] data) => Convert.ToHexString(SHA1.HashData(data));
}
