using NesRecompiler.Host;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class GraphicsTests
{
    private DirectoryInfo directory = null!;

    [SetUp]
    public void CreateDirectory() => directory = Directory.CreateTempSubdirectory();

    [TearDown]
    public void DeleteDirectory() => directory.Delete(true);

    private NromCartridge Cartridge()
    {
        var image = new byte[16 + 32768 + 8192];
        "NES\x1A"u8.CopyTo(image);
        image[4] = 2;
        image[5] = 1;
        image[6] = 0x40;
        image[16 + 32768 + 6 * 1024] = 0xA0;
        image[16 + 32768 + 6 * 1024 + 8] = 0x60;
        return NromCartridge.FromINes(image);
    }

    private DendyConsole Render(NromCartridge cartridge)
    {
        var console = DendyConsole.PowerOn(cartridge);
        new GraphicsResources().Load(directory.FullName, console, cartridge);
        console.Write(0x8000, 0);
        console.Write(0x8001, 6);
        console.Write(0x2006, 0x3F);
        console.Write(0x2006, 0x11);
        console.Write(0x2007, 0x21);
        console.Write(0x2007, 0x22);
        console.Write(0x2007, 0x23);
        console.Write(0x2006, 0);
        console.Write(0x2006, 0);
        console.Write(0x2004, 7);
        console.Write(0x2004, 0);
        console.Write(0x2004, 0);
        console.Write(0x2004, 8);
        console.Write(0x2001, 0x1E);
        while (console.Frame < 2)
        {
            console.Read(0);
        }
        return console;
    }

    [Test]
    public void indexed_sprite_edit_should_follow_physical_chr_without_changing_background_or_rom()
    {
        // Arrange
        var cartridge = Cartridge();
        var original = Render(cartridge).Pixels;
        new GraphicsResources().Export(directory.FullName, cartridge);
        var path = Path.Combine(directory.FullName, "graphics", "sprites", "chr-006.png");
        var png = new TileSheet();
        var indices = png.Read(path);
        var unchanged = Render(cartridge).Pixels;

        // Act
        indices[0] = 0;
        indices[3] = 3;
        png.Write(path, indices);
        var edited = Render(cartridge).Pixels;
        File.Delete(path);
        var restored = Render(cartridge).Pixels;

        // Assert
        Assert.That(unchanged, Is.EqualTo(original));
        Assert.That(original[8 * 256 + 8], Is.EqualTo(0x21));
        Assert.That(edited[8 * 256 + 8], Is.EqualTo(1));
        Assert.That(edited[8 * 256 + 11], Is.EqualTo(0x23));
        Assert.That(edited[8 * 256 + 16], Is.EqualTo(1));
        Assert.That(restored, Is.EqualTo(original));
        Assert.That(cartridge.CharacterRom.Span[6144], Is.EqualTo(0xA0));
    }

    [Test]
    public void palette_text_should_recolor_one_sprite_ink_and_leave_other_slots_alone()
    {
        // Arrange
        var cartridge = Cartridge();
        new GraphicsResources().Export(directory.FullName, cartridge);
        var path = Path.Combine(directory.FullName, "palettes", "sprite-0.txt");

        // Act
        File.WriteAllText(path, "21 = 30 21 21\n");
        var pixels = Render(cartridge).Pixels;

        // Assert
        Assert.That(pixels[8 * 256 + 8], Is.EqualTo(0x30));
        Assert.That(pixels[8 * 256 + 9], Is.EqualTo(0x22));
        Assert.That(pixels[8 * 256 + 10], Is.EqualTo(0x23));
        Assert.That(pixels[8 * 256 + 16], Is.EqualTo(1));
    }

    [Test]
    public void transparent_sprite_override_should_preserve_original_sprite_zero_hit_for_cpu_timing()
    {
        // Arrange
        var cartridge = Cartridge();
        new GraphicsResources().Export(directory.FullName, cartridge);
        var original = Render(cartridge);

        // Act
        var path = Path.Combine(directory.FullName, "graphics", "sprites", "chr-006.png");
        new TileSheet().Write(path, new byte[4096]);
        var edited = Render(cartridge);

        // Assert
        Assert.That(original.Read(0x2002) & 64, Is.EqualTo(64));
        Assert.That(edited.Read(0x2002) & 64, Is.EqualTo(64));
        Assert.That(edited.Pixels[8 * 256 + 8], Is.EqualTo(1));
    }

    [Test]
    public void invalid_palette_and_corrupt_png_should_report_the_broken_resource()
    {
        // Arrange
        var cartridge = Cartridge();
        new GraphicsResources().Export(directory.FullName, cartridge);
        var path = Path.Combine(directory.FullName, "palettes", "sprite-0.txt");
        File.WriteAllText(path, "21 = FF 21 21");

        // Act
        var palette = Assert.Throws<InvalidDataException>(() => Render(cartridge));
        File.Delete(path);
        var image = Path.Combine(directory.FullName, "graphics", "sprites", "chr-006.png");
        File.WriteAllBytes(image, [0, 1]);
        var png = Assert.Throws<InvalidDataException>(() => Render(cartridge));

        // Assert
        Assert.That(palette!.Message, Does.Contain("sprite-0.txt"));
        Assert.That(png!.Message, Does.Contain("chr-006.png"));
    }
}
