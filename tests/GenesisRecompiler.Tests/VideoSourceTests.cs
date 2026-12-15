namespace GenesisRecompiler.Tests;

public sealed class VideoSourceTests
{
    [Test]
    public void written_project_should_include_editable_source_images_alongside_their_guides()
    {
        // Arrange
        var root = Directory.CreateTempSubdirectory();
        try
        {
            // Act
            var project = new Writing.ProjectWriter().Write(Program().Bytes, root.FullName, "Example", new SupportSources().Read());

            // Assert
            Assert.That(project.Files, Does.Contain("resources/graphics/rom/000380.png"));
            Assert.That(project.Files, Does.Contain("resources/graphics/rom/000380.txt"));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Test]
    public void resource_should_validate_source_dimensions_before_decompressing_a_png()
    {
        // Arrange
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var image = new byte[32];
            var source = new Host.GraphicSource(0);
            var graphics = new Host.CartridgeGraphics();
            graphics.Export(image, root.FullName, source);
            var path = Path.Combine(root.FullName, source.FileName);
            var bytes = File.ReadAllBytes(path);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16), int.MaxValue);
            File.WriteAllBytes(path, bytes);

            // Act
            var error = Assert.Throws<InvalidDataException>(() => graphics.Apply(image, root.FullName, [source]));

