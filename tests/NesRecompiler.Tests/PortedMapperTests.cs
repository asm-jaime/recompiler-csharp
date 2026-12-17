using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class PortedMapperTests
{
    private byte[] Image(int mapper, int programBanks, int characterBanks, bool vertical = false)
    {
        var image = new byte[16 + programBanks * 16384 + characterBanks * 8192];
        "NES\x1A"u8.CopyTo(image);
        image[4] = (byte)programBanks;
        image[5] = (byte)characterBanks;
        image[6] = (byte)(((mapper & 15) << 4) | (vertical switch { true => 1, false => 0 }));
        image[7] = (byte)(mapper & 0xF0);
        for (var page = 0; page < characterBanks * 8; page++)
        {
            image[16 + programBanks * 16384 + page * 1024] = (byte)page;
        }
        return image;
    }

    private DendyConsole Start(byte[] image) => DendyConsole.PowerOn(NromCartridge.FromINes(image));

    private int Bank(DendyConsole console, ushort address) => console.ProgramOffset(address) >> 13;

    private byte Video(DendyConsole console, int address)
    {
        console.Write(0x2006, (byte)(address >> 8));
        console.Write(0x2006, (byte)address);
        console.Read(0x2007);
        return console.Read(0x2007);
    }

    private void Store(DendyConsole console, int address, byte value)
    {
        console.Write(0x2006, (byte)(address >> 8));
        console.Write(0x2006, (byte)address);
        console.Write(0x2007, value);
    }

    private int[] Pages(DendyConsole console)
    {
        Store(console, 0x2000, 1);
        Store(console, 0x2400, 2);
        Store(console, 0x2800, 3);
        Store(console, 0x2C00, 4);
        return [Video(console, 0x2000), Video(console, 0x2400), Video(console, 0x2800), Video(console, 0x2C00)];
    }

    [Test]
    public void txsrom_should_select_nametables_from_the_high_bits_of_lower_character_banks()
    {
        // Arrange
        var console = Start(Image(118, 16, 16));

        // Act
        console.Write(0x8000, 0);
        console.Write(0x8001, 0x86);
        console.Write(0x8000, 1);
        console.Write(0x8001, 2);
        console.Write(0xA000, 0);
        var pairs = Pages(console);
        var lower = Video(console, 0);
        console.Write(0x8000, 0x82);
        console.Write(0x8001, 0x85);
        console.Write(0x8000, 0x83);
        console.Write(0x8001, 6);
        console.Write(0x8000, 0x84);
        console.Write(0x8001, 7);
        console.Write(0x8000, 0x85);
        console.Write(0x8001, 0x88);
        console.Write(0x8000, 0x86);
        console.Write(0x8001, 9);
        console.Write(0xA000, 1);

        // Assert
        Assert.That(pairs, Is.EqualTo(new[] { 2, 2, 4, 4 }));
        Assert.That(lower, Is.EqualTo(6));
        Assert.That(Pages(console), Is.EqualTo(new[] { 4, 3, 3, 4 }));
        Assert.That(Video(console, 0), Is.EqualTo(5));
        Assert.That(Bank(console, 0x8000), Is.EqualTo(9));
    }

    [Test]
    public void mapper241_should_select_a_32k_bank_and_answer_expansion_reads()
    {
        // Arrange
        var console = Start(Image(241, 16, 1));

        // Act
        console.Write(0x8000, 3);
        var signature = console.Read(0x5000);

        // Assert
        Assert.That(Bank(console, 0x8000), Is.EqualTo(12));
        Assert.That(Bank(console, 0xE000), Is.EqualTo(15));
        Assert.That(signature, Is.EqualTo(0x50));
    }

    [Test]
    public void mapper015_should_follow_each_program_mode_and_mirroring_bit()
    {
        // Arrange
        var console = Start(Image(15, 32, 0));

        // Act
        var power = Bank(console, 0xE000);
        console.Write(0x8000, 0x05);
        int[] whole = [Bank(console, 0x8000), Bank(console, 0xC000)];
        console.Write(0x8001, 0x09);
        int[] unrom = [Bank(console, 0x8000), Bank(console, 0xC000)];
        console.Write(0x8002, 0x83);
        int[] single = [Bank(console, 0x8000), Bank(console, 0xA000), Bank(console, 0xE000)];
        console.Write(0x8003, 0x46);
        int[] mirrored = [Bank(console, 0x8000), Bank(console, 0xC000)];
        var pages = Pages(console);

        // Assert
        Assert.That(power, Is.EqualTo(3));
        Assert.That(whole, Is.EqualTo(new[] { 8, 10 }));
        Assert.That(unrom, Is.EqualTo(new[] { 18, 30 }));
        Assert.That(single, Is.EqualTo(new[] { 7, 7, 7 }));
        Assert.That(mirrored, Is.EqualTo(new[] { 12, 12 }));
        Assert.That(pages, Is.EqualTo(new[] { 2, 2, 4, 4 }));
    }

    [Test]
    public void mapper225_should_decode_banks_from_the_address_and_keep_nibble_registers()
    {
        // Arrange
        var console = Start(Image(225, 128, 64));

        // Act
        console.Write(0xF0C5, 0);
        var sixteen = new[] { Bank(console, 0x8000), Bank(console, 0xC000) };
        var pattern = Video(console, 0);
        console.Write(0x8080, 0);
        var thirtyTwo = new[] { Bank(console, 0x8000), Bank(console, 0xC000) };
        console.Write(0x5802, 0xF7);
        var nibble = console.Read(0x5806);

        // Assert
        Assert.That(sixteen, Is.EqualTo(new[] { 2 * 0x43, 2 * 0x43 }));
        Assert.That(pattern, Is.EqualTo((0x45 * 8) & 0xFF));
        Assert.That(thirtyTwo, Is.EqualTo(new[] { 4, 6 }));
        Assert.That(nibble, Is.EqualTo(7));
    }

    [Test]
    public void mapper066_should_switch_program_and_pattern_banks_together()
    {
        // Arrange
        var console = Start(Image(66, 8, 4));

        // Act
        console.Write(0x8000, 0x32);

        // Assert
        Assert.That(Bank(console, 0x8000), Is.EqualTo(12));
        Assert.That(Video(console, 0x1C00), Is.EqualTo(23));
    }

    [Test]
    public void mapper243_should_select_registers_through_the_expansion_port()
    {
        // Arrange
        var console = Start(Image(243, 8, 16));

        // Act
        console.Write(0x4100, 5);
        console.Write(0x4101, 1);
        console.Write(0x4100, 6);
        console.Write(0x4101, 2);
        console.Write(0x4100, 4);
        console.Write(0x4101, 1);
        console.Write(0x4100, 7);
        console.Write(0x4101, 4);
        var pages = Pages(console);

        // Assert
        Assert.That(Bank(console, 0x8000), Is.EqualTo(4));
        Assert.That(Video(console, 0), Is.EqualTo(10 * 8));
        Assert.That(pages, Is.EqualTo(new[] { 3, 4, 3, 4 }));
    }

    [Test]
    public void mapper113_should_switch_banks_and_mirroring_at_4100()
    {
        // Arrange
        var console = Start(Image(113, 8, 16, vertical: true));

        // Act
        console.Write(0x4100, 0x52);
        var program = Bank(console, 0x8000);
        var pattern = Video(console, 0);
        var horizontal = Pages(console);
        console.Write(0x5100, 0x80);
        var reset = Bank(console, 0x8000);
        var vertical = Pages(console);

        // Assert
        Assert.That(program, Is.EqualTo(8));
        Assert.That(pattern, Is.EqualTo(80));
        Assert.That(horizontal, Is.EqualTo(new[] { 2, 2, 4, 4 }));
        Assert.That(reset, Is.Zero);
        Assert.That(vertical, Is.EqualTo(new[] { 3, 4, 3, 4 }));
    }

    [Test]
    public void mapper212_should_start_in_the_last_32k_bank_and_decode_the_address()
    {
        // Arrange
        var console = Start(Image(212, 8, 8));

        // Act
        var power = Bank(console, 0x8000);
        console.Write(0x800D, 0);
        var sixteen = new[] { Bank(console, 0x8000), Bank(console, 0xC000) };
        var pages = Pages(console);

        // Assert
        Assert.That(power, Is.EqualTo(12));
        Assert.That(sixteen, Is.EqualTo(new[] { 10, 10 }));
        Assert.That(Video(console, 0), Is.EqualTo(40));
        Assert.That(pages, Is.EqualTo(new[] { 2, 2, 4, 4 }));
    }

    [Test]
    public void mapper203_should_mirror_one_16k_bank_and_select_pattern_bank()
    {
        // Arrange
        var console = Start(Image(203, 8, 4));

        // Act
        console.Write(0x8000, 0x0E);

        // Assert
        Assert.That(new[] { Bank(console, 0x8000), Bank(console, 0xC000) }, Is.EqualTo(new[] { 6, 6 }));
        Assert.That(Video(console, 0), Is.EqualTo(16));
    }

    [Test]
    public void mapper070_should_switch_the_lower_16k_and_keep_the_last_bank_fixed()
    {
        // Arrange
        var console = Start(Image(70, 8, 16));

        // Act
        console.Write(0x8000, 0x35);

        // Assert
        Assert.That(Bank(console, 0x8000), Is.EqualTo(6));
        Assert.That(Bank(console, 0xC000), Is.EqualTo(14));
        Assert.That(Video(console, 0), Is.EqualTo(40));
    }

    [Test]
    public void mapper227_should_decode_lower_and_upper_banks_from_the_address()
    {
        // Arrange
        var console = Start(Image(227, 32, 0));

        // Act
        console.Write(0x8000 | (5 << 2) | 0x200, 0);
        var last = new[] { Bank(console, 0x8000), Bank(console, 0xC000) };
        console.Write(0x8000 | (5 << 2) | 0x80 | 1 | 2, 0);
        var pair = new[] { Bank(console, 0x8000), Bank(console, 0xC000) };
        var pages = Pages(console);

        // Assert
        Assert.That(last, Is.EqualTo(new[] { 10, 14 }));
        Assert.That(pair, Is.EqualTo(new[] { 8, 10 }));
        Assert.That(pages, Is.EqualTo(new[] { 2, 2, 4, 4 }));
    }

    [Test]
    public void mapper058_should_decode_program_mode_and_pattern_bank_from_the_address()
    {
        // Arrange
        var console = Start(Image(58, 8, 8));

        // Act
        console.Write(0x8000 | 0x40 | (3 << 3) | 5, 0);

        // Assert
        Assert.That(new[] { Bank(console, 0x8000), Bank(console, 0xC000) }, Is.EqualTo(new[] { 10, 10 }));
        Assert.That(Video(console, 0), Is.EqualTo(24));
    }

    private void Inner(DendyConsole console, int register, byte value)
    {
        console.Write(0x8000, (byte)register);
        console.Write(0x8001, value);
    }

    [Test]
    public void mapper045_should_apply_four_outer_registers_until_locked()
    {
        // Arrange
        var console = Start(Image(45, 64, 128));
        Inner(console, 6, 0x23);
        Inner(console, 2, 0x35);

        // Act
        console.Write(0x6000, 0x10);
        console.Write(0x6000, 0x40);
        console.Write(0x6000, 0x2F);
        console.Write(0x6000, 0x78);
        console.Write(0x6000, 0x55);

        // Assert
        Assert.That(Bank(console, 0x8000), Is.EqualTo(0x43));
        Assert.That(Bank(console, 0xE000), Is.EqualTo(0x47));
        Assert.That(Video(console, 0x1000), Is.EqualTo(0x35));
        Assert.That(console.ProgramRam[0], Is.EqualTo(0x55));
    }

    [Test]
    public void mapper052_should_lock_after_an_outer_write_with_the_lock_bit()
    {
        // Arrange
        var console = Start(Image(52, 64, 128));
        Inner(console, 6, 0x1D);

        // Act
        console.Write(0x6000, 0x8B);
        console.Write(0x6000, 0x99);

        // Assert
        Assert.That(Bank(console, 0x8000), Is.EqualTo(0x3D));
        Assert.That(console.ProgramRam[0], Is.EqualTo(0x99));
    }

    [Test]
    public void mapper205_should_select_one_of_four_blocks()
    {
        // Arrange
        var console = Start(Image(205, 32, 64));
        Inner(console, 6, 0x1D);

        // Act
        console.Write(0x6000, 2);

        // Assert
        Assert.That(Bank(console, 0x8000), Is.EqualTo(0x2D));
        Assert.That(Bank(console, 0xE000), Is.EqualTo(0x2F));
    }

    [Test]
    public void mapper044_should_select_the_block_through_the_ram_control_register()
    {
        // Arrange
        var console = Start(Image(44, 64, 128));
        Inner(console, 6, 0x13);

        // Act
        console.Write(0xA001, 0x82);

        // Assert
        Assert.That(Bank(console, 0x8000), Is.EqualTo(0x23));
        Assert.That(Bank(console, 0xE000), Is.EqualTo(0x2F));
    }

    [Test]
    public void nanjing_should_combine_two_program_registers_and_answer_protection_reads()
    {
        // Arrange
        var console = Start(Image(163, 64, 0));

        // Act
        console.Write(0x5000, 0x03);
        console.Write(0x5200, 0x01);
        var status = console.Read(0x5100);
        console.Write(0x5101, 1);
        console.Write(0x5101, 0);
        var toggled = console.Read(0x5500);

        // Assert
        Assert.That(Bank(console, 0x8000), Is.EqualTo(0x13 * 4));
        Assert.That(status, Is.EqualTo(0x03 | 0xFE));
        Assert.That(toggled, Is.Zero);
    }

    [Test]
    public void fk23c_should_apply_outer_program_base_and_32k_mode()
    {
        // Arrange
        var console = Start(Image(176, 128, 128));
        Inner(console, 6, 0x05);

        // Act
        console.Write(0x5011, 0x28);
        var inner = Bank(console, 0x8000);
        console.Write(0x5010, 0x04);
        var whole = new[] { Bank(console, 0x8000), Bank(console, 0xE000) };

        // Assert
        Assert.That(inner, Is.EqualTo(0x45));
        Assert.That(whole, Is.EqualTo(new[] { 0x50, 0x53 }));
    }

    [Test]
    public void sachen8259a_should_shift_two_kilobyte_pattern_banks()
    {
        // Arrange
        var console = Start(Image(141, 8, 16));

        // Act
        console.Write(0x4100, 5);
        console.Write(0x4101, 2);
        console.Write(0x4100, 1);
        console.Write(0x4101, 3);

        // Assert
        Assert.That(Bank(console, 0x8000), Is.EqualTo(8));
        Assert.That(Video(console, 0x0800), Is.EqualTo(((3 << 1) | 1) * 2));
    }
}
