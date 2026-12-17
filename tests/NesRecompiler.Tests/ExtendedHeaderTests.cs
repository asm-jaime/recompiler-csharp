using System.Security.Cryptography;
using System.Text;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class ExtendedHeaderTests : BoardFixture
{
    [Test]
    public void mmc3_should_accept_a_complete_512_kib_character_section()
    {
        // Arrange
        var image = Image(4, 32, 64);
        image[^1] = 0x39;

        // Act
        var card = NromCartridge.FromINes(image);

        // Assert
        Assert.That(card.CharacterRom.Length, Is.EqualTo(524288));
        Assert.That(card.CharacterRom.Span[^1], Is.EqualTo(0x39));
    }

    [Test]
    public void nes_two_should_use_the_high_program_count_for_large_address_latches()
    {
        // Arrange
        var image = Image(235, 256, 0, 0);
        image[11] = 7;
        image[^1] = 0x11;

        // Act
        var card = NromCartridge.FromINes(image);

        // Assert
        Assert.That(card.ProgramRom.Length, Is.EqualTo(4194304));
        Assert.That(card.ProgramRom.Span[^1], Is.EqualTo(0x11));
        Assert.That(card.CharacterRamSize, Is.EqualTo(8192));
    }

    [Test]
    public void onebus_should_allow_verified_vt02_and_vt03_layouts_only_on_their_own_board()
    {
        // Arrange
        var image = new byte[32768];
        var digest = Convert.ToHexString(SHA1.HashData(image));
        var entry = $$"""
            <nes20db><game>
              <prgrom size="32768" sha1="{{digest}}" />
              <rom size="32768" sha1="{{digest}}" />
              <pcb mapper="256" submapper="1" mirroring="V" battery="0" />
              <console type="6" region="0" />
            </game></nes20db>
            """;
        var second = entry.Replace("type=\"6\"", "type=\"7\"");
        var wrong = entry.Replace("mapper=\"256\"", "mapper=\"0\"");

        // Act
        var vt02 = Read(entry).Find(image);
        var vt03 = Read(second).Find(image);
        Action invalid = () => Read(wrong).Find(image);

        // Assert
        Assert.That(vt02!.Mapper, Is.EqualTo(256));
        Assert.That(vt03!.Submapper, Is.EqualTo(1));
        Assert.That(invalid, Throws.TypeOf<NotSupportedException>());
    }

    private CartridgeDatabase Read(string text)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
        return new CartridgeDatabase(stream);
    }
}