            // Assert
            Assert.That(error!.Message, Does.Contain("8 x 8").And.Contain(source.FileName));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Test]
    public void resource_should_reject_edits_to_padding_or_growth_outside_the_packed_stream()
    {
        // Arrange
        var graphics = new Host.CartridgeGraphics();
        var image = new Host.WordLz().Encode(new byte[17 * 32], []);
        var original = image.ToArray();
        var source = new Host.GraphicSource(0, PackedLength: image.Length, Tiles: 17);
        var root = Directory.CreateTempSubdirectory();
        try
        {
            graphics.Export(image, root.FullName, source);
            var path = Path.Combine(root.FullName, source.FileName);
            var png = new Host.IndexedPngReader().Read(path);
            png.Indices[^1] = 1;
            var writer = new Host.IndexedPngWriter();

            // Act
            writer.Write(path, png.Width, png.Height, png.Indices, png.Palette);
            var padding = Assert.Throws<InvalidDataException>(() => graphics.Apply(image, root.FullName, [source]));
            png.Indices[^1] = 0;
            for (var index = 0; index < 128; index++)
            {
                png.Indices[index] = (byte)(index % 15);
            }
            writer.Write(path, png.Width, png.Height, png.Indices, png.Palette);
            var growth = Assert.Throws<InvalidDataException>(() => graphics.Apply(image, root.FullName, [source]));

            // Assert
            Assert.That(padding!.Message, Does.Contain("padding"));
            Assert.That(growth!.Message, Does.Contain("Cannot relocate"));
            Assert.That(image, Is.EqualTo(original));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Test]
    public void resource_should_show_candidate_frame_reuse_and_flips_from_paired_sprite_tables()
    {
        // Arrange
        var rom = new HandAssembledRom(0x700).Long(4, 0x200)
            .Words(0x200, 0x3801, 0xD844, 0x2A7C, 0, 0x57A, 0x3635, 0x4000,
                0x267C, 0, 0x500, 0x2F33, 0x1800, 0x486E, 0xFF00, 0x4EB9, 0, 0x300,
                0x4878, 8, 0x4878, 0x120, 0x486E, 0xFF00, 0x4EB9, 0, 0x320,
                0x3801, 0xD844, 0x2A7C, 0, 0x580, 0x3435, 0x4000, 0xE54A, 0x0642, 0x120, 0x8443,
                0x34BC, 0x80, 0x357C, 0x500, 2, 0x3542, 4, 0x357C, 0x80, 6, 0x4E75)
            .Words(0x300, 0x4E75).Words(0x320, 0x4E75).Words(0x57A, 0, 0x800, 0x1000, 0, 1, 1);
        var packed = new Host.WordLz().Encode(new byte[256], []);
        var start = 0x500 - (packed.Length + 1) / 2 * 2;
        packed.CopyTo(rom.Bytes, start);
        rom.Long(0x500, (uint)start);
        var root = Directory.CreateTempSubdirectory();
        try
        {
            // Act
            new Writing.ProjectWriter().Write(rom.Bytes, root.FullName, "Example", new SupportSources().Read());
            var guide = File.ReadAllText(Path.Combine(root.FullName, "resources", "sources.txt"));

            // Assert
            Assert.That(guide, Does.Contain("Flags 00057A").And.Contain("candidate frames 0,1X,1Y"));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Test]
    public void resource_should_list_selector_aliases_without_claiming_an_unproven_table_length()
    {
        // Arrange
        var rom = new HandAssembledRom(0x800).Long(4, 0x200)
            .Words(0x200, 0x247C, 0, 0x400, 0x1C32, 0x3000, 0x0286, 0, 0xFF, 0x0C41, 7, 0x6404,
                0x7401, 0x6002, 0x7400, 0xD446, 0x3802, 0x7400, 0x3404, 0xE58A,
                0x267C, 0, 0x500, 0x2F33, 0x2800, 0x486E, 0xFF00, 0x4EB9, 0, 0x300,
                0x4878, 8, 0x4878, 0x120, 0x486E, 0xFF00, 0x4EB9, 0, 0x320,
                0x2801, 0xD844, 0x2A7C, 0, 0x580, 0x3435, 0x4000, 0xE54A, 0x0642, 0x120, 0x8443,
                0x34BC, 0x80, 0x357C, 0x500, 2, 0x3542, 4, 0x357C, 0x80, 6, 0x4E75)
            .Words(0x300, 0x4E75).Words(0x320, 0x4E75).Words(0x400, 0, 0xFF00);
        var start = 0x500;
        for (var index = 1; index >= 0; index--)
        {
            var packed = new Host.WordLz().Encode(Enumerable.Repeat((byte)index, 256).ToArray(), []);
            start -= (packed.Length + 1) / 2 * 2;
            packed.CopyTo(rom.Bytes, start);
            rom.Long((uint)(0x500 + index * 4), (uint)start);
        }
        var root = Directory.CreateTempSubdirectory();
        try
        {
            // Act
            new Writing.ProjectWriter().Write(rom.Bytes, root.FullName, "Example", new SupportSources().Read());
            var guide = File.ReadAllText(Path.Combine(root.FullName, "resources", "sources.txt"));

            // Assert
            Assert.That(guide, Does.Contain("Selector 000400 +0 candidates 0,1"));
            Assert.That(guide, Does.Contain("Selector 000400 +1 candidates 0,1"));
            Assert.That(guide, Does.Contain("bound unknown"));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Test]
    public void resource_should_follow_a_nested_byte_selector_through_a_branch_join_and_scaled_register_copy()
    {
        // Arrange
        var rom = new HandAssembledRom(0x600).Long(4, 0x200)
            .Words(0x200, 0x247C, 0, 0x400, 0x1C32, 0x3000, 0x0286, 0, 0xFF, 0x0C41, 7, 0x6404,
                0x7402, 0x6002, 0x7400, 0xD446, 0x3802, 0x7400, 0x3404, 0xE58A, 0x4E75);
        var effects = new GenesisEffects().LiftResources(new GenesisPipeline().Compile(rom.Bytes).Program);
        var consumer = effects.Sites.Single(site => site.Kind == Recompiler.Core.EffectKind.Return);
        var flow = new Recompiler.Core.DefinitionFlow(effects, 0x200, consumer.Address);

        // Act
        var selection = new Recompiler.Core.IndexedSelection(effects, flow).Before(consumer.Address, "D2");

        // Assert
        Assert.That(selection, Is.Not.Null);
        Assert.That(selection!.Table, Is.EqualTo(0x400));
        Assert.That(selection.Offsets, Is.EquivalentTo(new[] { 0, 2 }));
        Assert.That(selection.Stride, Is.EqualTo(4));
    }

    [Test]
    public void generated_host_should_pack_a_new_cartridge_only_after_verifying_identity_and_reject_ambiguous_edits()
    {
        // Arrange
        var image = Program().Bytes;
        var digest = Convert.ToHexStringLower(System.Security.Cryptography.SHA1.HashData(image));
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var root = Path.Combine(folder.FullName, "resources");
            var rom = Path.Combine(folder.FullName, "image.bin");
            var output = Path.Combine(folder.FullName, "copy.bin");
            File.WriteAllBytes(rom, image);
            var source = new Host.GraphicSource(0x380);
            var host = new Host.GameHost("Test", digest, _ => throw new InvalidOperationException()) { Graphics = [source] };
            var graphics = new Host.CartridgeGraphics();
            graphics.Export(image, root, source);
            var path = Path.Combine(root, source.FileName);
            var png = new Host.IndexedPngReader().Read(path);
            png.Indices[1] = 0;
            new Host.IndexedPngWriter().Write(path, 8, 8, png.Indices, png.Palette);

            // Act
            var result = host.Main(["--pack-cartridge", output, rom]);
            var overwrite = host.Main(["--pack-cartridge", rom, rom]);
            var wrong = host.Main(["--pack-cartridge", output + ".wrong", output]);
            var conflict = Assert.Throws<InvalidDataException>(() => graphics.Apply(image, root, [source, new Host.GraphicSource(0x382)]));

            // Assert
            Assert.That(result, Is.Zero);
            Assert.That(File.ReadAllBytes(output)[0x380], Is.EqualTo(0x10));
            Assert.That(File.ReadAllBytes(rom), Is.EqualTo(image));
            Assert.That(overwrite, Is.Not.Zero);
            Assert.That(wrong, Is.Not.Zero);
            Assert.That(File.Exists(output + ".wrong"), Is.False);
            Assert.That(conflict!.Message, Does.Contain("overlap"));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Test]
    public void resource_should_recover_cram_colors_and_preserve_non_color_bits_when_packing()
    {
        // Arrange
        var rom = Program().Long(0, 0xFFFE00).Words(0x214, 0x60FE).Long(0x24A, 0xC0200000)
            .Words(0x380, 0xF111, 0x0EEE);
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var map = new GenesisPipeline().Compile(rom.Bytes).Program;
            var transfer = new VideoSourceRecovery().Discover(map, rom.Bytes).Single();
            new Writing.ProjectWriter().Write(rom.Bytes, root.FullName, "Example", new SupportSources().Read());
            var file = Path.Combine(root.FullName, "resources", "palettes", "000380.png");
            var png = new Host.IndexedPngReader().Read(file);
            var palette = png.Palette.ToArray();
            palette[0] = 0xEE0000;
            new Host.IndexedPngWriter().Write(file, 16, 1, png.Indices, palette);

            // Act
            var result = new Host.CartridgeGraphics().Apply(rom.Bytes, Path.Combine(root.FullName, "resources"),
                [new Host.GraphicSource(0x380, Palette: true)]);
            var console = new Programs.ConsoleProgram().RunFrames(result, 2);

            // Assert
            Assert.That(transfer.Palette, Is.True);
            Assert.That(png.Palette[..2], Is.EqualTo(new[] { 0, 0xEEEEEE }));
            Assert.That(result[0x380..0x382], Is.EqualTo(new byte[] { 0xF1, 0x1F }));
            Assert.That(console.VideoMemory.ReadCram(0x20), Is.EqualTo(7));
            Assert.That(result[0x382..], Is.EqualTo(rom.Bytes[0x382..]));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Test]
    public void resource_should_link_a_packed_pointer_to_a_shared_buffer_and_sprite_frame_layout()
    {
        // Arrange
        var rom = new HandAssembledRom(0x700).Long(4, 0x200)
            .Words(0x200, 0x267C, 0, 0x500, 0x2F33, 0x1800, 0x486E, 0xFF00, 0x4EB9, 0, 0x300,
                0x4878, 8, 0x4878, 0x120, 0x486E, 0xFF00, 0x4EB9, 0, 0x320,
                0x2801, 0xD844, 0x2A7C, 0, 0x580, 0x3435, 0x4000, 0xE54A, 0x0642, 0x120, 0x8443,
                0x34BC, 0x80, 0x357C, 0x500, 2, 0x3542, 4, 0x357C, 0x80, 6, 0x4E75)
            .Words(0x300, 0x4E75).Words(0x320, 0x4E75);
        var data = Enumerable.Range(1, 8).SelectMany(tile => Enumerable.Repeat((byte)(tile * 17), 32)).ToArray();
        var packed = new Host.WordLz().Encode(data, []);
        var start = 0x500 - (packed.Length + 1) / 2 * 2;
        packed.CopyTo(rom.Bytes, start);
        rom.Long(0x500, (uint)start);
        var root = Directory.CreateTempSubdirectory();
        try
        {
            // Act
            new Writing.ProjectWriter().Write(rom.Bytes, root.FullName, "Example", new SupportSources().Read());
            var path = Directory.GetFiles(root.FullName, "*.png", SearchOption.AllDirectories).Single();
            var png = new Host.IndexedPngReader().Read(path);
            var guide = File.ReadAllText(Path.ChangeExtension(path, ".txt"));

            // Assert
            Assert.That((png.Width, png.Height), Is.EqualTo((32, 16)));
            Assert.That(new[] { png.Indices[0], png.Indices[256], png.Indices[8], png.Indices[16] },
                Is.EqualTo(new byte[] { 1, 2, 3, 5 }));
            Assert.That(guide, Does.Contain("000500").And.Contain("000580").And.Contain("0120").And.Contain("inferred"));
            Assert.That(File.ReadAllText(Path.Combine(root.FullName, "GraphicCatalog.cs")), Does.Contain($"0x{start:X6}"));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Test]
    public void resource_should_exclude_trailing_words_and_alignment_from_a_compressed_owner()
    {
        // Arrange
        var rom = new HandAssembledRom(0x500).Long(4, 0x200).Words(0x200, 0x60FE).Long(0x308, 0x300);
        var data = Enumerable.Repeat((byte)0x43, 32).ToArray();
        var encoded = new Host.WordLz().Encode(data, []);
        encoded.CopyTo(rom.Bytes, 0x300);
        rom.Words(0x306, 0xF00D);
        var map = new GenesisPipeline().Compile(rom.Bytes).Program;

        // Act
        var source = new PackedGraphics().Discover(map, rom.Bytes).Single();

        // Assert
        Assert.That(source.Offset, Is.EqualTo(0x300));
        Assert.That(source.PackedLength, Is.EqualTo(encoded.Length));
        Assert.That(source.Tiles, Is.EqualTo(1));
    }

    [Test]
    public void resource_should_decode_a_pointer_backed_stream_and_preserve_its_alignment_byte_on_edit()
    {
        // Arrange
        var rom = new HandAssembledRom(0x500).Long(4, 0x200).Words(0x200, 0x60FE)
            .Words(0x300, 0xFC01).Words(0x326, 0x00AB).Long(0x328, 0x300);
        for (var group = 0; group < 4; group++)
        {
            rom.Bytes[0x302 + group * 9] = 0xFF;
            for (var index = 0; index < 8; index++)
            {
                rom.Bytes[0x303 + group * 9 + index] = (byte)(group * 8 + index);
            }
        }
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var map = new GenesisPipeline().Compile(rom.Bytes).Program;
            var source = new PackedGraphics().Discover(map, rom.Bytes).Single();
            var graphics = new Host.CartridgeGraphics();
            graphics.Export(rom.Bytes, root.FullName, source);
            var path = Path.Combine(root.FullName, source.FileName);
            var png = new Host.IndexedPngReader().Read(path);
            var original = graphics.Apply(rom.Bytes, root.FullName, [source]);
            Array.Fill(png.Indices, (byte)3);
            new Host.IndexedPngWriter().Write(path, png.Width, png.Height, png.Indices, png.Palette);

            // Act
            var changed = graphics.Apply(rom.Bytes, root.FullName, [source]);
            var decoded = new Host.WordLz().Decode(changed, 0x300, 39);

            // Assert
            Assert.That(source.Pointer, Is.EqualTo(0x328));
            Assert.That(original, Is.EqualTo(rom.Bytes));
            Assert.That(decoded, Is.EqualTo(Enumerable.Repeat((byte)0x33, 32)));
            Assert.That(changed[0x327..], Is.EqualTo(rom.Bytes[0x327..]));
            Assert.That(changed[..0x300], Is.EqualTo(rom.Bytes[..0x300]));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Test]
    public void resource_should_pack_one_owner_for_aliases_and_change_only_the_verified_upload()
    {
        // Arrange
        var rom = Program().Long(0, 0xFFFE00).Long(4, 0x204).Long(0x300, 0x380).Words(0x214, 0x60FE);
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            new Writing.ProjectWriter().Write(rom.Bytes, folder.FullName, "Example", new SupportSources().Read());
            var path = Path.Combine(folder.FullName, "resources", "graphics", "rom", "000380.png");
            var resources = new Host.CartridgeGraphics();
            var source = new Host.GraphicSource(0x380);
            var clean = resources.Apply(rom.Bytes, Path.Combine(folder.FullName, "resources"), [source]);
            var png = new Host.IndexedPngReader().Read(path);
            png.Indices[0] = 14;
            new Host.IndexedPngWriter().Write(path, 8, 8, png.Indices, png.Palette);

            // Act
            new Writing.ProjectWriter().Write(rom.Bytes, folder.FullName, "Example", new SupportSources().Read());
            var edited = resources.Apply(rom.Bytes, Path.Combine(folder.FullName, "resources"), [source]);
            var console = new Programs.ConsoleProgram().RunFrames(edited, 2);

            // Assert
            Assert.That(clean, Is.EqualTo(rom.Bytes));
            Assert.That(rom.Bytes[0x380], Is.EqualTo(0x12));
            Assert.That(console.VideoMemory.ReadVram(0x8020), Is.EqualTo(0xE2));
            Assert.That(edited[0x400], Is.EqualTo(0x12));
            Assert.That(Enumerable.Range(0, edited.Length).Where(i => edited[i] != rom.Bytes[i]), Is.EqualTo(new[] { 0x380 }));
            var guide = File.ReadAllText(Path.ChangeExtension(path, ".txt"));
            Assert.That(guide, Does.Contain("000300").And.Contain("000304").And.Contain("000252"));
            Assert.That(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.png"), Has.Length.EqualTo(1));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Test]
    public void video_upload_should_enumerate_unseen_masked_entries_and_reject_an_unbounded_index()
    {
        // Arrange
        var bounded = Program().Long(4, 0x204);
        var unbounded = Program().Long(4, 0x208);
        var pipeline = new GenesisPipeline();
        var recovery = new VideoSourceRecovery();

        // Act
        var uploads = recovery.Discover(pipeline.Compile(bounded.Bytes).Program, bounded.Bytes).ToArray();
        var unknown = recovery.Discover(pipeline.Compile(unbounded.Bytes).Program, unbounded.Bytes);

        // Assert
        Assert.That(uploads.Select(upload => (upload.Pointer, upload.Source)),
            Is.EquivalentTo(new[] { (0x300, 0x340u), (0x304, 0x380u) }));
        Assert.That(unknown, Is.Empty);
    }

    [Test]
    public void video_upload_should_follow_relocated_pointers_with_different_registers()
    {
        // Arrange
        var rom = Program().Words(0x200, 0x7401, 0x0242, 1, 0xE54A, 0x267C, 0, 0x320, 0x2873, 0x2000)
            .Long(0x324, 0x440);
        for (uint index = 0; index < 8; index++)
        {
            rom.Words(0x252 + index * 6, 0x23DC);
        }
        var map = new GenesisPipeline().Compile(rom.Bytes).Program;

        // Act
        var upload = new VideoSourceRecovery().Discover(map, rom.Bytes).Single();

        // Assert
        Assert.That(upload.Pointer, Is.EqualTo(0x324));
        Assert.That(upload.Source, Is.EqualTo(0x440));
    }

    [Test]
    public void video_upload_should_trace_a_source_through_a_helper_to_the_rom_table_entry()
    {
        // Arrange
        var rom = Program();
        var map = new GenesisPipeline().Compile(rom.Bytes).Program;

        // Act
        var upload = new VideoSourceRecovery().Discover(map, rom.Bytes).Single();

        // Assert
        Assert.That(upload.Pointer, Is.EqualTo(0x304));
        Assert.That(upload.Source, Is.EqualTo(0x380));
        Assert.That(upload.Length, Is.EqualTo(32));
        Assert.That(upload.Call, Is.EqualTo(0x212));
        Assert.That(upload.Helper, Is.EqualTo(0x240));
        Assert.That(upload.Upload, Is.EqualTo(0x252));
        Assert.That(upload.Destination, Is.EqualTo(0x8020));
    }

    private HandAssembledRom Program()
    {
        var rom = new HandAssembledRom(0x500)
            .Long(4, 0x200)
            .Words(0x200, 0x303C, 4, 0x0240, 4, 0x207C, 0, 0x300, 0x2270, 0, 0x612C, 0x4E75)
            .Words(0x240, 0x33FC, 0x8F02, 0x00C0, 4, 0x23FC, 0x4020, 2, 0x00C0, 4)
            .Long(0x300, 0x340)
            .Long(0x304, 0x380);
        for (uint index = 0; index < 8; index++)
        {
            rom.Words(0x252 + index * 6, 0x23D9, 0x00C0, 0);
            rom.Long(0x380 + index * 4, 0x12345678);
            rom.Long(0x400 + index * 4, 0x12345678);
        }
        return rom.Words(0x282, 0x4E75);
    }
}
