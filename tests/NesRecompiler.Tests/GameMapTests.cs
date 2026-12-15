using NesRecompiler.Discovery;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class GameMapTests
{
    [Test]
    public void trace_should_record_indexed_store_effective_addresses()
    {
        // Arrange
        var cartridge = TwoActors();

        // Act
        var files = Trace(cartridge, 3);

        // Assert
        Assert.That(files["fields.tsv"], Does.Contain("0310\t00049:2\t00050:2\t2\t3"));
        Assert.That(files["fields.tsv"], Does.Contain("0311\t00049:2\t00050:2\t2\t3"));
    }

    [Test]
    public void trace_should_fold_mirrors_and_capture_stack_wrapping_pointer_and_both_modify_writes()
    {
        // Arrange
        var cartridge = Cartridge("a9 40 48 68 a2 02 95 ff a9 18 85 02 a0 03 91 01 e6 01 4c 12 80");

        // Act
        var fields = Trace(cartridge, 1)["fields.tsv"];

        // Assert
        Assert.That(fields, Does.Contain("01FD\t00002:1\t00003:1"));
        Assert.That(fields, Does.Contain("0001\t00006:1,00010:2\t0000E:1,00010:1\t1\t1\t40\t41\t2"));
        Assert.That(fields, Does.Contain("0002\t0000A:1\t0000E:1"));
        Assert.That(fields, Does.Contain("0043\t0000E:1\t\t1\t1\t18\t18\t1"));
        Assert.That(fields, Does.Not.Contain("1843"));
    }

    [Test]
    public void field_kinds_should_separate_timer_copy_and_state()
    {
        // Arrange
        var cartridge = TwoActors();

        // Act
        var fields = Trace(cartridge, 100)["fields.tsv"].Split('\n');

        // Assert
        Assert.That(fields.Single(row => row.StartsWith("0000\t")), Does.Contain("\tTimer\t+1/frame"));
        Assert.That(fields.Single(row => row.StartsWith("0203\t")), Does.Contain("\tCopy\t$0300"));
        Assert.That(fields.Single(row => row.StartsWith("0310\t")), Does.Contain("\tState\t01,FF"));
    }

    [Test]
    public void field_kinds_should_identify_dma_pointer_and_video_upload_from_bus_evidence()
    {
        // Arrange
        var cartridge = Cartridge("a9 02 85 11 8d 14 40 a0 00 b1 10 8d 07 20 4c 0e 80");

        // Act
        var fields = Trace(cartridge, 1)["fields.tsv"].Split('\n');

        // Assert
        Assert.That(fields.Single(row => row.StartsWith("0010\t")), Does.Contain("\tPointer\t"));
        Assert.That(fields.Single(row => row.StartsWith("0011\t")), Does.Contain("\tPointer\t"));
        Assert.That(fields.Single(row => row.StartsWith("0200\t")), Does.Contain("VideoUpload"));
        Assert.That(fields.Single(row => row.StartsWith("0201\t")), Does.Contain("SpriteBuffer"));
    }

    [Test]
    public void object_tables_should_group_parallel_arrays_indexed_by_one_loop()
    {
        // Arrange
        var cartridge = TwoActors();

        // Act
        var files = Trace(cartridge, 4);

        // Assert
        Assert.That(files["objects.tsv"], Does.Contain("0300\t2\t1\tX\t0003C\t00061\t0300,0310"));
    }

    [Test]
    public void sprite_slots_should_link_to_the_object_field_that_supplied_their_x()
    {
        // Arrange
        var cartridge = Cartridge("a2 00 bd 00 03 9d 03 02 bd 01 03 9d 01 02 e8 e8 e8 e8 e0 08 d0 ec a9 02 8d 14 40 4c 1b 80");

        // Act
        var files = Trace(cartridge, 1);

        // Assert
        Assert.That(files["objects.tsv"], Does.Contain("0300\t2\t4\tX\t00002\t00014\t0300,0301"));
        Assert.That(files["sprites.tsv"], Does.Contain("0\tX\t0203\t0300").And.Contain("1\tX\t0207\t0304"));
        Assert.That(files["sprites.tsv"], Does.Contain("1\tTile\t0205\t0305"));
    }

    [Test]
    public void input_experiment_should_find_the_field_moved_by_right()
    {
        // Arrange
        var cartridge = TwoActors();

        // Act
        var files = Trace(cartridge, 10);

        // Assert
        Assert.That(files["input.tsv"], Does.Contain("Right\t0010\t2\t9\t+1/frame"));
        Assert.That(files["input.tsv"], Does.Not.Contain("Left\t0010"));
        Assert.That(files["fields.tsv"], Does.Not.Contain("00038:"));
    }

    [Test]
    public void routine_roles_should_label_input_draw_and_object_update_routines()
    {
        // Arrange
        var cartridge = TwoActors();

        // Act
        var files = Trace(cartridge, 10);

        // Assert
        Assert.That(files["routines.tsv"], Does.Contain("ControllerRead@00029").And.Contain("ObjectLoop@0003C").And.Contain("Copy@0005D"));
        Assert.That(files["phases.tsv"], Does.Contain("1\t1\t1\tReset").And.Contain("2\t2\t10\tNmi,Reset"));
        Assert.That(files["relations.tsv"], Does.Contain("0300\t0010\t9\t9").And.Contain("0301\t0010\t9\t9"));
    }

    [Test]
    public void map_should_describe_the_two_actor_fixture()
    {
        // Arrange
        var cartridge = TwoActors();

        // Act
        var files = Trace(cartridge, 10);

        // Assert
        Assert.That(files["map.txt"], Is.EqualTo("""
            Dendy | trace of 10 frames | hex RAM and physical PRG offsets
            Start with a RAM address in fields.tsv. Follow WritersPRG to instructions.tsv, then Method to routines.tsv.
            Counts include both writes of a read-modify-write. Unreached candidates remain in unresolved.tsv.

            PHASES  trace | phases.tsv
            1..1 Reset
            2..10 Nmi,Reset

            INPUT  experiment from frame 1 vs unchanged replay | input.tsv
            Right $0010 +1/frame from frame 2

            OBJECTS  indexed loop candidates | objects.tsv, sprites.tsv, relations.tsv
            $0300 x2 stride 1 via X at 0003C..00061
              $0300 writers 00007,00053
              $0310 writers 00049
              $0300 closer to $0010 on 9/9 intervals
              $0301 closer to $0010 on 9/9 intervals

            RAM  trace patterns | fields.tsv, Recompiled/Data/Ram.cs
            Timer $0000 +1/frame
            Copy $0203 $0300
            Copy $0207 $0301

            CODE  observed roles at PRG | routines.tsv
            Recompiled/Interrupts.cs Nmi ControllerRead@00029 ObjectLoop@0003C Copy@0005D

            Replay with --record DIR 10 --watch-write HEX or --break PRG --ram FROM-TO
            See editing.txt for frame ranges, inputs and checkpoints.
            """));
        Assert.That(files["Recompiled/Interrupts.cs"], Does.Contain("Ram.Ram_0310_ObjectField").And.Contain("Ram.Ram_0000_Timer"));
        Assert.That(files["Recompiled/Data/Ram.cs"], Does.Contain("Ram_0010_RightResponse"));
    }

    [Test]
    public void static_map_should_not_claim_execution_or_experiments()
    {
        // Arrange
        var cartridge = TwoActors();
        var compilation = new NesPipeline().CompileGame(cartridge);
        var map = new ExecutionMap(cartridge, compilation.Instructions);
        map.UseStaticEntries();

        // Act
        var files = new ProjectSource().Write(compilation, cartridge, map);

        // Assert
        Assert.That(files["map.txt"], Does.Contain("static").And.Contain("--trace").And.Not.Contain("experiment from frame"));
    }

    [Test]
    public void generated_fact_tests_should_pass_on_the_game_and_fail_when_one_fact_is_broken()
    {
        // Arrange
        var cartridge = TwoActors();
        var files = Trace(cartridge, 10);
        var compiler = new SourceCompiler();

        // Act
        var before = compiler.CheckFacts(files, cartridge);
        files["Recompiled/Interrupts.cs"] = files["Recompiled/Interrupts.cs"].Replace("machine.Increment);", "value => value);");
        var after = compiler.CheckFacts(files, cartridge);

        // Assert
        Assert.That(before, Is.Empty);
        Assert.That(after, Is.EqualTo(new[] { "Timer $0000 +1/frame" }));
    }

    [Test]
    public void map_should_report_button_dependent_sprite_coordinates_without_assuming_constant_speed()
    {
        // Arrange
        var cartridge = Cartridge("""
            a9 80 8d 00 20 4c 05 80
            a9 01 8d 16 40 ad 16 40 29 01 f0 04 a9 30 85 10
            a5 10 8d 03 02 a9 02 8d 14 40 40
            """, 8);

        // Act
        var files = Trace(cartridge, 5);

        // Assert
        Assert.That(files["map.txt"], Does.Contain("A sprite 0 X buffer $0203 differs from frame 2"));
        Assert.That(files["input.tsv"], Does.Contain("OAM0.X"));
        Assert.That(files["routines.tsv"], Does.Contain("SpriteUpload"));
        Assert.That(new SourceCompiler().CheckFacts(files, cartridge), Is.Empty);
    }

    [Test]
    public void trace_should_report_live_index_and_distinguish_interrupt_pushes_from_stores()
    {
        // Arrange
        var cartridge = TwoActors();
        var compilation = new NesPipeline().CompileGame(cartridge);
        var map = new ExecutionMap(cartridge, compilation.Instructions);
        var accesses = new List<RamAccess>();
        map.RamAccessed += accesses.Add;

        // Act
        map.Run(new SourceCompiler().Compile(compilation.Source), 2, []);

        // Assert
        var stores = accesses.Where(access => access.Instruction?.ProgramOffset == 0x49 && access.Bus.Kind == BusAccessKind.Write);
        Assert.That(stores.Select(access => (access.Registers.X, access.Address, access.Bus.Value)),
            Is.EqualTo(new[] { ((byte)1, (ushort)0x311, (byte)0xFF), ((byte)0, (ushort)0x310, (byte)1) }));
        Assert.That(accesses.Count(access => access.Instruction == null && access.Bus.Kind == BusAccessKind.Write), Is.EqualTo(3));
    }

    [Test]
    public void instructions_should_point_to_the_exact_generated_case_even_for_shared_interrupt_files()
    {
        // Arrange
        var cartridge = TwoActors();

        // Act
        var files = Trace(cartridge, 3);

        // Assert
        var rows = files["instructions.tsv"].Split('\n');
        Assert.That(rows[0].TrimEnd(), Does.EndWith("\tSource"));
        foreach (var row in rows.Skip(1))
        {
            var columns = row.TrimEnd().Split('\t');
            var location = columns[^1].Split(':');
            var line = files[location[0]].Split('\n')[int.Parse(location[1]) - 1];
            Assert.That(line.TrimStart(), Does.StartWith($"case 0x{columns[0]}:"));
        }
    }

    [Test]
    public void source_lines_should_include_both_nmi_and_irq_in_the_same_file()
    {
        // Arrange
        var image = new NromImage();
        Convert.FromHexString("4C0080EA40EA40").CopyTo(image.Bytes, 16);
        Convert.FromHexString("038000800580").CopyTo(image.Bytes, 16 + 0x3FFA);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var compilation = new NesPipeline().CompileGame(cartridge);
        var map = new ExecutionMap(cartridge, compilation.Instructions);
        map.UseStaticEntries();

        // Act
        var files = new ProjectSource().Write(compilation, cartridge, map);

        // Assert
        var rows = files["instructions.tsv"].Split('\n').Where(row => row.Contains("Interrupts.cs")).ToArray();
        Assert.That(rows, Has.Length.EqualTo(4));
        foreach (var row in rows)
        {
            var location = row.TrimEnd().Split('\t')[^1].Split(':');
            var line = files[location[0]].Split('\n')[int.Parse(location[1]) - 1];
            Assert.That(line.TrimStart(), Does.StartWith($"case 0x{row[..4]}:"));
        }
    }

    private Dictionary<string, string> Trace(NromCartridge cartridge, int frames)
    {
        var compilation = new NesPipeline().CompileGame(cartridge);
        var map = new ExecutionMap(cartridge, compilation.Instructions);
        map.Run(new SourceCompiler().Compile(compilation.Source), frames, []);
        return new ProjectSource().Write(compilation, cartridge, map);
    }

    private NromCartridge TwoActors()
    {
        return Cartridge("""
            78 d8 a2 ff 9a a9 20 8d 00 03 a9 e0 8d 01 03 a9 70 85 10 a9 80 8d 00 20 4c 18 80
            e6 00 a9 01 8d 16 40 a9 00 8d 16 40 a0 08 ad 16 40 4a 26 11 88 d0 f7 a5 11 29 01 f0 02 e6 10
            a2 01 bd 00 03 c5 10 90 04 a9 ff d0 02 a9 01 9d 10 03 18 bd 00 03 7d 10 03
            9d 00 03 8a 0a 0a a8 bd 00 03 99 03 02 ca 10 d9 40
            """, 0x1B);
    }

    private NromCartridge Cartridge(string code, byte nmi = 0)
    {
        var image = new NromImage();
        Convert.FromHexString(string.Concat(code.Where(character => !char.IsWhiteSpace(character)))).CopyTo(image.Bytes, 16);
        new byte[] { nmi, 0x80, 0, 0x80, nmi, 0x80 }.CopyTo(image.Bytes, 16 + 0x3FFA);
        return NromCartridge.FromINes(image.Bytes);
    }
}
