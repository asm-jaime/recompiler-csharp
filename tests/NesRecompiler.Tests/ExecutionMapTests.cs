using NesRecompiler.Discovery;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class ExecutionMapTests
{
    [Test]
    public void tile_finder_should_link_the_shared_source_and_sampled_uses_from_the_project_map()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes[0x400D] = 0x80;
        new byte[] { 0xA9, 0x0A, 0x8D, 1, 0x20, 0x4C, 5, 0x80 }.CopyTo(image.Bytes, 16);
        image.Bytes[0x4010] = 0x80;
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var compilation = new NesPipeline().CompileGame(cartridge);
        var map = new ExecutionMap(cartridge, compilation.Instructions);
        map.Run(new SourceCompiler().Compile(compilation.Source), 3, []);

        // Act
        var files = new ProjectSource().Write(compilation, cartridge, map);
        var finder = files["resources/index.html"];

        // Assert
        Assert.That(files["resources/graphics/uses.tsv"], Does.Contain("chr-000+000"));
        Assert.That(finder.Contains("graphics/shared/"), Is.True);
        Assert.That(finder.Contains("graphics/uses.tsv"), Is.True);
        Assert.That(files["map.txt"], Does.Contain("resources/index.html").And.Contain("resources/graphics.txt"));
    }

    [Test]
    public void profile_should_separate_banked_calls_rom_reads_and_instruction_bytes()
    {
        // Arrange
        var image = new byte[16 + 32768 + 8192];
        "NES\x1A"u8.CopyTo(image);
        image[4] = 2;
        image[5] = 1;
        image[6] = 0x40;
        Array.Fill(image, (byte)2, 16, 32768);
        image[16 + 0x7FFC] = 0;
        image[16 + 0x7FFD] = 0xE0;
        new byte[] { 0xAD, 0x40, 0x80, 0x85, 3, 0x60 }.CopyTo(image, 16);
        image[16 + 64] = 0xEA;
        new byte[] { 0xAD, 0x40, 0x80, 0x85, 4, 0x60 }.CopyTo(image, 16 + 8192);
        image[16 + 8192 + 64] = 0x60;
        new byte[] { 0x20, 0, 0x80, 0xA9, 6, 0x8D, 0, 0x80, 0xA9, 1, 0x8D, 1, 0x80,
            0x20, 0, 0x80, 0x4C, 16, 0xE0 }.CopyTo(image, 16 + 24576);
        var cartridge = NromCartridge.FromINes(image);
        var compilation = new NesPipeline().CompileGame(cartridge);

        // Act
        var map = new ExecutionMap(cartridge, compilation.Instructions);
        map.Run(new SourceCompiler().Compile(compilation.Source), 2, []);
        var files = new ProjectSource().Write(compilation, cartridge, map);

        // Assert
        Assert.That(map.Data.Keys, Is.EquivalentTo(new[] { 64, 8256 }));
        Assert.That(files.Keys, Does.Contain("Recompiled/Reset.cs"));
        Assert.That(files.Keys.Count(name => name.StartsWith("Recompiled/Routines/")), Is.EqualTo(2));
        Assert.That(files["Recompiled/Data/Ram.cs"], Does.Contain("Ram_0003"));
        Assert.That(files["Recompiled/Data/Rom_00.cs"], Does.Contain("0xEA"));
        Assert.That(files["Recompiled/Data/Rom_01.cs"], Does.Contain("0x60"));
        Assert.That(files["Recompiled/Reset.cs"], Does.Not.Contain("NoOperation"));
        Assert.That(files["Recompiled/Reset.cs"], Does.Contain("Address_Routine_00000_8000"));
        Assert.That(files["Recompiled/Reset.cs"], Does.Contain("Ports.BankSelect"));
        Assert.That(files["Recompiled/Unresolved/Bank_00.cs"], Does.Contain("NoOperation"));
    }

    [Test]
    public void profile_should_capture_the_chr_bank_palette_and_flips_used_by_an_oam_sprite()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes[0x400D] = 0x80;
        new byte[] { 0xA9, 7, 0x8D, 4, 0x20, 0xA9, 2, 0x8D, 4, 0x20, 0xA9, 0xE1, 0x8D, 4, 0x20,
            0xA9, 40, 0x8D, 4, 0x20, 0xA9, 0x14, 0x8D, 1, 0x20, 0x4C, 25, 0x80 }.CopyTo(image.Bytes, 16);
        image.Bytes[0x4010 + 2 * 16 + 7] = 1;
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var compilation = new NesPipeline().CompileGame(cartridge);
        var map = new ExecutionMap(cartridge, compilation.Instructions);

        // Act
        map.Run(new SourceCompiler().Compile(compilation.Source), 3, []);
        var sample = map.Tiles.Values.Single(tile => tile.Sample.Object == 0);
        var files = new ProjectSource().Write(compilation, cartridge, map);

        // Assert
        Assert.That(sample.Sample.Offset, Is.EqualTo(32));
        Assert.That(sample.Sample.X, Is.EqualTo(40));
        Assert.That(sample.Sample.Y, Is.EqualTo(8));
        Assert.That(sample.Sample.Flags, Is.EqualTo(0xE1));
        Assert.That(sample.Sample.Palette, Is.EqualTo(5));
        Assert.That(sample.FirstFrame, Is.EqualTo(2));
        Assert.That(map.Scenes[2].Tiles[8 * 256 + 40], Is.EqualTo(sample.Id));
        Assert.That(map.Scenes[2].Tiles[8 * 256 + 41], Is.Zero);
        Assert.That(files["resources/index.html"], Does.Contain("chr-000.png"));
        Assert.That(files["resources/graphics/sprites.tsv"], Does.Contain("chr-000.png\t2\t0\t00020"));
    }

    [Test]
    public void nrom_trace_should_follow_live_indirect_jumps_past_data_and_preserve_mirrored_entries()
    {
        // Arrange
        var image = new NromImage();
        Array.Fill(image.Bytes, (byte)2, 16, 16384);
        byte[] reset = [0xAD, 5, 0xC0, 0xD0, 1, 0x80, 0x6C, 0x10, 0xC0];
        reset.CopyTo(image.Bytes, 16);
        new byte[] { 0x20, 0x80 }.CopyTo(image.Bytes, 16 + 0x10);
        new byte[] { 0x85, 2, 0x4C, 0x22, 0x80 }.CopyTo(image.Bytes, 16 + 0x20);
        new byte[] { 0, 0xC0, 0, 0xAD }.CopyTo(image.Bytes, 16 + 0x3FFC);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var pipeline = new NesPipeline();

        // Act
        var compilation = pipeline.CompileGame(cartridge, forTrace: true);
        var map = new ExecutionMap(cartridge, compilation.Instructions);
        map.Run(new SourceCompiler().Compile(compilation.Source), 1, []);

        // Assert
        Assert.That(map.Data.Keys, Is.EquivalentTo(new[] { 5, 16, 17 }));
        Assert.That(map.Visited.Keys.Select(i => i.Address), Is.EquivalentTo(new[] { 0xC000, 0xC003, 0xC006, 0x8020, 0x8022 }));
        Assert.That(compilation.Instructions.Any(i => i.Address == 0xC020), Is.True);
        Assert.That(compilation.Instructions.Any(i => i.Address == 0xFFFF), Is.False);
        Assert.That(() => pipeline.CompileGame(cartridge), Throws.TypeOf<NotSupportedException>().With.Message.Contains("$C005"));
    }
}
