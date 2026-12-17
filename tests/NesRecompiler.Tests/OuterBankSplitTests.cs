using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class OuterBankSplitTests : BoardFixture
{
    [Test]
    public void mapper_45_should_split_locked_register_sequences_with_mixed_program_sizes()
    {
        // Arrange
        var image = Image(45, 16, 32);
        var menu = 16 + 8192;
        image[16 + 128 * 1024 - 4] = 0x45;
        image[16 + 128 * 1024 - 3] = 0xF0;
        Configure(image, menu, [0, 16, 14, 0xB0], [0x4C, 0, 0x80]);
        Configure(image, menu + 64, [0x80, 16, 10, 0xFC], [0xA9, 1, 0x8D, 0, 0xA0, 0x4C, 3, 0x80]);
        Configure(image, menu + 96, [0, 0, 14, 0xF0], [0xA9, 0x40, 0x8D, 1, 0xA0, 0xEA, 0x6C, 0xFC, 0xFF]);
        Configure(image, menu + 128, [0x88, 20, 10, 0xFE], [0xA2, 0xFF, 0x4C, 0x12, 0xC0]);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 0, 4, 0 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x8003, 0xF045, 0xC012 }));
        Assert.That(games.Select(game => game.ProgramRom.Length / 1024), Is.EqualTo(new[] { 32, 128, 16 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 16, 0, 20 }));
        Assert.That(games.Select(game => game.CharacterRom.Length / 1024), Is.EqualTo(new[] { 8, 128, 8 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 128, 0, 136 }));
        Assert.That(games[0].VerticalMirroring, Is.False);
    }

    [Test]
    public void mapper_45_should_mirror_an_eight_kibibyte_slot_and_honor_the_indirect_irq_entry()
    {
        // Arrange
        var image = Image(45, 8, 16);
        image[16 + 128 * 1024 - 2] = 0x78;
        image[16 + 128 * 1024 - 1] = 0xEA;
        Configure(image, 64, [8, 15, 10, 0xFF], [0x6C, 0xFE, 0xFF]);
        Configure(image, 96, [0, 0, 10, 0xFE], [0x4C, 0x88, 0xD0]);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(2));
        Assert.That(games[0].ResetVector, Is.EqualTo(0xEA78));
        Assert.That(games[0].ProgramRom.Length, Is.EqualTo(16384));
        Assert.That(games[0].ProgramRom.Span[0], Is.EqualTo(15));
        Assert.That(games[0].ProgramRom.Span[8192], Is.EqualTo(15));
    }

    [Test]
    public void fk23c_should_read_the_pointer_order_and_entry_points_from_five_byte_records()
    {
        // Arrange
        var image = Image(176, 32, 64, 1);
        byte[] list = [0x8D, 0xF2, 0x5F, 0x6C, 0x35, 0, 0x10, 0xE3, 0x1A, 0xE3, 0x15, 0xE3,
            0x12, 0x18, 0, 0xAB, 0xFF, 0x12, 0, 0x20, 0x12, 0xE0, 0x12, 8, 0x10, 0x40, 0xF0];
        list.CopyTo(image, 16 + 0x2304);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xFFAB, 0xF040, 0xE012 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 48, 16, 0 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 0, 128, 0 }));
        Assert.That(games.All(game => game.UsesMmc3 && game.ProgramRom.Length == 131072), Is.True);
    }

    [Test]
    public void fk23c_should_ignore_a_reset_stub_outside_the_launch_group_and_resolve_different_bank_modes()
    {
        // Arrange
        var image = Image(176, 32, 64);
        var menu = 16 + 0x8100;
        Configure(image, menu, [0x11, 0, 0x10], [0x4C, 0xAD, 0xFE]);
        Configure(image, menu + 32, [0x54, 16, 4], [0xA9, 0, 0x8D, 0, 0xA0, 0x4C, 0x87, 0x80]);
        Configure(image, menu + 64, [0x53, 18, 7], [0xA9, 1, 0x8D, 0, 0xA0, 0x4C, 0x10, 0xC4]);
        Configure(image, 16 + 0x7FF80, [0x01, 0x10, 0], [0x4C, 0, 0xE0]);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 4, 0, 0 }));
        Assert.That(games.Select(game => game.ProgramRom.Length / 1024), Is.EqualTo(new[] { 256, 32, 16 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 0, 32, 36 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 128, 32, 56 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { true, true, false }));
    }

    [Test]
    public void mapper_52_should_apply_each_locked_selector_and_its_ram_jump_target()
    {
        // Arrange
        var image = Image(52, 32, 64);
        image[16 + 128 * 1024 - 4] = 0x56;
        image[16 + 128 * 1024 - 3] = 0xEF;
        image[16 + 512 * 1024 - 4] = 0x78;
        image[16 + 512 * 1024 - 3] = 0xFA;
        byte[] routine = [0xA2, 0xC8, 0x4C, 0x0F, 3, 0xA2, 0xD9, 0x4C, 0x29, 3, 0xA2, 0xA2,
            0xA9, 0x80, 0x8D, 1, 0xA0, 0x8E, 0, 0x60, 0xA9, 0, 0x8D, 1, 0xA0,
            0xAD, 0xFC, 0xFF, 0x85, 0xC0, 0xAD, 0xFD, 0xFF, 0x85, 0xC1, 0x6C, 0xC0, 0,
            0xA9, 0x80, 0x8D, 1, 0xA0, 0x8E, 0, 0x60, 0xA9, 0, 0x8D, 1, 0xA0, 0x4C, 0x30, 0xFF];
        routine.CopyTo(image, 16 + 0x3C00);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xEF56, 0xFF30, 0xFA78 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 0, 16, 32 }));
        Assert.That(games.Select(game => game.ProgramRom.Length / 1024), Is.EqualTo(new[] { 128, 128, 256 }));
        Assert.That(games.Select(game => game.CharacterRom.Length / 1024), Is.EqualTo(new[] { 128, 128, 256 }));
    }

    [Test]
    public void mapper_52_should_read_immediate_selectors_and_map_the_shared_high_chr_line()
    {
        // Arrange
        var image = Image(52, 64, 128);
        image[16 + 1048576 + 256 * 1024] = 17;
        image[16 + 1048576 + 512 * 1024] = 26;
        image[16 + 128 * 1024 - 4] = 0x82;
        image[16 + 128 * 1024 - 3] = 0xEF;
        byte[] routine = [0xA9, 0xEA, 0x8D, 0, 0x68, 0x4C, 0x51, 0xC0, 0xA9, 0xCC, 0x8D, 1, 0x68, 0x4C, 0x53, 0xC0,
            0xA9, 0xC8, 0x8D, 2, 0x68, 0x6C, 0xFC, 0xFF];
        routine.CopyTo(image, 16 + 256);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xC051, 0xC053, 0xEF82 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 32, 64, 0 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 17, 26, 0 }));
    }

    [Test]
    public void mapper_52_should_respect_ram_write_protection_when_latching_an_outer_bank()
    {
        // Arrange
        var console = Start(52, 64, 128);
        console.Write(0xA001, 0xC0);

        // Act
        console.Write(0x6800, 0xEA);
        var protectedBank = Bank(console, 0x8000);
        console.Write(0xA001, 0x80);
        console.Write(0x6800, 0xCC);

        // Assert
        Assert.That(protectedBank, Is.Zero);
        Assert.That(Bank(console, 0x8000), Is.EqualTo(64));
    }

    [Test]
    public void mapper_52_should_resolve_a_ram_selector_table_with_one_direct_entry()
    {
        // Arrange
        var image = Image(52, 32, 64);
        for (var group = 0; group < 4; group++)
        {
            image[16 + (group + 1) * 131072 - 4] = (byte)group;
            image[16 + (group + 1) * 131072 - 3] = 0xF3;
        }
        byte[] copy = [0xA0, 0, 0xB9, 0x10, 0xD1, 0x99, 0, 4, 0xC8, 0xC0, 0x1F, 0xD0, 0xF5,
            0xA9, 0x80, 0x8D, 1, 0xA0, 0xA5, 0x12, 0xC9, 1, 0xF0, 0x19, 0xA5, 0x12, 0xA8, 0xB9, 0x18, 0xD1,
            0x8D, 1, 4, 0x4C, 0, 4];
        copy.CopyTo(image, 16 + 0x1110 - copy.Length);
        byte[] table = [0xA9, 0, 0x8D, 0, 0x68, 0x6C, 0xFC, 0xFF, 0xC8, 0xD9, 0xFB, 0xEA,
            0xA0, 0, 0xB9, 0x2C, 0xD1, 0x99, 0, 4, 0xC8, 0xC0, 0x2F, 0xD0, 0xF5, 0x4C, 0, 4,
            0xA9, 0xD9, 0x8D, 0, 0x68, 0x4C, 0x88, 0xFA];
        table.CopyTo(image, 16 + 0x1110);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xF300, 0xFA88, 0xF303, 0xF302 }));
    }

    [Test]
    public void mapper_52_should_follow_a_longer_selection_list_with_mirrored_registers()
    {
        // Arrange
        var image = Image(52, 32, 64);
        for (var group = 0; group < 4; group++)
        {
            image[16 + (group + 1) * 131072 - 4] = (byte)group;
            image[16 + (group + 1) * 131072 - 3] = 0xF0;
        }
        byte[] routine = [0xA2, 0xD9, 0x4C, 0x2E, 3, 0xA2, 0xC8, 0x4C, 0x14, 3, 0xA2, 0xEA, 0x4C, 0x14, 3, 0xA2, 0xFB,
            0xA9, 0x80, 0x8D, 0x17, 0xA1, 0x8E, 0x20, 0x62, 0xA9, 0, 0x8D, 0x13, 0xA1,
            0xAD, 0xFC, 0xFF, 0x85, 0xC0, 0xAD, 0xFD, 0xFF, 0x85, 0xC1, 0x6C, 0xC0, 0,
            0xA9, 0x80, 0x8D, 1, 0xA2, 0x8E, 0x90, 0x68, 0xA9, 0, 0x8D, 0x61, 0xA6, 0x4C, 0x20, 0xFA];
        routine.CopyTo(image, 128);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xFA20, 0xF000, 0xF002, 0xF003 }));
    }

    [Test]
    public void mapper_52_should_keep_the_last_selection_when_every_choice_jumps_to_a_handler()
    {
        // Arrange
        var image = Image(52, 32, 64);
        for (var group = 0; group < 4; group++)
        {
            image[16 + (group + 1) * 131072 - 4] = (byte)group;
            image[16 + (group + 1) * 131072 - 3] = 0xF0;
        }
        byte[] routine = [0xA2, 0xC8, 0x4C, 0x26, 3, 0xA2, 0xD9, 0x4C, 0x40, 3, 0xA2, 0xFB, 0x4C, 0x26, 3,
            0xA9, 0x80, 0x8D, 0x17, 0xA1, 0x8E, 0x20, 0x62, 0xA9, 0, 0x8D, 0x13, 0xA1,
            0xAD, 0xFC, 0xFF, 0x85, 0xDD, 0xAD, 0xFD, 0xFF, 0x85, 0xDE, 0x6C, 0xDD, 0,
            0xA9, 0x80, 0x8D, 1, 0xA2, 0x8E, 0x90, 0x68, 0xA9, 0, 0x8D, 0x61, 0xA6, 0x4C, 0x90, 0xF9];
        routine.CopyTo(image, 16 + 0x8B2);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xF000, 0xF990, 0xF003 }));
    }

    [Test]
    public void mapper_45_should_follow_eight_byte_banked_records_with_big_endian_jump_targets()
    {
        // Arrange
        var image = Image(45, 16, 32);
        image[16 + 262144 - 4] = 0x84;
        image[16 + 262144 - 3] = 0xFF;
        byte[] load = [0xA5, 0x0E, 0x0A, 0x0A, 0x0A, 0xAA, 0xA0, 0, 0xBD, 0x20, 0xD3, 0x99, 0x16, 0,
            0xE8, 0xC8, 0xC0, 8, 0xD0, 0xF4, 0x4C, 0, 6, 0xA2, 0, 0xB5, 0x16, 0x8D, 0, 0xA0,
            0xA0, 0x64, 0xA2, 1, 0xB5, 0x16, 0x8D, 0, 0x60, 0xE8, 0xE0, 5, 0xD0, 0xF6];
        load.CopyTo(image, 16 + 0x1010);
        new byte[] { 1, 0, 0, 14, 0xF0, 0xE5, 0x77, 0, 0, 0x80, 16, 14, 0xF0, 0xFF, 0xFC, 1 }
            .CopyTo(image, 16 + 0x1320);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xE577, 0xFF84 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { false, true }));
    }

    [Test]
    public void mapper_45_should_resolve_the_table_base_before_reading_ten_byte_launch_records()
    {
        // Arrange
        var image = Image(45, 16, 32);
        image[16 + 131072 - 4] = 0x44;
        image[16 + 131072 - 3] = 0xFF;
        byte[] load = [0xA2, 10, 0x20, 0x30, 0xC4, 0xAD, 0x80, 2, 0x18, 0x69, 0x10, 0x85, 2,
            0xAD, 0x81, 2, 0x69, 0xCD, 0x85, 3, 0xA0, 0, 0xB1, 2, 0x99, 0x40, 0, 0xB9, 0x55, 0xCA,
            0x99, 0x50, 0, 0xC8, 0xC0, 10, 0xD0, 0xF0, 0x4C, 0, 6, 0xA2, 0, 0xB5, 0x40, 0x8D, 0, 0xA0,
            0xE8, 0xB5, 0x40, 0x8D, 0, 0x60, 0xE8, 0xE0, 5, 0xD0, 0xF6];
        load.CopyTo(image, 16 + 0x1010);
        new byte[] { 0, 0, 0, 14, 0xF0, 0, 0, 0, 0, 0, 1, 0x80, 16, 14, 0xF0, 0xF0, 0x22, 0, 0, 0 }
            .CopyTo(image, 16 + 0xD10);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xFF44, 0xF022 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { true, false }));
    }

    [Test]
    public void fk23c_should_leave_a_battery_backed_single_game_alone()
    {
        // Arrange
        var image = Image(176, 16, 32, 2);
        image[6] |= 2;

        // Act
        var games = new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(games, Is.Empty);
    }

    [Test]
    public void fk23c_should_prefer_the_indexed_menu_over_embedded_launch_stubs_and_apply_the_sixth_byte()
    {
        // Arrange
        var image = Image(176, 32, 64, 1);
        Configure(image, 144, [0x12, 0, 0], [0x4C, 0, 0xC0]);
        Configure(image, 176, [0x12, 8, 0x10], [0x4C, 0, 0xC0]);
        Configure(image, 208, [0x12, 16, 0x20], [0x4C, 0, 0xC0]);
        byte[] list = [0x8D, 0xF2, 0x5F, 0xAD, 0x21, 3, 0x8D, 0, 0xA0, 0x6C, 0x35, 0, 0x10, 0xE3, 0x16, 0xE3,
            0x12, 0x10, 0x20, 0x25, 0xF7, 0, 0x44, 2, 4, 0x53, 0x80, 1];
        list.CopyTo(image, 16 + 0x62300);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 4, 0 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xF725, 0x8053 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { true, false }));
    }

    [Test]
    public void fk23c_should_resolve_indirect_menu_entries_in_the_selected_final_bank()
    {
        // Arrange
        var image = Image(176, 16, 32);
        image[16 + 131072 - 12] = 0x83;
        image[16 + 131072 - 11] = 0xE7;
        Configure(image, 128, [0x12, 0, 0], [0x6C, 0xF4, 0xFF]);
        Configure(image, 160, [0x12, 8, 16], [0x4C, 0, 0xC0]);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xE783, 0xC000 }));
    }

    [Test]
    public void mapper_45_should_keep_outer_aliases_and_unlocked_groups_in_an_indexed_table()
    {
        // Arrange
        var image = Image(45, 32, 64);
        byte[] load = [0xA5, 4, 0x0A, 0x0A, 0x0A, 0xAA, 0xA0, 0, 0xBD, 0x80, 0xDA, 0x99, 0x10, 0,
            0xE8, 0xC8, 0xC0, 8, 0xD0, 0xF4, 0x4C, 0, 6, 0xB5, 0x10, 0x8D, 0, 0x60, 0xE8, 0xE0, 5, 0xD0, 0xF6];
        load.CopyTo(image, 16 + 0x1010);
        new byte[] { 0xC0, 0, 0x50, 14, 0xB0, 0xF1, 0x20, 0, 1, 0x80, 0, 14, 0xF0, 0xF4, 0x21, 0 }
            .CopyTo(image, 16 + 0x1A80);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 16, 0 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xF120, 0xF421 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { true, false }));
    }

    [Test]
    public void mapper_45_should_reproduce_noncontiguous_character_banks_with_forced_address_lines()
    {
        // Arrange
        var image = Image(45, 16, 32);
        Configure(image, 64, [0x40, 0, 15, 0xF0], [0x4C, 0x21, 0xC0]);
        Configure(image, 96, [0x80, 16, 14, 0xF0], [0x4C, 0x22, 0xC0]);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(2));
        Assert.That(games[0].CharacterRom.Length, Is.EqualTo(262144));
        Assert.That(games[0].CharacterRom.Span[0], Is.EqualTo(64));
        Assert.That(games[0].CharacterRom.Span[65536], Is.EqualTo(64));
        Assert.That(games[0].CharacterRom.Span[131072], Is.EqualTo(192));
        Assert.That(games[0].CharacterRom.Span[196608], Is.EqualTo(192));
    }

    [Test]
    public void mapper_52_should_exclude_padding_after_the_last_locked_selection()
    {
        // Arrange
        var image = Image(52, 32, 64);
        image[16 + 131072 - 4] = 0x12;
        image[16 + 131072 - 3] = 0xF3;
        image[16 + 524288 - 4] = 0x14;
        image[16 + 524288 - 3] = 0xF3;
        byte[] table = [0xB9, 0x18, 0xD1, 0x8D, 1, 4, 0x4C, 0, 4, 0xA9, 0, 0x8D, 0, 0x68, 0x6C, 0xFC, 0xFF,
            0xC8, 0xD9, 0x0F, 0xA0, 0, 0xB9, 0x2B, 0xD1, 0x99, 0, 4, 0xC8, 0xC0, 0x2F, 0xD0, 0xF5, 0x4C, 0, 4,
            0xA9, 0xD9, 0x8D, 0, 0x68, 0x4C, 0x99, 0xF8];
        table.CopyTo(image, 16 + 0x1107);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xF312, 0xF899 }));
    }

    [Test]
    public void mapper_45_should_follow_eight_byte_rows_copied_to_an_absolute_ram_buffer()
    {
        // Arrange
        var image = Image(45, 16, 32);
        image[16 + 128 * 1024 - 4] = 0x64;
        image[16 + 128 * 1024 - 3] = 0xF4;
        byte[] setup = [0xA5, 4, 0x0A, 0x0A, 0x0A, 0xAA, 0xA0, 0, 0xBD, 0, 0xBD, 0x99, 0x80, 7,
            0xE8, 0xC8, 0xC0, 8, 0xD0, 0xF4, 0x4C, 0, 7, 0xA2, 0, 0xBD, 0x80, 7, 0x8D, 0, 0xA0,
            0xA0, 0x64, 0xA2, 1, 0xBD, 0x80, 7, 0x8D, 0, 0x60, 0xE8, 0xE0, 5, 0xD0, 0xF5];
        setup.CopyTo(image, 16 + 0x3C80);
        byte[] rows = [1, 0x80, 16, 14, 0xF0, 0xEA, 0x42, 0, 0, 0, 0, 14, 0xF0, 0xFF, 0xFC, 1];
        rows.CopyTo(image, 16 + 0x3D00);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xEA42, 0xF464 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 16, 0 }));
    }

    [Test]
    public void fk23c_should_use_the_matching_copied_launcher_when_it_overrides_an_indexed_entry()
    {
        // Arrange
        var image = Image(176, 32, 64, 1);
        byte[] table = [0x8D, 0xF2, 0x5F, 0x6C, 0x35, 0, 0x10, 0xE3, 0x15, 0xE3,
            0x12, 0, 0, 0xAB, 0xFF, 0x12, 8, 0x10, 0, 0xE0];
        table.CopyTo(image, 16 + 0x2306);
        byte[] copy = [0xA2, 0, 0xBD, 0x91, 0xE2, 0x9D, 0, 2, 0xE8, 0xE0, 0x20, 0xD0, 0xF5,
            0x4C, 0, 2, 0x60, 0xA9, 0x44, 0x8D, 0xF3, 0x5F];
        copy.CopyTo(image, 16 + 0x2280);
        Configure(image, 16 + 0x2296, [0x12, 8, 0x10], [0x4C, 0x42, 0xEA]);
        Configure(image, 16 + 0x22C0, [0x12, 0, 0], [0x4C, 0x80, 0xFB]);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xFFAB, 0xEA42 }));
    }

    [Test]
    public void fk23c_should_keep_the_frame_irq_inhibit_write_before_jumping_to_a_copied_launcher()
    {
        // Arrange
        var image = Image(176, 32, 64, 1);
        byte[] table = [0x8D, 0xF2, 0x5F, 0x6C, 0x35, 0, 0x10, 0xE3, 0x15, 0xE3,
            0x12, 0, 0, 0xAB, 0xFF, 0x12, 8, 0x10, 0, 0xE0];
        table.CopyTo(image, 16 + 0x2306);
        byte[] copy = [0xA2, 0, 0xBD, 0x91, 0xE2, 0x9D, 0, 2, 0xE8, 0xE0, 0x20, 0xD0, 0xF5,
            0x4C, 0, 2, 0x60, 0xA9, 0x44, 0x8D, 0xF3, 0x5F];
        copy.CopyTo(image, 16 + 0x2280);
        Configure(image, 16 + 0x2296, [0x12, 8, 0x10], [0x4C, 0x42, 0xEA]);
        byte[] caller = [0x78, 0xD8, 0xA9, 0x40, 0x8D, 0x17, 0x40, 0xA2, 0, 0x4C, 0x80, 0xE2];
        caller.CopyTo(image, 16 + 0x23C0);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games[0].Trainer.IsEmpty, Is.True);
        Assert.That(games[1].Trainer.Span[..8].ToArray(),
            Is.EqualTo(new byte[] { 0xA9, 0x40, 0x8D, 0x17, 0x40, 0x4C, 0x42, 0xEA }));
    }

    [Test]
    public void fk23c_should_preserve_stack_argument_for_a_dedicated_launch_path()
    {
        // Arrange
        var image = Image(176, 32, 64, 1);
        byte[] table = [0x8D, 0xF2, 0x5F, 0x6C, 0x35, 0, 0x10, 0xE3, 0x15, 0xE3,
            0x12, 0, 0, 0xAB, 0xFF, 0x12, 8, 0x10, 0, 0xEA];
        table.CopyTo(image, 16 + 0x2306);
        byte[] copy = [0xA2, 0, 0xBD, 0x91, 0xE2, 0x9D, 0, 2, 0xE8, 0xE0, 0x20, 0xD0, 0xF5,
            0x4C, 0, 2, 0x60, 0xA9, 0x44, 0x8D, 0xF3, 0x5F];
        copy.CopyTo(image, 16 + 0x2280);
        Configure(image, 16 + 0x2296, [0x12, 8, 0x10], [0x4C, 0, 0xEA]);
        byte[] argument = [0xA9, 3, 0x48, 0xA9, 0x0E, 0x8D, 0x20, 7, 0x20, 0xF0, 0xE3, 0x4C, 0x80, 0xE2];
        argument.CopyTo(image, 16 + 0x23C0);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games[0].Trainer.IsEmpty, Is.True);
        Assert.That(games[1].ResetVector, Is.EqualTo(0x7000));
        Assert.That(games[1].Trainer.Span[..6].ToArray(), Is.EqualTo(new byte[] { 0xA9, 3, 0x48, 0x4C, 0, 0xEA }));
    }

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

    private void Configure(byte[] image, int offset, byte[] registers, byte[] jump)
    {
        for (var index = 0; index < registers.Length; index++)
        {
            byte[] store = [0xA9, registers[index], 0x8D, 0, 0x60];
            if (registers.Length == 3)
            {
                store[3] = (byte)(0xF0 + index);
                store[4] = 0x5F;
            }
            store.CopyTo(image, offset + index * 5);
        }
        jump.CopyTo(image, offset + registers.Length * 5);
    }
}
