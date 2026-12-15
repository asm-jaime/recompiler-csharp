using System.Buffers.Binary;
using System.Reflection;
using System.Runtime.Loader;
using GenesisRecompiler;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NesRecompiler;
using NesRecompiler.Runtime;
using Recompiler.Core;

namespace SharedRecovery.Tests;

public sealed class UpdateTests
{
    [Test]
    public void shared_counter_loops_should_run_until_zero_wrap_at_register_width_and_reject_carry_or_external_exits()
    {
        // Arrange
        var decrement = Nes("ca d0 fd 60");
        var other = Nes("88 d0 fd 60", 0xA0);
        var increment = Nes("c8 d0 fd 60");
        var genesis = Genesis("5302 66fc 4e75");
        var wide = Genesis("5343 66fc 4e75");
        var withCarry = Nes("e9 01 d0 fc 60");
        var external = Nes("ca d0 01 60 60");
        var recovery = new CounterRecovery();

        // Act
        var loops = new[] { decrement, other, genesis, increment, wide }
            .Select(graph => recovery.Discover(graph).Single()).ToArray();
        var sources = loops.Select(loop => new CounterSource(loop).Write("Counter")).ToArray();
        Func<uint, uint> Iterations(string source, string type) => CompileCountdown(source + $$"""
            namespace Recovered
            {
                public sealed class Countdown
                {
                    public uint Update({{type}} value) => new Counter().Iterations(value);
                }
            }
            """, type);

        // Assert
        Assert.That(loops.Select(loop => loop.Change.Register), Is.EqualTo(new[] { "X", "Y", "D2", "Y", "D3" }));
        Assert.That(sources.Take(3).Distinct().Count(), Is.EqualTo(1));
        Assert.That(decrement.At(0x8000)!.WritesFlags, Is.EqualTo(ConditionFlag.Zero | ConditionFlag.Negative));
        Assert.That(loops.All(loop => loop.Change.ReadsFlags == ConditionFlag.None), Is.True);
        var run = Iterations(sources[0], "byte");
        Assert.That(run(3), Is.EqualTo(3));
        Assert.That(run(0), Is.EqualTo(256));
        Assert.That(Iterations(sources[3], "byte")(254), Is.EqualTo(2));
        Assert.That(Iterations(sources[4], "ushort")(0), Is.EqualTo(65536));
        Assert.That(recovery.Discover(withCarry), Is.Empty);
        Assert.That(recovery.Discover(external), Is.Empty);
    }

    [Test]
    public void shared_polling_should_stop_on_a_changed_value_or_tested_bit_and_preserve_read_order()
    {
        // Arrange
        var nes = Nes("ad 02 20 29 08 f0 f9 60");
        var genesis = Genesis("1039 00c0 0004 0800 0003 67f4 4e75");
        var changed = Nes("a5 12 c5 12 f0 fc 60");
        var cleared = Nes("a5 12 d0 fc 60");
        var wrongRegister = Genesis("1039 00c0 0004 0801 0003 67f4 4e75");
        var staleBit = Genesis("3039 00c0 0004 0800 0010 67f4 4e75");
        var wrongTarget = Nes("ad 02 20 29 08 f0 fc 60");
        var recovery = new PollingRecovery();

        // Act
        var loops = new[] { nes, genesis, changed, cleared }.Select(graph => recovery.Discover(graph).Single()).ToArray();
        var sources = loops.Select(loop => new PollingSource(loop).Write("Wait")).ToArray();
        var runs = sources.Select(source => Compile(source + """
            namespace Recovered
            {
                public sealed class Probe
                {
                    public byte Update(byte first, byte second)
                    {
                        byte reads = 0;
                        byte Read()
                        {
                            reads++;
                            return reads switch { 1 => first, 2 => second, _ => throw new System.Exception() };
                        }
                        var found = new Wait().ReadsUntilReady(Read, 2, 7);
                        if (found.HasValue && found.Value != reads)
                        {
                            throw new System.Exception();
                        }
                        return checked((byte)(found ?? 0));
                    }
                }
            }
            """, "Probe")).ToArray();

        // Assert
        Assert.That(sources[0], Is.EqualTo(sources[1]));
        Assert.That(loops.Select(loop => loop.Branch.Next), Is.EqualTo(new[] { 0x8007, 0x20C, 0x8006, 0x8004 }));
        foreach (var run in runs.Take(2))
        {
            Assert.That(run(1, 9), Is.EqualTo(2));
            Assert.That(run(8, 0), Is.EqualTo(1));
            Assert.That(run(1, 16), Is.Zero);
        }
        Assert.That(runs[2](7, 8), Is.EqualTo(2));
        Assert.That(runs[2](7, 7), Is.Zero);
        Assert.That(runs[3](7, 0), Is.EqualTo(2));
        Assert.That(runs[3](0, 7), Is.EqualTo(1));
        foreach (var graph in new[] { wrongRegister, staleBit, wrongTarget })
        {
            Assert.That(recovery.Discover(graph), Is.Empty);
        }
    }

