using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using BizHawk.Emulation.Common;
using BizHawk.Emulation.Cores.Nintendo.NES;

public sealed class DendyProbe : ICoreFileProvider
{
    public static void Main(string[] args)
    {
        Database.InitializeDatabase(args[0], args[1], true);
        BootGodDb.Initialize(args[0]);
        var probe = new DendyProbe();
        probe.cartridge_recording_should_shift_in_ones_after_eight_idle_pad_reads(args[1]);
        probe.cartridge_recording_should_keep_gamepad_buttons_separate(args[1]);
        probe.dendy_should_repeat_the_write_and_detect_a_changed_marker(args[2]);
        probe.dendy_sei_should_read_the_next_opcode_twice();
        probe.dendy_cld_and_sta_should_write_through_a_ram_mirror(args[3]);
        probe.dendy_ldx_and_lda_should_read_mirrored_program_data(args[4]);
        probe.dendy_txs_and_bpl_should_match_all_branch_timings(args[5]);
        probe.dendy_jsr_and_rts_should_return_to_the_caller(args[6]);
        probe.neshawk_uxrom_should_resume_in_the_new_bank();
        probe.neshawk_should_leave_standard_boards_unchanged_on_expansion_writes();
        probe.neshawk_should_distinguish_unused_ports_from_axrom_bank_selection();
        probe.neshawk_should_fetch_the_modified_audio_register_from_a_ram_mirror();
        probe.neshawk_oam_should_match_each_dma_phase(args[7]);
        probe.neshawk_dmc_should_match_the_first_five_sample_fetches(args[8]);
        probe.neshawk_dmc_should_preserve_the_first_button_during_a_sample_halt();
        probe.neshawk_dmc_should_distinguish_stops_around_a_refill();
        probe.neshawk_dmc_should_sample_the_rate_during_reload();
        probe.neshawk_mask_disable_should_shift_oam_writes_during_sprite_evaluation();
    }

    private void cartridge_recording_should_shift_in_ones_after_eight_idle_pad_reads(string directory)
    {
        // Arrange
        var program = new byte[] { 0xA9, 1, 0x8D, 0x16, 0x40, 0xA9, 0, 0x8D, 0x16, 0x40,
            0xA2, 10, 0xAD, 0x17, 0x40, 0xCA, 0xD0, 0xFA, 0x4C, 18, 0x80 };
        var recording = Path.Combine(directory, "idle");
        var expected = Enumerable.Repeat("40", 8).Concat(new[] { "41", "41" });

        // Act
        new CartridgeProbe().Record(Nrom(program), recording, 1, Array.Empty<string>());

        // Assert
        var values = File.ReadLines(Path.Combine(recording, "events.log"))
            .Where(line => line.Contains(" Read 4017 ")).Select(line => line.Split(' ')[3]).ToArray();
        if (!values.SequenceEqual(expected))
        {
            throw new InvalidOperationException($"Unexpected second controller reads {string.Join(" ", values)}");
        }
    }

    private void cartridge_recording_should_keep_gamepad_buttons_separate(string directory)
    {
        // Arrange
        var program = new byte[] { 0xA9, 1, 0x8D, 0x16, 0x40, 0xA9, 0, 0x8D, 0x16, 0x40,
            0xAD, 0x16, 0x40, 0xAD, 0x17, 0x40, 0xAD, 0x16, 0x40, 0xAD, 0x17, 0x40, 0x4C, 22, 0x80 };
        var recording = Path.Combine(directory, "both");
        var expected = new[] { "4016 41", "4017 40", "4016 40", "4017 41" };

        // Act
        new CartridgeProbe().Record(Nrom(program), recording, 1, new[] { "1=01,02" });

        // Assert
        var reads = File.ReadLines(Path.Combine(recording, "events.log")).Where(line => line.Contains(" Read 401"))
            .Select(line => line.Substring(line.Length - 7));
        if (!reads.SequenceEqual(expected))
        {
            throw new InvalidOperationException("Expected A on controller one and B on controller two");
        }
        if (File.ReadLines(Path.Combine(recording, "frames.log")).Single().Split(' ').Last() != "01")
        {
            throw new InvalidOperationException("Expected only controller one in the frame log button column");
        }
    }

    private void dendy_should_repeat_the_write_and_detect_a_changed_marker(string traceFile)
    {
        // Arrange
        var expected = File.ReadAllLines(traceFile);

        // Act
        var first = Observe(0x2A);
        var second = Observe(0x2A);
        var changed = Observe(0x2B);

        // Assert
        if (first.State != second.State || !first.Trace.SequenceEqual(second.Trace) ||
            first.State == changed.State || !first.Trace.SequenceEqual(expected))
        {
            throw new InvalidOperationException("Dendy marker comparison failed");
        }
    }

