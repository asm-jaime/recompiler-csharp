using System.Buffers.Binary;
using System.Text;
using FluentAssertions;
using Ps1Recompiler.Runtime.Disc;

namespace Ps1Recompiler.Tests;

public sealed class DiscTests
{
    private string folder = "";

    [SetUp]
    public void create_folder()
    {
        folder = Directory.CreateTempSubdirectory("ps1-disc-").FullName;
    }

    [TearDown]
    public void delete_folder()
    {
        Directory.Delete(folder, true);
    }

    private void Record(Span<byte> target, string name, int sector, int length, byte flags)
    {
        target[0] = (byte)(33 + name.Length + (name.Length + 1) % 2);
        BinaryPrimitives.WriteInt32LittleEndian(target[2..], sector);
        BinaryPrimitives.WriteInt32LittleEndian(target[10..], length);
        target[25] = flags;
        target[32] = (byte)name.Length;
        Encoding.ASCII.GetBytes(name).CopyTo(target[33..]);
    }

    private byte[] RawImage()
    {
        var image = new byte[24 * RawDisc.SectorSize];
        for (var sector = 0; sector < 24; sector++)
        {
            new SectorHeader().Write(sector, image.AsSpan(sector * RawDisc.SectorSize));
        }

        Span<byte> User(int sector)
        {
            return image.AsSpan(sector * RawDisc.SectorSize + 24, 2048);
        }

        User(16)[0] = 1;
        "CD001"u8.CopyTo(User(16)[1..]);
        Record(User(16)[156..], "\0", 20, 2048, 2);
        Record(User(20), "\0", 20, 2048, 2);
        Record(User(20)[34..], "SYSTEM.CNF;1", 21, 30, 0);
        Record(User(20)[80..], "GAME.EXE;1", 22, 3000, 0);
        "BOOT = cdrom:\\GAME.EXE;1\r\n"u8.CopyTo(User(21));
        User(22).Fill(7);
        User(23)[..952].Fill(8);
        return image;
    }

    private byte[] UncompressedChd(byte[] raw)
    {
        const int hunkSize = 8 * 2448;
        var hunks = raw.Length / RawDisc.SectorSize / 8;
        var metadata = Encoding.ASCII.GetBytes("TRACK:1 TYPE:MODE2_RAW SUBTYPE:NONE FRAMES:24 PREGAP:0 PGTYPE:MODE1 PGSUB:RW POSTGAP:0\0");
        var image = new byte[hunkSize * (hunks + 1)];
        "MComprHD"u8.CopyTo(image);
        BinaryPrimitives.WriteInt32BigEndian(image.AsSpan(8), 124);
        BinaryPrimitives.WriteInt32BigEndian(image.AsSpan(12), 5);
        BinaryPrimitives.WriteInt64BigEndian(image.AsSpan(32), hunkSize * hunks);
        BinaryPrimitives.WriteInt64BigEndian(image.AsSpan(40), 124);
        BinaryPrimitives.WriteInt64BigEndian(image.AsSpan(48), 1024);
        BinaryPrimitives.WriteInt32BigEndian(image.AsSpan(56), hunkSize);
        BinaryPrimitives.WriteInt32BigEndian(image.AsSpan(60), 2448);
        "CHT2"u8.CopyTo(image.AsSpan(1024));
        BinaryPrimitives.WriteInt32BigEndian(image.AsSpan(1028), metadata.Length);
        metadata.CopyTo(image, 1040);
        for (var hunk = 0; hunk < hunks; hunk++)
        {
            BinaryPrimitives.WriteInt32BigEndian(image.AsSpan(124 + hunk * 4), hunk + 1);
            for (var sector = 0; sector < 8; sector++)
            {
                raw.AsSpan((hunk * 8 + sector) * RawDisc.SectorSize, RawDisc.SectorSize).CopyTo(image.AsSpan(hunkSize * (hunk + 1) + sector * 2448));
            }
        }

        return image;
    }

    [TestCase("bin")]
    [TestCase("chd")]
    [TestCase("iso")]
    [TestCase("cue")]
    public void disc_files_should_be_the_same_in_every_image_format(string format)
    {
        // Arrange
        var raw = RawImage();
        var path = Path.Combine(folder, $"game.{format}");
        var data = format switch
        {
            "chd" => UncompressedChd(raw),
            "iso" => Enumerable.Range(0, 24).SelectMany(sector => raw.Skip(sector * RawDisc.SectorSize + 24).Take(2048)).ToArray(),
            _ => raw
        };
        if (format == "cue")
        {
            File.WriteAllBytes(Path.Combine(folder, "track one.bin"), raw);
            data = "FILE \"track one.bin\" BINARY\n  TRACK 01 MODE2/2352\n    INDEX 01 00:00:00\n"u8.ToArray();
        }

        File.WriteAllBytes(path, data);

        // Act
        using var disc = new DiscImageFactory().Open(path);
        var files = new DiscFiles(disc);
        var game = files.Read(files.Find("game.exe")!);

        // Assert
        disc.SectorCount.Should().Be(24);
        files.BootPath().Should().Be("GAME.EXE");
        game.Should().Equal(Enumerable.Repeat((byte)7, 2048).Concat(Enumerable.Repeat((byte)8, 952)));
    }

    [Test]
    public void cue_should_find_its_track_when_the_letter_case_differs()
    {
        // Arrange
        File.WriteAllBytes(Path.Combine(folder, "track.bin"), RawImage());
        var path = Path.Combine(folder, "game.cue");
        File.WriteAllText(path, "FILE \"TRACK.BIN\" BINARY\n  TRACK 01 MODE2/2352\n    INDEX 01 00:00:00\n");

        // Act
        using var disc = new DiscImageFactory().Open(path);

        // Assert
        disc.SectorCount.Should().Be(24);
    }

    [Test]
    public void replacement_folder_should_change_only_the_named_file()
    {
        // Arrange
        var path = Path.Combine(folder, "game.bin");
        File.WriteAllBytes(path, RawImage());
        var changes = Directory.CreateDirectory(Path.Combine(folder, "changes")).FullName;
        File.WriteAllBytes(Path.Combine(changes, "GAME.EXE"), Enumerable.Repeat((byte)9, 3000).ToArray());

        // Act
        using var disc = new DiscWithReplacements(new DiscImageFactory().Open(path), changes);
        var files = new DiscFiles(disc);

        // Assert
        disc.Replaced.Should().Equal("GAME.EXE");
        files.Read(files.Find("GAME.EXE")!).Should().OnlyContain(value => value == 9);
        files.BootPath().Should().Be("GAME.EXE");
        File.ReadAllBytes(path).Should().Equal(RawImage());
    }

    [Test]
    public void replacement_with_a_different_length_should_be_refused()
    {
        // Arrange
        var path = Path.Combine(folder, "game.bin");
        File.WriteAllBytes(path, RawImage());
        var changes = Directory.CreateDirectory(Path.Combine(folder, "changes")).FullName;
        File.WriteAllBytes(Path.Combine(changes, "GAME.EXE"), new byte[3001]);
        using var original = new DiscImageFactory().Open(path);

        // Act
        var open = () => new DiscWithReplacements(original, changes);

        // Assert
        open.Should().Throw<InvalidDataException>().WithMessage("*3000*3001*");
    }
}