    [Test]
    public void shared_choices_should_follow_the_saved_value_through_a_temporary_register_change()
    {
        // Arrange
        var nes = Nes("a5 20 f0 05 a9 04 4c 0b 80 a9 05 48 a9 0f 68 85 21 60");
        var genesis = Genesis("4a38 9000 6706 143c 0004 6004 143c 0005 1f02 143c 000f 141f 11c2 9001 4e75");
        var wrongSource = Genesis("4a38 9000 6706 143c 0004 6004 143c 0005 1f03 143c 000f 141f 11c2 9001 4e75");
        var overwritten = Nes("a5 20 f0 05 a9 04 4c 0b 80 a9 05 48 a9 0f 68 a9 00 85 21 60");
        var wrongSave = Nes("a5 20 f0 05 a9 04 4c 0b 80 a9 05 48 a9 0f 48 68 85 21 60");
        var recovery = new ChoiceRecovery();

        // Act
        var choices = new[] { nes, genesis }.Select(graph => recovery.Discover(graph).Single()).ToArray();
        var sources = choices.Select(choice => new ChoiceSource(choice).Write("Countdown")).ToArray();

        // Assert
        Assert.That(choices.Select(choice => choice.Store.Address), Is.EqualTo(new uint[] { 0x800F, 0x218 }));
        Assert.That(sources[0], Is.EqualTo(sources[1]));
        foreach (var source in sources)
        {
            var update = CompileCountdown(source, "byte");
            Assert.That(update(0), Is.EqualTo(5));
            Assert.That(update(1), Is.EqualTo(4));
        }
        foreach (var graph in new[] { wrongSource, overwritten, wrongSave })
        {
            Assert.That(recovery.Discover(graph), Is.Empty);
        }
    }