    private void dendy_sei_should_read_the_next_opcode_twice()
    {
        // Arrange
        var expected = new[]
        {
            "8 Read 8000 78", "9 Read 8001 4C", "10 Read 8001 4C",
            "11 Read 8002 00", "12 Read 8003 80"
        };

        // Act
        var observed = Observe(0, new byte[] { 0x78, 0x4C, 0x00, 0x80 });

        // Assert
        if (!observed.Trace.Take(expected.Length).SequenceEqual(expected))
        {
            throw new InvalidOperationException("Dendy SEI and JMP trace mismatch");
        }
    }

    private void dendy_cld_and_sta_should_write_through_a_ram_mirror(string traceFile)
    {
        // Arrange
        var expected = File.ReadAllLines(traceFile);

        // Act
        var observed = Observe(0xA5, new byte[] { 0xD8, 0xA9, 0xA5, 0x8D, 0x02, 0x18, 0x4C, 0x06, 0x80 });

        // Assert
        if (!observed.Trace.SequenceEqual(expected))
        {
            throw new InvalidOperationException("Dendy CLD and STA absolute trace mismatch");
        }
    }

    private void dendy_ldx_and_lda_should_read_mirrored_program_data(string traceFile)
    {
        // Arrange
        var expected = File.ReadAllLines(traceFile);
        var program = new byte[] { 0xA2, 0x80, 0xAD, 0x0A, 0xC0, 0x85, 0x02, 0x4C, 0x07, 0x80, 0x35 };

        // Act
        var observed = Observe(0x35, program, lastCycle: 16, expectedX: 0x80);

        // Assert
        if (!observed.Trace.SequenceEqual(expected))
        {
            throw new InvalidOperationException("Dendy LDX and LDA trace mismatch");
        }
    }

    private void dendy_txs_and_bpl_should_match_all_branch_timings(string traceFile)
    {
        // Arrange
        var expected = File.ReadAllLines(traceFile);
        var program = new byte[] { 0xA2, 0x80, 0x9A, 0x10, 0x02, 0xA9, 0, 0x10, 4, 0x4C, 0xFC, 0x80, 0,
            0xA9, 0x35, 0x85, 2, 0x10, 0xFE, 0x4C, 6, 0x81 };

        // Act
        var observed = Observe(0x35, program, lastCycle: 27, expectedX: 0x80, resetOffset: 0xF5, expectedStack: 0x80);

        // Assert
        if (!observed.Trace.SequenceEqual(expected))
        {
            throw new InvalidOperationException("Dendy TXS and BPL trace mismatch");
        }
    }

    private void dendy_jsr_and_rts_should_return_to_the_caller(string traceFile)
    {
        // Arrange
        var expected = File.ReadAllLines(traceFile);
        var program = new byte[] { 0x20, 8, 0x80, 0x85, 2, 0x4C, 5, 0x80, 0xA9, 0x42, 0x60 };

        // Act
        var observed = Observe(0x42, program, lastCycle: 24, expectedStack: 0xFD);

        // Assert
        if (!observed.Trace.SequenceEqual(expected))
        {
            throw new InvalidOperationException("Dendy JSR and RTS trace mismatch");
        }
    }

    private void neshawk_mask_disable_should_shift_oam_writes_during_sprite_evaluation()
    {
        foreach (var cycle in new[] { 30027, 29800, 29864, 29978 })
        {
            // Arrange
            var program = new List<byte> { 0xA9, 24, 0x8D, 1, 0x20 };
            for (var index = 0; index < 23; index++)
            {
                program.AddRange(new byte[] { 0xA2, 0, 0xCA, 0xD0, 0xFD });
            }
            program.AddRange(new byte[] { 0xA2, 58, 0xCA, 0xD0, 0xFD });
            var delay = cycle - 29773;
            if (delay % 2 == 1)
            {
                program.AddRange(new byte[] { 0xA5, 0 });
                delay -= 3;
            }
            program.AddRange(Enumerable.Repeat((byte)0xEA, delay / 2));
            byte address = 0;
            if (cycle == 29800 || cycle == 29864)
            {
                address = 1;
            }
            program.AddRange(new byte[] { 0xA9, 0, 0x8D, 1, 0x20, 0x8D, 1, 0x20,
                0xA9, 0x55, 0x8D, 4, 0x20, 0xA9, address, 0x8D, 3, 0x20, 0xAD, 4, 0x20, 0x85, 2 });
            program.AddRange(new byte[] { 0x4C, (byte)program.Count, (byte)(0x80 + (program.Count >> 8)) });

            // Act
            var observed = RunFrame(Nrom(program.ToArray()), "NROM", 0x55, 0x55, cycle + 30,
                firstCycle: cycle, frames: 2);

            // Assert
            if (!observed.Trace.Contains($"{cycle} Write 2001 00") ||
                !observed.Trace.Contains($"{cycle + 20} Read 2004 55"))
            {
                throw new InvalidOperationException($"NesHawk OAM address mismatch at {cycle}");
            }
        }
    }

