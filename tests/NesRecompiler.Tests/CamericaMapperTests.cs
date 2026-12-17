using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class CamericaMapperTests
{
    private byte[] Image(byte banks = 16)
    {
        var image = new byte[16 + banks * 16384];
        "NES\x1A"u8.CopyTo(image);
        image[4] = banks;
        image[6] = 0x71;
        image[7] = 0x40;
        for (var bank = 0; bank < banks; bank++)
        {
            image[16 + bank * 16384] = (byte)bank;
        }
        image[^3] = 0xC1;
        return image;
    }

    [Test]
    public void camerica_mapper_should_switch_only_on_upper_writes_without_bus_conflicts()
    {
        // Arrange
        var cartridge = NromCartridge.FromINes(Image());
        var console = DendyConsole.PowerOn(cartridge);
        var reads = new List<byte> { console.Read(0x8000) };
        ushort[] writes = [0xC000, 0x8000, 0x8FFF, 0x9000, 0xA000, 0xBFFF, 0xD000, 0xE000, 0xFFFF];

        // Act
        for (var index = 0; index < writes.Length; index++)
        {
            console.Write(writes[index], (byte)(33 + index));
            reads.Add(console.Read(0x8000));
        }

        // Assert
        Assert.That(cartridge.MapperNumber, Is.EqualTo(71));
        Assert.That(cartridge.HasBankedProgram, Is.True);
        Assert.That(cartridge.ResetVector, Is.EqualTo(0xC100));
        Assert.That(reads, Is.EqualTo(new byte[] { 0, 1, 1, 1, 1, 1, 1, 7, 8, 9 }));
        Assert.That(console.ProgramOffset(0x8001), Is.EqualTo(9 * 16384 + 1));
        Assert.That(console.Read(0xC000), Is.EqualTo(15));
        Assert.That(console.Read(0xFFFD), Is.EqualTo(0xC1));
    }

    [Test]
    public void camerica_mapper_should_keep_expansion_writes_visible_and_reject_outer_collections()
    {
        // Arrange
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(Image()));
        var warnings = new List<BusAccess>();
        console.UnmappedWrite = warnings.Add;
        var outer = Image(80);

        // Act
        console.Write(0x5FFF, 0x42);
        Action load = () => NromCartridge.FromINes(outer);

        // Assert
        Assert.That(warnings.Single().Address, Is.EqualTo(0x5FFF));
        Assert.Throws<NotSupportedException>(() => load());
    }
}