    [Test]
    public void shared_flow_should_separate_index_base_and_condition_flags_across_loads_arithmetic_and_stores()
    {
        // Arrange
        var nes = Nes("38 a2 02 bd 00 03 e6 20 69 05 85 20 60");
        var genesis = Genesis("207c 00ff 1000 323c 0002 5230 1000 11c1 9000 4e75");

        // Act
        var first = new DefinitionFlow(nes, 0x8000);
        var second = new DefinitionFlow(genesis, 0x200);

        // Assert
        Assert.That(first.Complete, Is.True);
        Assert.That(second.Complete, Is.True);
        Assert.That(first.IndexBefore(0x8003).Sources, Is.EquivalentTo(new[] { 0x8001 }));
        Assert.That(second.IndexBefore(0x20A).Sources, Is.EquivalentTo(new[] { 0x206 }));
        Assert.That(second.IndexBefore(0x20A).NeedsInput, Is.False);
        Assert.That(second.BaseBefore(0x20A).Sources, Is.EquivalentTo(new[] { 0x200 }));
        Assert.That(second.FlagBefore(0x206, ConditionFlag.Zero).NeedsInput, Is.True);
        Assert.That(first.FlagBefore(0x8008, ConditionFlag.Carry).Sources, Is.EquivalentTo(new[] { 0x8000 }));
        Assert.That(first.FlagBefore(0x8008, ConditionFlag.Negative).Sources, Is.EquivalentTo(new[] { 0x8006 }));
        Assert.That(first.FlagBefore(0x800C, ConditionFlag.Overflow).Sources, Is.EquivalentTo(new[] { 0x8008 }));
        Assert.That(first.FlagBefore(0x800C, ConditionFlag.Zero).Sources, Is.EquivalentTo(new[] { 0x8008 }));
        Assert.That(second.FlagBefore(0x212, ConditionFlag.Zero).Sources, Is.EquivalentTo(new[] { 0x20E }));
        Assert.That(second.FlagBefore(0x212, ConditionFlag.Carry).Sources, Is.EquivalentTo(new[] { 0x20E }));
        Assert.That(second.FlagBefore(0x212, ConditionFlag.Extend).Sources, Is.EquivalentTo(new[] { 0x20A }));
        Assert.That(nes.At(0x8008)!.ReadsFlags, Is.EqualTo(ConditionFlag.Carry));
        Assert.That(genesis.At(0x20A)!.ReadsFlags, Is.EqualTo(ConditionFlag.None));
    }

    [Test]
    public void definition_flow_should_match_stack_saves_across_balanced_calls_and_reject_mismatched_returns()
    {
        // Arrange
        var nes = Nes("a9 05 48 20 08 80 68 60 48 a9 09 68 60");
        var genesis = Genesis("343c 0005 3f02 6104 341f 4e75 3f02 343c 0009 341f 4e75");
        var corrupt = Nes("20 04 80 60 48 60");
        var stolen = Nes("48 20 06 80 68 60 68 60");
        var width = Genesis("3f02 241f 4e75");
        var overlap = Nes("48 8d 80 01 68 60");

        // Act
        var first = new DefinitionFlow(nes, 0x8000);
        var second = new DefinitionFlow(genesis, 0x200);

        // Assert
        Assert.That(first.Complete, Is.True);
        Assert.That(second.Complete, Is.True);
        Assert.That(first.StackBefore(0x8006).Sources, Is.EquivalentTo(new[] { 0x8002 }));
        Assert.That(first.StackBefore(0x800B).Sources, Is.EquivalentTo(new[] { 0x8008 }));
        Assert.That(second.StackBefore(0x208).Sources, Is.EquivalentTo(new[] { 0x204 }));
        Assert.That(second.StackBefore(0x212).Sources, Is.EquivalentTo(new[] { 0x20C }));
        Assert.That(first.StackBefore(0x8008).NeedsInput, Is.True);
        Assert.That(second.StackBefore(0x208).NeedsInput, Is.False);
        Assert.That(first.ZeroBefore(0x8003).Sources, Is.EquivalentTo(new[] { 0x8000 }));
        Assert.That(second.ZeroBefore(0x206).Sources, Is.EquivalentTo(new[] { 0x204 }));
        Assert.That(first.RegisterBefore(0x8003, "A", 8).Sources, Is.EquivalentTo(new[] { 0x8000 }));
        Assert.That(second.RegisterBefore(0x20A, "D2", 16).Sources, Is.EquivalentTo(new[] { 0x208 }));
        Assert.That(second.RegisterBefore(0x20A, "D2", 32).NeedsInput, Is.True);
        Assert.That(nes.At(0x8002)!.Accesses, Is.EqualTo(new[] { MemoryEffect.StackWrite }));
        Assert.That(genesis.At(0x208)!.Accesses, Is.EqualTo(new[] { MemoryEffect.StackRead }));
        Assert.That(new DefinitionFlow(corrupt, 0x8000).Complete, Is.False);
        Assert.That(new DefinitionFlow(stolen, 0x8000).Complete, Is.False);
        Assert.That(new DefinitionFlow(width, 0x200).Complete, Is.False);
        Assert.That(new DefinitionFlow(overlap, 0x8000).Complete, Is.False);
    }