    private byte[] SampleProgram(byte initialRate, byte[] loops, int delay, byte value, byte register)
    {
        var program = new List<byte> { 0xA9, initialRate, 0x8D, 0x10, 0x40, 0xA9, 1, 0x8D, 0x13, 0x40,
            0xA9, 16, 0x8D, 0x15, 0x40 };
        foreach (var count in loops)
        {
            program.AddRange(new byte[] { 0xA2, count, 0xCA, 0xD0, 0xFD });
        }
        if (delay % 2 == 1)
        {
            program.AddRange(new byte[] { 0xA5, 0 });
            delay -= 3;
        }
        program.AddRange(Enumerable.Repeat((byte)0xEA, delay / 2));
        program.AddRange(new byte[] { 0xA9, value, 0x8D, register, 0x40, 0x85, 2 });
        program.AddRange(new byte[] { 0x4C, (byte)program.Count, 0x80 });
        return program.ToArray();
    }

    private void neshawk_dmc_should_sample_the_rate_during_reload()
    {
        for (var write = 1017; write <= 1020; write++)
        {
            // Arrange
            var program = SampleProgram(15, new byte[] { 195 }, write - 1010, 13, 0x10);
            var fetch = 1610;
            if (write == 1020)
            {
                fetch = 1580;
            }

            // Act
            var observed = Observe(13, program, lastCycle: 1620);

            // Assert
            if (!observed.Trace.Contains($"{write} Write 4010 0D") ||
                !observed.Trace.Contains($"{fetch} Read C001 0F"))
            {
                throw new InvalidOperationException($"NesHawk DMC rate mismatch at {write}");
            }
        }
    }

    private void neshawk_dmc_should_distinguish_stops_around_a_refill()
    {
        for (var stop = 1605; stop <= 1608; stop++)
        {
            // Arrange
            var program = SampleProgram(13, new byte[] { 0, 56 }, stop - 1596, 0, 0x15);
            var expected = new List<string> { $"{stop} Write 4015 00" };
            if (stop >= 1607)
            {
                expected.Add("1610 Read C001 0D");
            }
            var marker = new[] { 1608, 1610, 1614, 1614 };
            expected.Add($"{marker[stop - 1605]} Write 0002 00");

            // Act
            var observed = Observe(0, program, lastCycle: 1620);

            // Assert
            var events = observed.Trace.Where(line => line.Contains(" Write 4015 00") ||
                line.Contains(" Read C001 ") || line.Contains(" Write 0002 "));
            if (!events.SequenceEqual(expected))
            {
                throw new InvalidOperationException($"NesHawk DMC stop mismatch at {stop}");
            }
        }
    }

    private void neshawk_dmc_should_preserve_the_first_button_during_a_sample_halt()
    {
        // Arrange
        var program = new byte[] { 0xA9, 1, 0x8D, 0x16, 0x40, 0xA9, 0, 0x8D, 0x16, 0x40,
            0xA9, 16, 0x8D, 0x15, 0x40, 0xAD, 0x16, 0x40, 0x85, 2, 0xAD, 0x16, 0x40,
            0x85, 3, 0x4C, 25, 0x80 };
        var expected = new[] { "28 Read 4016 40", "29 Read 4016 40", "32 Read 4016 A1", "39 Read 4016 40" };

        // Act
        var observed = RunFrame(Nrom(program), "NROM", 0x40, 0xA1, 42, controller: new CartridgeProbe(1));

        // Assert
        if (!observed.Trace.Where(line => line.Contains(" Read 4016 ")).SequenceEqual(expected))
        {
            throw new InvalidOperationException("NesHawk DMC controller halt mismatch");
        }
    }

