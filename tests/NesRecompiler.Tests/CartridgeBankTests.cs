using NesRecompiler.Discovery;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class CartridgeBankTests
{
    private byte[] Image(byte mapper, byte programBanks, byte characterBanks = 0)
    {
        var image = new byte[16 + programBanks * 16384 + characterBanks * 8192];
        "NES\x1A"u8.CopyTo(image);
        image[4] = programBanks;
        image[5] = characterBanks;
        image[6] = (byte)(mapper << 4);
        Array.Fill(image, (byte)2, 16, programBanks * 16384);
        for (var page = 0; page < characterBanks * 2; page++)
        {
            image[16 + programBanks * 16384 + page * 4096] = (byte)page;
        }
        return image;
    }

    private DendyConsole Start(byte[] image) => DendyConsole.PowerOn(NromCartridge.FromINes(image));

    private void Serial(DendyConsole console, ushort address, int value, int bits = 5)
    {
        for (var bit = 0; bit < bits; bit++)
        {
            console.Read(0);
            console.Write(address, (byte)((value >> bit) & 1));
        }
    }

    private void SetAddress(DendyConsole console, int address)
    {
        console.Write(0x2006, (byte)(address >> 8));
        console.Write(0x2006, (byte)address);
    }

    private byte Video(DendyConsole console, int address)
    {
        SetAddress(console, address);
        console.Read(0x2007);
        return console.Read(0x2007);
    }

    [Test]
    public void dendy_should_report_unused_io_writes_and_leave_the_value_on_the_bus()
    {
        // Arrange
        var console = Start(Image(0, 2, 1));
        var warnings = new List<BusAccess>();
        console.UnmappedWrite = warnings.Add;
        for (ushort address = 0x4018; address <= 0x401F; address++)
        {
            var cycle = console.Cycles;

            // Act
            console.Write(address, 3);
            var value = console.Read(address);

            // Assert
            Assert.That(value, Is.EqualTo(3));
            Assert.That(console.Cycles, Is.EqualTo(cycle + 2));
            Assert.That(warnings.Last(), Is.EqualTo(new BusAccess(cycle + 1, BusAccessKind.Write, address, 3)));
        }
        Assert.That(warnings, Has.Count.EqualTo(8));
    }

    [Test]
    public void axrom_should_report_expansion_writes_and_switch_banks_only_at_the_cartridge_register()
    {
        // Arrange
        var console = Start(Image(7, 8));
        var warnings = new List<BusAccess>();
        console.UnmappedWrite = warnings.Add;
        ushort[] addresses = [0x4020, 0x480D, 0x4FFF, 0x5000, 0x5FFF];

        // Act
        foreach (var address in addresses)
        {
            console.Write(address, 3);
        }
        var bank = console.ProgramOffset(0xA000);
        var bus = console.Read(0x480D);
        console.Write(0x8000, 3);

        // Assert
        Assert.That(warnings.Select(access => access.Address), Is.EqualTo(addresses));
        Assert.That(bank, Is.EqualTo(0x2000));
        Assert.That(bus, Is.EqualTo(3));
        Assert.That(console.ProgramOffset(0xA000), Is.EqualTo(0x1A000));
        Assert.That(console.Cycles, Is.EqualTo(14));
    }

    [Test]
    public void unconnected_cartridge_writes_should_drive_the_bus_without_changing_the_board()
    {
        // Arrange
        var boards = new[]
        {
            Start(Image(0, 2, 1)), Start(Image(1, 8)), Start(Image(2, 8)),
            Start(Image(3, 2, 4)), Start(Image(4, 8, 8))
        };
        var addresses = new ushort[] { 0x4020, 0x4025, 0x4800, 0x4FFF, 0x5008, 0x5FFF };

        foreach (var console in boards)
        {
            var bank = console.ProgramOffset(0x8000);
            var cycles = console.Cycles;

            // Act
            foreach (var address in addresses)
            {
                console.Write(address, 0xA3);
            }
            var floating = console.Read(0x4800);

            // Assert
            Assert.That(floating, Is.EqualTo(0xA3));
            Assert.That(console.Cycles, Is.EqualTo(cycles + addresses.Length + 1));
            Assert.That(console.ProgramOffset(0x8000), Is.EqualTo(bank));
            Assert.That(console.ProgramRam, Is.All.Zero);
        }
    }

    [Test]
    public void nrom_should_preserve_rom_bytes_and_timing_after_program_and_expansion_writes()
    {
        // Arrange
        var console = Start(Image(0, 1, 1));

        // Act
        console.Write(0x5008, 0x37);
        console.Write(0xA000, 0xC1);
        var bus = console.Read(0x5008);
        var data = console.Read(0xE000);

        // Assert
        Assert.That(console.Cycles, Is.EqualTo(11));
        Assert.That(bus, Is.EqualTo(0xC1));
        Assert.That(data, Is.EqualTo(2));
    }

    [Test]
    public void mmc1_should_commit_on_fifth_write_and_ignore_consecutive_data_but_accept_reset()
    {
        // Arrange
        var console = Start(Image(1, 8));

        // Act
        Serial(console, 0x8000, 3, 4);
        console.Write(0xE000, 0);
        var initial = console.ProgramOffset(0x8000);
        Serial(console, 0xE000, 0, 1);
        var selected = console.ProgramOffset(0x8000);
        Serial(console, 0x8000, 8);
        var fixedFirst = console.ProgramOffset(0x8000);
        var upper = console.ProgramOffset(0xC000);
        Serial(console, 0xE000, 1, 3);
        console.Write(0x8000, 0x80);
        Serial(console, 0xE000, 2);

        // Assert
        Assert.That(initial, Is.Zero);
        Assert.That(selected, Is.EqualTo(3 * 16384));
        Assert.That(fixedFirst, Is.Zero);
        Assert.That(upper, Is.EqualTo(3 * 16384));
        Assert.That(console.ProgramOffset(0x8000), Is.EqualTo(2 * 16384));
        Assert.That(console.ProgramOffset(0xC000), Is.EqualTo(7 * 16384));
    }

    [Test]
    public void mmc1_should_switch_character_pages_pair_program_banks_and_control_ram()
    {
        // Arrange
        var console = Start(Image(1, 4, 4));
        console.Write(0x6000, 9);

        // Act
        Serial(console, 0x8000, 0x12);
        Serial(console, 0xA000, 5);
        Serial(console, 0xC000, 2);
        Serial(console, 0xE000, 0x13);
        console.Write(0x6000, 1);
        var lower = Video(console, 0);
        var upper = Video(console, 0x1000);
        Serial(console, 0x8000, 2);
        Serial(console, 0xE000, 3);

        // Assert
        Assert.That(console.Peek(0x6000), Is.EqualTo(9));
        Assert.That(console.ProgramOffset(0x8000), Is.EqualTo(32768));
        Assert.That(lower, Is.EqualTo(5));
        Assert.That(upper, Is.EqualTo(2));
        Assert.That(Video(console, 0), Is.EqualTo(4));
        Assert.That(Video(console, 0x1000), Is.EqualTo(5));
    }

    [Test]
    public void sxrom_should_bank_outer_program_and_persistent_ram_with_character_register()
    {
        // Arrange
        var image = Image(1, 32);
        image[8] = 4;
        var console = Start(image);
        console.Write(0x6000, 42);

        // Act
        Serial(console, 0xA000, 0x1C);
        console.Write(0x6000, 91);
        var upper = console.ProgramOffset(0xC000);
        Serial(console, 0xA000, 0);

        // Assert
        Assert.That(upper, Is.EqualTo(31 * 16384));
        Assert.That(console.ProgramRam[3 * 8192], Is.EqualTo(91));
        Assert.That(console.Peek(0x6000), Is.EqualTo(42));
    }

    [Test]
    public void jy_company_should_report_physical_offsets_only_while_low_rom_is_enabled()
    {
        // Arrange
        var image = Image(90, 8);
        image[7] = 0x50;
        var console = Start(image);

        // Act
        console.Write(0xD000, 0x86);
        console.Write(0x8003, 9);
        var offset = console.ProgramOffset(0x7FFF);
        console.Write(0xD000, 6);

        // Assert
        Assert.That(offset, Is.EqualTo(10 * 8192 - 1));
        Assert.That(() => console.ProgramOffset(0x6000), Throws.TypeOf<NotSupportedException>());
    }

    [Test]
    public void fme7_should_trace_and_execute_rom_at_6000_until_switched_to_ram()
    {
        // Arrange
        var image = Image(69, 2);
        image[7] = 0x40;
        new byte[] { 0xA9, 8, 0x8D, 0, 0x80, 0xA9, 1, 0x8D, 0, 0xA0, 0x4C, 0, 0x60 }.CopyTo(image, 16 + 0x6000);
        new byte[] { 0xA9, 42, 0x85, 2, 0x4C, 4, 0x60 }.CopyTo(image, 16 + 0x2000);
        image[16 + 0x7FFC] = 0;
        image[16 + 0x7FFD] = 0xE0;
        var cartridge = NromCartridge.FromINes(image);
        var compilation = new NesPipeline().CompileGame(cartridge);
        var program = new SourceCompiler().Compile(compilation.Source);
        var map = new ExecutionMap(cartridge, compilation.Instructions);
        var console = DendyConsole.PowerOn(cartridge);

        // Act
        console.RunFrame(program);
        map.Run(program, 1, []);
        var offset = console.ProgramOffset(0x6000);
        console.Write(0xA000, 0xC0);
        console.Write(0x6000, 0x72);

        // Assert
        Assert.That(console.Peek(2), Is.EqualTo(42));
        Assert.That(offset, Is.EqualTo(0x2000));
        Assert.That(map.Visited.Any(pair => pair.Key.ProgramOffset == 0x2000 && pair.Value.Contains(0x6000)), Is.True);
        Assert.That(console.Read(0x6000), Is.EqualTo(0x72));
        Assert.That(() => console.ProgramOffset(0x6000), Throws.TypeOf<NotSupportedException>());
    }

    [Test]
    public void uxrom_should_execute_switched_code_and_keep_the_last_bank_fixed()
    {
        // Arrange
        var image = Image(2, 4);
        image[16] = 0xFF;
        new byte[] { 0xA9, 42, 0x85, 2, 0x4C, 4, 0x80 }.CopyTo(image, 16 + 16384);
        new byte[] { 0xA9, 1, 0x8D, 0, 0x80, 0x4C, 0, 0x80 }.CopyTo(image, 16 + 49152);
        image[16 + 65532] = 0;
        image[16 + 65533] = 0xC0;
        var cartridge = NromCartridge.FromINes(image);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var console = DendyConsole.PowerOn(cartridge);

        // Act
        console.RunFrame(program);

        // Assert
        Assert.That(console.Peek(2), Is.EqualTo(42));
        Assert.That(console.ProgramOffset(0xC000), Is.EqualTo(49152));
        Assert.That(cartridge.ProgramOffset(0x8000), Is.Zero);
    }

    [Test]
    public void cnrom_should_apply_rom_bus_conflicts_and_keep_program_mirrored()
    {
        // Arrange
        var console = Start(Image(3, 1, 4));

        // Act
        console.Write(0x8000, 3);

        // Assert
        Assert.That(Video(console, 0), Is.EqualTo(4));
        Assert.That(console.ProgramOffset(0xC000), Is.Zero);
    }

    [Test]
    public void color_dreams_should_fetch_the_next_instruction_and_tiles_from_the_selected_banks()
    {
        // Arrange
        var image = Image(11, 4, 8);
        Convert.FromHexString("A9718D00C0").CopyTo(image, 16);
        image[16 + 0x4000] = 0xFF;
        image[16 + 0x7FFC] = 0;
        image[16 + 0x7FFD] = 0x80;
        Convert.FromHexString("A92A85024C0980").CopyTo(image, 16 + 0x8005);
        var cartridge = NromCartridge.FromINes(image);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var console = DendyConsole.PowerOn(cartridge);

        // Act
        console.RunFrame(program);

        // Assert
        Assert.That(cartridge.HasBankedProgram, Is.True);
        Assert.That(cartridge.ResetVector, Is.EqualTo(0x8000));
        Assert.That(console.Peek(2), Is.EqualTo(42));
        Assert.That(console.ProgramOffset(0x8000), Is.EqualTo(0x8000));
        Assert.That(console.ProgramOffset(0xFFFF), Is.EqualTo(0xFFFF));
        Assert.That(Video(console, 0x1000), Is.EqualTo(15));
    }

    [Test]
    public void color_dreams_should_apply_conflicts_from_the_live_bank_and_keep_fixed_mirroring()
    {
        // Arrange
        var image = Image(11, 8, 16);
        image[6] |= 1;
        image[16] = 0xFF;
        image[16 + 0x18000] = 0xA1;
        var console = Start(image);
        SetAddress(console, 0x2000);
        console.Write(0x2007, 42);

        // Act
        console.Write(0x8000, 0xFF);
        var firstOffset = console.ProgramOffset(0x8000);
        var firstTile = Video(console, 0);
        console.Write(0x8000, 0x73);

        // Assert
        Assert.That(firstOffset, Is.EqualTo(0x18000));
        Assert.That(firstTile, Is.EqualTo(30));
        Assert.That(console.ProgramOffset(0x8000), Is.EqualTo(0x8000));
        Assert.That(Video(console, 0), Is.EqualTo(4));
        Assert.That(Video(console, 0x2800), Is.EqualTo(42));
        Assert.That(Video(console, 0x2400), Is.Zero);
    }

    [Test]
    public void color_dreams_should_keep_character_ram_and_leave_the_program_ram_window_open()
    {
        // Arrange
        var image = Image(11, 8);
        image[16 + 0x7FFF] = 0xFF;
        var console = Start(image);
        var warnings = new List<BusAccess>();
        console.UnmappedWrite = warnings.Add;
        SetAddress(console, 0x1234);
        console.Write(0x2007, 37);

        // Act
        console.Write(0xFFFF, 0xF2);
        console.Write(0x6000, 0x53);
        console.Write(0x5FFF, 0x31);
        var bus = console.Read(0x6000);

        // Assert
        Assert.That(warnings.Single().Address, Is.EqualTo(0x5FFF));
        Assert.That(bus, Is.EqualTo(0x31));
        Assert.That(console.ProgramOffset(0x8000), Is.EqualTo(0x10000));
        Assert.That(Video(console, 0x1234), Is.EqualTo(37));
    }

    [Test]
    public void color_dreams_should_reject_unsupported_bank_sizes_and_board_flags()
    {
        // Arrange
        var fourScreen = Image(11, 4, 8);
        fourScreen[6] |= 8;
        var battery = Image(11, 4, 8);
        battery[6] |= 2;
        var boards = new[] { Image(11, 1, 2), Image(11, 6, 2), Image(11, 16, 2),
            Image(11, 4, 3), Image(11, 4, 32), fourScreen, battery };

        // Act
        foreach (var image in boards)
        {
            void Load() => NromCartridge.FromINes(image);

            // Assert
            Assert.Throws<NotSupportedException>(Load);
        }
    }

    [Test]
    public void axrom_should_switch_whole_program_and_select_one_nametable()
    {
        // Arrange
        var console = Start(Image(7, 8));
        SetAddress(console, 0x2000);
        console.Write(0x2007, 7);

        // Act
        console.Write(0x8000, 0x13);
        SetAddress(console, 0x2400);
        console.Write(0x2007, 9);
        var second = Video(console, 0x2800);
        var upper = console.ProgramOffset(0xFFFF);
        console.Write(0xFFFF, 0);

        // Assert
        Assert.That(second, Is.EqualTo(9));
        Assert.That(upper, Is.EqualTo(131071));
        Assert.That(Video(console, 0x2C00), Is.EqualTo(7));
    }

    [Test]
    public void mmc3_should_route_character_ram_writes_through_inverted_banks()
    {
        // Arrange
        var console = Start(Image(4, 8));
        console.Write(0x8000, 2);
        console.Write(0x8001, 15);
        SetAddress(console, 0x1000);
        console.Write(0x2007, 0x45);

        // Act
        console.Write(0x8000, 0x83);
        console.Write(0x8001, 7);

        // Assert
        Assert.That(Video(console, 0x400), Is.EqualTo(0x45));
        Assert.That(Video(console, 0x1000), Is.Zero);
    }

    [Test]
    public void mmc3_should_filter_short_a12_pulses_and_count_cpu_driven_edges()
    {
        // Arrange
        var console = Start(Image(4, 2, 1));
        console.Write(0xC000, 1);
        console.Write(0xC001, 0);
        console.Write(0xE001, 0);

        // Act
        SetAddress(console, 0x1000);
        SetAddress(console, 0);
        SetAddress(console, 0x1000);
        var shortPulse = console.IrqAsserted;
        SetAddress(console, 0);
        console.Read(0);
        SetAddress(console, 0x1000);

        // Assert
        Assert.That(shortPulse, Is.False);
        Assert.That(console.IrqAsserted, Is.True);
    }

    [Test]
    public void mmc3_should_address_extended_program_banks_without_aliasing_the_fixed_bank()
    {
        // Arrange
        var console = Start(Image(4, 64));

        // Act
        console.Write(0x8000, 6);
        console.Write(0x8001, 0x40);

        // Assert
        Assert.That(console.ProgramOffset(0x8000), Is.EqualTo(0x80000));
        Assert.That(console.ProgramOffset(0xE000), Is.EqualTo(0xFE000));
    }

    [Test]
    public void mmc1_should_track_live_character_register_for_outer_program_pin()
    {
        // Arrange
        var console = Start(Image(1, 32));
        Serial(console, 0x8000, 0x1C);
        Serial(console, 0xC000, 16);

        // Act
        SetAddress(console, 0x1000);
        var upper = console.ProgramOffset(0x8000);
        Serial(console, 0xC000, 0);

        // Assert
        Assert.That(upper, Is.EqualTo(0x40000));
        Assert.That(console.ProgramOffset(0x8000), Is.Zero);
    }

    private byte[] Variant(int submapper)
    {
        var image = Image(4, 16, 32);
        image[7] = 8;
        image[8] = (byte)(submapper << 4);
        image[10] = 7;
        return image;
    }

    [Test]
    public void mmc6_should_mirror_and_protect_each_half_of_internal_ram()
    {
        // Arrange
        var image = Variant(1);
        image[10] = 4;
        var console = Start(image);
        console.Write(0x8000, 32);
        console.Write(0xA001, 0xF0);
        console.Write(0x7001, 42);
        console.Write(0x7201, 73);

        // Act
        console.Write(0xA001, 0x20);
        console.Write(0x7401, 88);
        var first = console.Read(0x7801);
        var disabled = console.Read(0x7E01);
        console.Write(0x8000, 0);
        console.Write(0xA001, 0xF0);
        console.Write(0x8000, 32);
        console.Write(0x7201, 9);
        console.Write(0xA001, 0x80);

        // Assert
        Assert.That(console.ProgramRam, Has.Length.EqualTo(1024));
        Assert.That(first, Is.EqualTo(42));
        Assert.That(disabled, Is.Zero);
        Assert.That(console.Read(0x7601), Is.EqualTo(73));
    }

    [Test]
    public void mmc3_fixed_mirroring_should_ignore_a000()
    {
        // Arrange
        var console = Start(Variant(2));
        SetAddress(console, 0x2000);
        console.Write(0x2007, 19);

        // Act
        console.Write(0xA000, 0);

        // Assert
        Assert.That(Video(console, 0x2400), Is.EqualTo(19));
        Assert.That(Video(console, 0x2800), Is.Zero);
    }

    [Test]
    public void nec_mmc3_should_require_a_transition_to_zero_while_sharp_repeats()
    {
        // Arrange
        var sharp = Start(Variant(0));
        var nec = Start(Variant(4));

        // Act
        foreach (var console in new[] { sharp, nec })
        {
            console.Write(0xC000, 0);
            console.Write(0xE001, 0);
            SetAddress(console, 0x1000);
        }

        // Assert
        Assert.That(sharp.IrqAsserted, Is.True);
        Assert.That(nec.IrqAsserted, Is.False);
    }

    [Test]
    public void mc_acc_should_count_the_first_and_ninth_pulses_and_restart_on_reload()
    {
        // Arrange
        var console = Start(Variant(3));
        console.Write(0xC000, 1);
        console.Write(0xC001, 0);
        console.Write(0xE001, 0);

        // Act
        for (var pulse = 0; pulse < 8; pulse++)
        {
            SetAddress(console, 0x1000);
            SetAddress(console, 0);
        }
        var before = console.IrqAsserted;
        SetAddress(console, 0x1000);
        var beforeFall = console.IrqAsserted;
        SetAddress(console, 0);
        var ninth = console.IrqAsserted;
        console.Write(0xE000, 0);
        console.Write(0xC000, 0);
        console.Write(0xC001, 0);
        console.Write(0xE001, 0);
        SetAddress(console, 0);
        SetAddress(console, 0x1000);
        SetAddress(console, 0);

        // Assert
        Assert.That(before, Is.False);
        Assert.That(beforeFall, Is.False);
        Assert.That(ninth, Is.True);
        Assert.That(console.IrqAsserted, Is.True);
    }

    [Test]
    public void t9552_should_scramble_program_and_character_lines_until_pattern_two()
    {
        // Arrange
        var console = Start(Variant(5));
        console.Write(0x8000, 6);
        console.Write(0x8001, 2);
        console.Write(0x8000, 2);
        console.Write(0x8001, 4);

        // Act
        var initialProgram = console.ProgramOffset(0x8000);
        var initialCharacter = Video(console, 0x1000);
        console.Write(0x5000, 2);

        // Assert
        Assert.That(initialProgram, Is.EqualTo(131072));
        Assert.That(initialCharacter, Is.EqualTo(2));
        Assert.That(console.ProgramOffset(0x8000), Is.EqualTo(16384));
        Assert.That(Video(console, 0x1000), Is.EqualTo(1));
    }

    [Test]
    public void uxrom_should_follow_explicit_bus_conflict_submapper()
    {
        // Arrange
        var image = Image(2, 4);
        image[7] = 8;
        image[8] = 16;
        image[11] = 7;
        var without = Start(image);
        image[8] = 32;
        var withConflict = Start(image);

        // Act
        without.Write(0x8000, 3);
        withConflict.Write(0x8000, 3);

        // Assert
        Assert.That(without.ProgramOffset(0x8000), Is.EqualTo(49152));
        Assert.That(withConflict.ProgramOffset(0x8000), Is.EqualTo(32768));
    }

    [Test]
    public void mmc3_should_resolve_reset_and_mirror_a_pair_of_program_pages()
    {
        // Arrange
        var image = Image(4, 1, 1);
        image[16 + 16380] = 0x34;
        image[16 + 16381] = 0xE2;

        // Act
        var console = Start(image);
        console.Write(0x8000, 6);
        console.Write(0x8001, 7);

        // Assert
        Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0xE234));
        Assert.That(console.ProgramOffset(0x8000), Is.EqualTo(8192));
        Assert.That(console.ProgramOffset(0xE000), Is.EqualTo(8192));
        Assert.That(console.ProgramOffset(0xC000), Is.Zero);
    }

    [Test]
    public void cartridge_ram_jump_should_follow_the_selected_bank_and_fetch_each_byte_once()
    {
        // Arrange
        var image = Image(1, 4);
        image[8] = 2;
        var console = Start(image);
        console.Write(0x7FFD, 0x4C);
        console.Write(0x7FFE, 0x00);
        console.Write(0x7FFF, 0x80);
        Serial(console, 0xA000, 8);
        Serial(console, 0xE000, 2);
        console.Write(0x7FFD, 0x4C);
        console.Write(0x7FFE, 0x03);
        console.Write(0x7FFF, 0x80);
        var cpu = new RecompiledMachine(console, new CpuState(0x7FFD, 0xFD, 0, 0, 0, 0x24));
        var reads = new List<BusAccess>();
        var visits = new List<RuleVisit>();
        cpu.BusAccessed += reads.Add;
        cpu.RuleCompleted += visits.Add;

        // Act
        cpu.StepRamRoutine();

        // Assert
        Assert.That(cpu.ProgramCounter, Is.EqualTo(0x8003));
        Assert.That(reads.Select(read => read.Address), Is.EqualTo(new[] { 0x7FFD, 0x7FFE, 0x7FFF }));
        Assert.That(reads.Select(read => read.Value), Is.EqualTo(new byte[] { 0x4C, 3, 0x80 }));
        Assert.That(cpu.Cycles, Is.EqualTo(3));
        Assert.That(visits.Single().Offset, Is.EqualTo(0x8003));
    }

    [Test]
    public void cartridge_ram_execution_should_reject_hidden_switchable_or_incomplete_bytes_before_fetch()
    {
        // Arrange
        var image = Image(1, 4);
        image[8] = 2;
        var console = Start(image);
        console.Write(0x7FFD, 0x4C);
        console.Write(0x7FFE, 0x4C);
        console.Write(0x7FFF, 0x80);
        var cpu = new RecompiledMachine(console, new CpuState(0x7FFD, 0xFD, 0, 0, 0, 0x24));
        var crossing = new RecompiledMachine(console, new CpuState(0x7FFE, 0xFD, 0, 0, 0, 0x24));
        var absent = Image(1, 2);
        absent[7] = 8;
        var unmapped = new RecompiledMachine(Start(absent), new CpuState(0x6000, 0xFD, 0, 0, 0, 0x24));

        // Act
        var partial = Assert.Throws<InvalidOperationException>(() => crossing.StepRamRoutine());
        Serial(console, 0xE000, 0x10);
        var disabled = Assert.Throws<InvalidOperationException>(() => cpu.StepRamRoutine());
        Serial(console, 0xE000, 0);
        Serial(console, 0xC000, 8);
        Serial(console, 0x8000, 0x1C);
        var unstable = Assert.Throws<InvalidOperationException>(() => cpu.StepRamRoutine());
        var missing = Assert.Throws<InvalidOperationException>(() => unmapped.StepRamRoutine());

        // Assert
        Assert.That(partial!.Message, Does.Contain("$7FFE"));
        Assert.That(disabled!.Message, Does.Contain("$7FFD"));
        Assert.That(unstable!.Message, Does.Contain("$7FFD"));
        Assert.That(missing!.Message, Does.Contain("$6000"));
        Assert.That(cpu.Cycles + crossing.Cycles + unmapped.Cycles, Is.Zero);
    }
}