    [Test]
    public void shared_choices_should_select_between_two_definitions_that_reach_one_store()
    {
        // Arrange
        var programs = new[]
        {
            Nes("a5 20 f0 05 a9 04 4c 0b 80 a9 05 85 21 60"),
            Genesis("4a38 9000 6706 143c 0004 6004 143c 0005 11c2 9001 4e75")
        };
        var wrongRegister = Genesis("4a38 9000 6706 143c 0004 6004 163c 0005 11c2 9001 4e75");
        var wrongWidth = Genesis("4a38 9000 6706 143c 0004 6004 143c 0005 31c2 9002 4e75");
        var differentExit = Nes("a5 20 f0 05 a9 04 4c 0d 80 a9 05 85 21 60");
        var device = Nes("a5 20 f0 05 a9 04 4c 0b 80 a9 05 8d 07 20 60");
        var recovery = new ChoiceRecovery();

        // Act
        var choices = programs.Select(graph => recovery.Discover(graph).Single()).ToArray();
        var sources = choices.Select(choice => new ChoiceSource(choice).Write("Countdown")).ToArray();

        // Assert
        Assert.That(sources[0], Is.EqualTo(sources[1]));
        Assert.That(choices.Select(choice => choice.Store.Address), Is.EqualTo(new uint[] { 0x800B, 0x210 }));
        foreach (var source in sources)
        {
            var rule = CompileCountdown(source, "byte");
            Assert.That(rule(0), Is.EqualTo(5));
            Assert.That(rule(1), Is.EqualTo(4));
            Assert.That(rule(255), Is.EqualTo(4));
            var edited = CompileCountdown(source.Replace("WhenZero => 5", "WhenZero => 7"), "byte");
            Assert.That(edited(0), Is.EqualTo(7));
            Assert.That(edited(1), Is.EqualTo(4));
        }
        foreach (var rejected in new[] { wrongRegister, wrongWidth, differentExit, device })
        {
            Assert.That(recovery.Discover(rejected), Is.Empty);
        }
    }

    [Test]
    public void flow_should_merge_reaching_definitions_across_branches_and_match_helper_returns_on_both_cpus()
    {
        // Arrange
        var nes = Nes("20 10 80 f0 05 a9 04 4c 0c 80 a9 05 85 21 60 ea a5 20 60");
        var genesis = Genesis("6114 6706 143c 0004 6004 143c 0005 11c2 9001 4e75 4e71 4a38 9000 4e75");
        var loop = Nes("a5 20 f0 05 a9 04 4c 02 80 85 21 60");
        var incomplete = Nes("a5 20 f0 03 a9 04 ea 85 21 60");

        // Act
        var first = new DefinitionFlow(nes, 0x8000);
        var second = new DefinitionFlow(genesis, 0x200);
        var repeated = new DefinitionFlow(loop, 0x8000);
        var partial = new DefinitionFlow(incomplete, 0x8000);

        // Assert
        Assert.That(first.RegisterBefore(0x800C, "A", 8).Sources, Is.EquivalentTo(new[] { 0x8005, 0x800A }));
        Assert.That(second.RegisterBefore(0x20E, "D2", 8).Sources, Is.EquivalentTo(new[] { 0x204, 0x20A }));
        Assert.That(second.RegisterBefore(0x20E, "D2", 32).NeedsInput, Is.True);
        Assert.That(first.ZeroBefore(0x8003).Sources, Is.EquivalentTo(new[] { 0x8010 }));
        Assert.That(second.ZeroBefore(0x202).Sources, Is.EquivalentTo(new[] { 0x216 }));
        Assert.That(first.Returns, Is.EquivalentTo(new[] { (0x8012u, 0x8003u) }));
        Assert.That(second.Returns, Is.EquivalentTo(new[] { (0x21Au, 0x202u) }));
        Assert.That(first.MemoryBefore(0x800E, nes.At(0x800C)!.Field!).Sources, Is.EquivalentTo(new[] { 0x800C }));
        Assert.That(second.MemoryBefore(0x212, genesis.At(0x20E)!.Field!).Sources, Is.EquivalentTo(new[] { 0x20E }));
        Assert.That(first.ZeroBefore(0x800E).Sources, Is.EquivalentTo(new[] { 0x8005, 0x800A }));
        Assert.That(second.ZeroBefore(0x212).Sources, Is.EquivalentTo(new[] { 0x20E }));
        Assert.That(repeated.RegisterBefore(0x8002, "A", 8).Sources, Is.EquivalentTo(new[] { 0x8000, 0x8004 }));
        Assert.That(repeated.RegisterBefore(0x8002, "A", 8).NeedsInput, Is.False);
        Assert.That(partial.RegisterBefore(0x8007, "A", 8).NeedsInput, Is.True);
        Assert.That(partial.Complete, Is.False);
    }