    private void neshawk_dmc_should_match_the_first_five_sample_fetches(string traceFile)
    {
        foreach (var row in File.ReadLines(traceFile).Skip(1))
        {
            // Arrange
            var expected = row.Split(' ').Select(int.Parse).ToArray();
            var program = new byte[] { 0xA9, (byte)expected[0], 0x8D, 0x10, 0x40, 0xA9, 1, 0x8D, 0x13, 0x40,
                0xA9, 16, 0x8D, 0x15, 0x40, 0x4C, 15, 0x80 };
            var image = Nrom(program);

            // Act
            var observed = RunFrame(image, "NROM", 16, 0, expected.Last(), 0, null, 0xC000);

            // Assert
            var fetches = expected.Skip(1).Select((cycle, index) => $"{cycle} Read {0xC000 + index:X4} {program[index]:X2}");
            if (!observed.Trace.SequenceEqual(fetches))
            {
                throw new InvalidOperationException($"NesHawk DMC rate {expected[0]} fetch mismatch");
            }
        }
    }

    private void neshawk_oam_should_match_each_dma_phase(string traceFile)
    {
        // Arrange
        var rows = File.ReadLines(traceFile).Skip(1).ToArray();
        var loads = new byte[] { 0xA9, 0xA5 };
        for (var index = 0; index < loads.Length; index++)
        {
            var phase = rows[index].Split(' ').Select(int.Parse).ToArray();
            var program = new byte[] { loads[index], 0, 0x8D, 0x14, 0x40, 0x4C, 5, 0x80 };

            // Act
            var trace = Observe(0, program, phase[3]).Trace;
            var writes = trace.Where(line => line.Contains(" Write 2004 ")).ToArray();

            // Assert
            if (!trace.Contains($"{phase[0]} Write 4014 00") ||
                !writes.SequenceEqual(Enumerable.Range(0, 256).Select(slot => $"{phase[1] + 2 * slot} Write 2004 00")) ||
                writes.Last() != $"{phase[2]} Write 2004 00" || trace.Last() != $"{phase[3]} Read 8005 4C")
            {
                throw new InvalidOperationException("NesHawk OAM DMA phase mismatch");
            }
        }
    }

    private void neshawk_should_fetch_the_modified_audio_register_from_a_ram_mirror()
    {
        // Arrange
        var program = new byte[]
        {
            0xA9, 0x8D, 0x8D, 0x40, 3, 0xA9, 0x0C, 0x8D, 0x41, 3,
            0xA9, 0x40, 0x8D, 0x42, 3, 0xA9, 0x60, 0x8D, 0x43, 3,
            0xA9, 0x37, 0x20, 0x40, 0x0B, 0xA9, 8, 0x8D, 0x41, 3,
            0xA9, 0x97, 0x20, 0x40, 0x0B, 0x4C, 0x23, 0x80
        };
        var expected = new[]
        {
            "41 Read 0B41 0C", "43 Write 400C 37", "44 Read 0B43 60", "50 Read 8019 A9",
            "65 Read 0B41 08", "67 Write 4008 97", "68 Read 0B43 60", "74 Read 8023 4C"
        };

        // Act
        var result = RunFrame(Nrom(program), "NROM", 0x97, 0, 74, expectedStack: 0xFD);

        // Assert
        if (!expected.All(result.Trace.Contains))
        {
            throw new InvalidOperationException("Unexpected RAM audio write or return cycle");
        }
    }

    private void neshawk_should_leave_standard_boards_unchanged_on_expansion_writes()
    {
        var boards = new[] { "NROM", "SxROM", "UxROM", "CNROM", "TxROM" };
        for (var mapper = 0; mapper < boards.Length; mapper++)
        {
            // Arrange
            var banks = new[] { 2, 8, 8, 2, 8 }[mapper];
            var characters = new[] { 1, 0, 0, 4, 8 }[mapper];
            var end = 16 + banks * 16384;
            var image = new byte[end + characters * 8192];
            new byte[] { 0x4E, 0x45, 0x53, 0x1A, (byte)banks, (byte)characters, (byte)(mapper << 4) }.CopyTo(image, 0);
            for (var page = 0; page < banks * 2 - 1; page++)
            {
                image[16 + page * 8192] = (byte)(42 + page);
            }
            image[end - 3] = 0xE0;
            var program = new List<byte> { 0xA9, 0xA3 };
            var addresses = new List<int> { 0x4020, 0x4025, 0x4800, 0x4FFF, 0x5008, 0x5FFF };
            if (mapper == 0)
            {
                addresses.Add(0xA000);
            }
            foreach (var address in addresses)
            {
                program.AddRange(new byte[] { 0x8D, (byte)address, (byte)(address >> 8) });
            }
            program.AddRange(new byte[] { 0xAD, 8, 0x50, 0x85, 3, 0xAD, 0, 0xA0, 0x85, 2 });
            program.AddRange(new byte[] { 0x4C, (byte)program.Count, 0xE0 });
            program.CopyTo(image, end - 8192);
            var lastWrite = 9 + 4 * addresses.Count;

            // Act
            var observed = RunFrame(image, boards[mapper], 43, 43, lastWrite + 14);

            // Assert
            if (!addresses.Select((address, index) => $"{13 + index * 4} Write {address:X4} A3").All(observed.Trace.Contains) ||
                !observed.Trace.Contains($"{lastWrite + 4} Read 5008 50") ||
                !observed.Trace.Contains($"{lastWrite + 11} Read A000 2B"))
            {
                throw new InvalidOperationException($"Unexpected expansion bus on {boards[mapper]}");
            }
        }
    }