    [Test]
    public void shared_recovery_should_emit_the_same_typed_rule_for_6502_and_68000()
    {
        // Arrange
        var programs = new[]
        {
            Nes("20 09 80 d0 03 fe 00 03 60 bd 20 03 60"),
            Nes("20 49 80 d0 03 fe 40 04 60 bd 60 04 60", 0x40),
            Genesis("207c 00ff 1000 6108 6604 5230 1000 4e75 4a30 1020 4e75"),
            Genesis("267c 00ff 3000 6108 6604 5233 5020 4e75 4a33 5040 4e75", 0x240)
        };
        var recovery = new ConditionalUpdateRecovery();

        // Act
        var findings = programs.Select(program => recovery.Discover(program).Single()).ToArray();
        var rules = findings.Select(finding => new ConditionalUpdateSource(finding).Write("HorizontalStep")).ToArray();

        // Assert
        Assert.That(rules.Distinct().Count(), Is.EqualTo(1));
        Assert.That(findings.Select(item => item.Call!.Address), Is.EqualTo(new uint[] { 0x8000, 0x8040, 0x206, 0x246 }));
        Assert.That(findings.Select(item => item.Change.Address), Is.EqualTo(new uint[] { 0x8005, 0x8045, 0x20A, 0x24A }));
        Assert.That(findings.Select(item => item.Change.Field!.Index), Is.EqualTo(new[] { "X", "X", "D1", "D5" }));
        foreach (var rule in rules)
        {
            var run = Compile(rule, "HorizontalStep");
            Assert.That(run(12, 0), Is.EqualTo(13));
            Assert.That(run(12, 1), Is.EqualTo(12));
            Assert.That(run(255, 0), Is.Zero);
            Assert.That(run(255, 255), Is.EqualTo(255));
            var changed = Compile(rule.Replace("condition == 0", "condition != 0"), "HorizontalStep");
            Assert.That(changed(12, 0), Is.EqualTo(12));
            Assert.That(changed(12, 1), Is.EqualTo(13));
        }
    }

    [Test]
    public void shared_countdown_should_use_one_value_when_the_test_and_update_share_storage()
    {
        // Arrange
        var programs = new[]
        {
            Nes("a5 22 f0 02 c6 22 60"),
            Genesis("4a38 9000 6704 5338 9000 4e75"),
            Genesis("4a78 9000 6704 5378 9000 4e75"),
            Genesis("4ab8 9000 6704 53b8 9000 4e75")
        };
        var misaligned = Genesis("4a78 9001 6704 5378 9001 4e75");
        var recovery = new ConditionalUpdateRecovery();

        // Act
        var findings = programs.Select(program => recovery.Discover(program).Single()).ToArray();
        var sources = findings.Select(finding => new ConditionalUpdateSource(finding).Write("Countdown")).ToArray();

        // Assert
        Assert.That(recovery.Discover(misaligned), Is.Empty);
        Assert.That(findings.Select(item => item.Call), Is.All.Null);
        Assert.That(findings.Select(item => item.Change.Field!.Alignment), Is.EqualTo(new[] { 1, 1, 2, 2 }));
        Assert.That(findings.Select(item => item.Change.Field!.Order), Is.EqualTo(new[]
        {
            ByteOrder.LittleEndian, ByteOrder.BigEndian, ByteOrder.BigEndian, ByteOrder.BigEndian
        }));
        Assert.That(sources[0], Is.EqualTo(sources[1]));
        var types = new[] { "byte", "byte", "ushort", "uint" };
        var largest = new uint[] { 255, 255, 65535, uint.MaxValue };
        for (var index = 0; index < sources.Length; index++)
        {
            var count = CompileCountdown(sources[index], types[index]);
            Assert.That(count(0), Is.Zero);
            Assert.That(count(1), Is.Zero);
            Assert.That(count(largest[index]), Is.EqualTo(largest[index] - 1));
            var edited = CompileCountdown(sources[index].Replace("condition != 0", "condition == 0"), types[index]);
            Assert.That(edited(0), Is.EqualTo(largest[index]));
            Assert.That(edited(1), Is.EqualTo(1));
        }
    }

    private Func<uint, uint> CompileCountdown(string source, string type)
    {
        var caller = $$"""
            public sealed class Caller
            {
                public uint Tick(uint remaining) => new Recovered.Countdown().Update(({{type}})remaining);
            }
            """;
        var references = new[] { typeof(object).Assembly, Assembly.Load("System.Runtime") }
            .Select(assembly => MetadataReference.CreateFromFile(assembly.Location));
        var compilation = CSharpCompilation.Create("Timer",
            [CSharpSyntaxTree.ParseText(source), CSharpSyntaxTree.ParseText(caller)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, checkOverflow: true));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.That(result.Success, Is.True, string.Join(Environment.NewLine, result.Diagnostics));
        var context = new AssemblyLoadContext(Guid.NewGuid().ToString(), isCollectible: true);
        stream.Position = 0;
        var observer = context.LoadFromStream(stream).GetType("Caller", true)!;
        var update = observer.GetMethod("Tick")!.CreateDelegate<Func<uint, uint>>(Activator.CreateInstance(observer));
        context.Unload();
        return update;
    }

    [Test]
    public void shared_register_updates_should_require_the_same_field_width_register_and_carry()
    {
        // Arrange
        var nes = Nes("a5 28 38 e9 01 85 28 60");
        var genesis = Genesis("1438 9000 5302 11c2 9000 4e75");
        var word = Genesis("3638 9000 5043 31c3 9000 4e75");
        var unrelated = new[]
        {
            Nes("a5 28 18 e9 01 85 28 60"),
            Nes("a5 28 38 69 01 85 28 60"),
            Nes("a5 28 18 69 01 85 29 60"),
            Genesis("1438 9000 5301 11c2 9000 4e75"),
            Genesis("1438 9000 5302 11c2 9001 4e75"),
            Genesis("1438 9000 5342 11c2 9000 4e75"),
            Genesis("1438 9000 5302 11c1 9000 4e75")
        };
        var recovery = new RegisterUpdateRecovery();

        // Act
        var updates = new[] { nes, genesis, word }.Select(graph => recovery.Discover(graph).Single()).ToArray();
        var sources = updates.Select(update => new RegisterUpdateSource(update).Write("Countdown")).ToArray();

        // Assert
        Assert.That(unrelated.SelectMany(recovery.Discover), Is.Empty);
        Assert.That(updates.Select(update => update.Change.Register), Is.EqualTo(new[] { "A", "D2", "D3" }));
        Assert.That(updates.Select(update => update.Change.Delta), Is.EqualTo(new[] { -1, -1, 8 }));
        Assert.That(sources[0], Is.EqualTo(sources[1]));
        foreach (var source in sources.Take(2))
        {
            var run = CompileCountdown(source, "byte");
            Assert.That(run(0), Is.EqualTo(255));
            Assert.That(run(17), Is.EqualTo(16));
            var edited = CompileCountdown(source.Replace("Amount => 1", "Amount => 4"), "byte");
            Assert.That(edited(1), Is.EqualTo(253));
        }
        Assert.That(CompileCountdown(sources[2], "ushort")(65535), Is.EqualTo(7));
    }