    private void neshawk_should_distinguish_unused_ports_from_axrom_bank_selection()
    {
        foreach (var address in new[] { 0x4018, 0x4019, 0x401A, 0x401B, 0x401C, 0x401D, 0x401E, 0x401F,
            0x4020, 0x480D, 0x4FFF, 0x5000, 0x5FFF, 0x8000 })
        {
            // Arrange
            byte banks = 2;
            byte characters = 1;
            byte mapper = 0;
            var board = "NROM";
            if (address >= 0x4020)
            {
                banks = 8;
                characters = 0;
                mapper = 7;
                board = "AxROM";
            }
            var image = new byte[16 + banks * 16384 + characters * 8192];
            new byte[] { 0x4E, 0x45, 0x53, 0x1A, banks, characters, (byte)(mapper << 4) }.CopyTo(image, 0);
            for (var page = 0; page < banks / 2; page++)
            {
                var start = 16 + page * 32768;
                image[start + 0x7FFD] = 0xE0;
                image[start + 0x2000] = (byte)(42 + page);
                image[start] = 0xFF;
                new byte[] { 0xA9, 3, 0x8D, (byte)address, (byte)(address >> 8), 0xAD, (byte)address,
                    (byte)(address >> 8), 0x85, 3, 0xAD, 0, 0xA0, 0x85, 2, 0x4C, 0x0F, 0xE0 }.CopyTo(image, start + 0x6000);
            }
            byte marker = 42;
            var readback = (byte)(address >> 8);
            if (address == 0x8000)
            {
                marker = 45;
                readback = 0xFF;
            }

            // Act
            var observed = RunFrame(image, board, marker, marker, 27);

            // Assert
            if (!observed.Trace.Contains($"13 Write {address:X4} 03") ||
                !observed.Trace.Contains($"17 Read {address:X4} {readback:X2}") ||
                !observed.Trace.Contains($"24 Read A000 {marker:X2}"))
            {
                throw new InvalidOperationException($"Unexpected {board} bus after write to ${address:X4}");
            }
        }
    }

    private void neshawk_uxrom_should_resume_in_the_new_bank()
    {
        // Arrange
        var image = new byte[16 + 65536];
        new byte[] { 0x4E, 0x45, 0x53, 0x1A, 4, 0, 0x20 }.CopyTo(image, 0);
        new byte[] { 0x20, 0, 0xC0, 0xA9, 0x11, 0x4C, 5, 0x80 }.CopyTo(image, 16);
        new byte[] { 0x5A, 0xA9, 0x22, 0x4C, 5, 0x80 }.CopyTo(image, 16 + 0x4002);
        new byte[] { 0xA9, 1, 0x8D, 0, 0x80, 0x60 }.CopyTo(image, 16 + 0xC000);
        image[16 + 0xFFFD] = 0x80;
        var expected = new[]
        {
            "8 Read 8000 20", "9 Read 8001 00", "10 Read 8002 C0", "11 Write 01FD 80",
            "12 Write 01FC 02", "13 Read 8002 C0", "14 Read C000 A9", "15 Read C001 01",
            "16 Read C002 8D", "17 Read C003 00", "18 Read C004 80", "19 Write 8000 01",
            "20 Read C005 60", "21 Read C006 00", "22 Read 01FB 00", "23 Read 01FC 02",
            "24 Read 01FD 80", "25 Read 8002 5A", "26 Read 8003 A9", "27 Read 8004 22"
        };

        // Act
        var observed = RunFrame(image, "UxROM", 0x22, 0, 27);

        // Assert
        if (!observed.Trace.SequenceEqual(expected))
        {
            throw new InvalidOperationException("NesHawk UxROM call and return trace mismatch");
        }
    }