    [Test]
    public void amount_bindings_should_survive_relocation_and_change_portable_rules_on_both_targets()
    {
        // Arrange
        var examples = new[]
        {
            Nes("a5 28 38 e9 01 85 28 60"),
            Nes("a5 28 38 e9 01 85 28 60", 0x40),
            Genesis("1438 9000 5302 11c2 9000 4e75"),
            Genesis("1638 9000 5303 11c3 9000 4e75", 0x280)
        };
        var targets = new List<string>();
        var results = new List<byte>();

        // Act
        foreach (var graph in examples)
        {
            var update = new RegisterUpdateRecovery().Discover(graph).Single();
            var name = $"Change_{update.Change.Address:X}";
            var bindings = new AmountBindings();
            bindings.Add(update, name);
            var code = new RegisterUpdateSource(update).Write(name) + bindings.Write() + $$"""
                namespace Recovered
                {
                    public sealed class Probe
                    {
                        public byte Update(byte value, byte extra)
                        {
                            var rules = new AmountRules();
                            rules.Bind((target, original, maximum) =>
                            {
                                if (target != rules.Targets[0] || original != 1 || maximum != 255)
                                {
                                    throw new System.InvalidOperationException();
                                }
                                return original + extra;
                            });
                            return rules.{{name}}.Update(value);
                        }
                    }
                }
                """;
            targets.Add(bindings.Targets.Single());
            results.Add(Compile(code, "Probe")(2, 3));
        }

        // Assert
        Assert.That(results, Is.EqualTo(new byte[] { 254, 254, 254, 254 }));
        Assert.That(targets[0], Is.EqualTo(targets[1]));
        Assert.That(targets[2], Is.EqualTo(targets[3]));
        Assert.That(targets[0], Is.Not.EqualTo(targets[2]));
        Assert.That(targets.All(target => target.EndsWith("/1")), Is.True);
    }

    private EffectGraph Nes(string code, int start = 0)
    {
        var image = new byte[16 + 0x4000];
        "NES\x1A"u8.CopyTo(image);
        image[4] = 1;
        Convert.FromHexString(code.Replace(" ", "")).CopyTo(image, 16 + start);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 0x3FFC), (ushort)(0x8000 + start));
        var decoded = new NesPipeline().Compile(NromCartridge.FromINes(image));
        return new NesEffects().Lift(decoded.Instructions);
    }

    private EffectGraph Genesis(string code, int start = 0x200)
    {
        var image = new byte[0x400];
        BinaryPrimitives.WriteInt32BigEndian(image.AsSpan(4), start);
        Convert.FromHexString(code.Replace(" ", "")).CopyTo(image, start);
        var decoded = new GenesisPipeline().Compile(image);
        return new GenesisEffects().Lift(decoded.Program);
    }

    private Func<byte, byte, byte> Compile(string source, string name)
    {
        var references = new[] { typeof(object).Assembly, Assembly.Load("System.Runtime") }
            .Select(assembly => MetadataReference.CreateFromFile(assembly.Location));
        var compilation = CSharpCompilation.Create("Rule", [CSharpSyntaxTree.ParseText(source)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, checkOverflow: true));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.That(result.Success, Is.True, string.Join(Environment.NewLine, result.Diagnostics));
        var context = new AssemblyLoadContext(Guid.NewGuid().ToString(), isCollectible: true);
        stream.Position = 0;
        var type = context.LoadFromStream(stream).GetType("Recovered." + name, true)!;
        var update = type.GetMethod("Update")!.CreateDelegate<Func<byte, byte, byte>>(Activator.CreateInstance(type));
        context.Unload();
        return update;
    }
}