    private (string State, string[] Trace) Observe(byte marker)
    {
        return Observe(marker, new byte[] { 0xA9, marker, 0x85, 0x02, 0x4C, 0x04, 0x80 });
    }

    private (string State, string[] Trace) Observe(byte marker, byte[] program, int lastCycle = 15,
        byte? expectedX = null, byte resetOffset = 0, byte? expectedStack = null)
    {
        return RunFrame(Nrom(program, resetOffset), "NROM", marker, marker, lastCycle, expectedX, expectedStack);
    }

    private byte[] Nrom(byte[] program, byte resetOffset = 0)
    {
        var image = new byte[16 + 16384 + 8192];
        new byte[] { 0x4E, 0x45, 0x53, 0x1A, 1, 1 }.CopyTo(image, 0);
        program.CopyTo(image, 16 + resetOffset);
        image[16 + 0x3FFC] = resetOffset;
        image[16 + 0x3FFD] = 0x80;
        return image;
    }

    private (string State, string[] Trace) RunFrame(byte[] image, string board, byte accumulator, byte marker,
        int lastCycle, byte? expectedX = null, byte? expectedStack = null, int firstAddress = 0,
        IController controller = null, int firstCycle = 8, int frames = 1)
    {
        using (var hash = SHA256.Create())
        {
            Console.WriteLine("SHA256 " + BitConverter.ToString(hash.ComputeHash(image)).Replace("-", ""));
        }

        var communication = new CoreComm(Console.WriteLine, (message, duration) => Console.WriteLine(message), this, 0, null);
        var settings = new NES.NESSyncSettings
        {
            RegionOverride = NES.NESSyncSettings.Region.Dendy,
            InitialWRamStatePattern = new byte[] { 0 }
        };
        using (var core = new NES(communication, new GameInfo(), image, null, settings))
        {
            var trace = new List<string>();
            foreach (var kind in new[] { MemoryCallbackType.Read, MemoryCallbackType.Write })
            {
                core.MemoryCallbacks.Add(new MemoryCallback("System Bus", kind, "trace", (address, value, flags) =>
                {
                    if (address >= firstAddress && core.TotalExecutedCycles >= firstCycle && core.TotalExecutedCycles <= lastCycle)
                    {
                        trace.Add($"{core.TotalExecutedCycles} {kind} {address:X4} {value:X2}");
                    }
                    return null;
                }, null, null));
            }
            var ram = core.ServiceProvider.GetService<IMemoryDomains>()["RAM"];
            if (ram.PeekByte(2) != 0)
            {
                throw new InvalidOperationException("Expected zeroed work RAM at power-on");
            }
            for (var frame = 0; frame < frames; frame++)
            {
                core.FrameAdvance(controller ?? NullController.Instance, false, false);
            }
            var registers = core.GetCpuFlagsAndRegisters();
            var observed = ram.PeekByte(2);
            var result = $"{core.Region} {core.BoardName} frame={core.Frame} A={registers["A"].Value:X2} X={registers["X"].Value:X2} PC={registers["PC"].Value:X4} RAM[2]={observed:X2} cycles={core.TotalExecutedCycles}";
            Console.WriteLine(result);
            Console.WriteLine(string.Join("\n", trace));
            if (core.Region != DisplayType.Dendy || core.BoardName != board || core.Frame != frames ||
                observed != marker || registers["A"].Value != accumulator ||
                (expectedX.HasValue && registers["X"].Value != expectedX.Value) ||
                (expectedStack.HasValue && registers["S"].Value != expectedStack.Value))
            {
                throw new InvalidOperationException("Unexpected Dendy state");
            }
            return (result, trace.ToArray());
        }
    }

    public byte[] GetFirmware(FirmwareID id, string message) => null;
    public byte[] GetFirmwareOrThrow(FirmwareID id, string message) => throw new NotSupportedException();
    public (byte[] FW, GameInfo Game) GetFirmwareWithGameInfoOrThrow(FirmwareID id, string message) => throw new NotSupportedException();
    public string GetUserPath(string system, bool temp) => throw new NotSupportedException();
    public string GetRetroSaveRAMDirectory(IGameInfo game) => throw new NotSupportedException();
    public string GetRetroSystemPath(IGameInfo game) => throw new NotSupportedException();
}
