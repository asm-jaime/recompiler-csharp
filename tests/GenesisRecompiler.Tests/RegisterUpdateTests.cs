using GenesisRecompiler.Runtime;
using GenesisRecompiler.Tests.Programs;
using GenesisRecompiler.Writing;

namespace GenesisRecompiler.Tests;

public sealed class RegisterUpdateTests
{
    [Test]
    public void genesis_counter_should_update_only_the_low_word_and_use_a_live_branch_after_the_edit()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x200, 0x263C, 0x1234, 0x0004, 0x5343, 0x66FC, 0x4E75);
        var source = new RoutineSourceWriter().Write(new GenesisPipeline().Compile(rom.Bytes), "RecompiledProgram");
        (uint Value, long Calls, long Branches) Run(string code)
        {
            var machine = new RecompiledMachine(new ProgramRuntimeMemory(rom.Bytes))
            {
                Status = 0x2700,
                Profile = new InstructionProfile()
            };
            machine.AddressRegisters[7] = 0xFFFE00;
            machine.PushLong(0x100);
            var program = new InMemoryCompiler().Compile(code).GetType("RecompiledProgram", true)!;
            program.GetMethod("Run")!.Invoke(Activator.CreateInstance(program, machine), [0x200u, 0x100u]);
            machine.RequireReturn(0x100);
            return (machine.DataRegisters[3], machine.RuleVisits.GetValueOrDefault(0x206u), machine.Profile.Visits[0x208]);
        }

        // Act
        var reference = new ProgramComparison().Run(rom.Bytes);
        var original = Run(source);
        var faster = Run(source.Replace("value - 1", "value - 2"));
        var early = Run(source.Replace("=> !reachedZero;", "=> reachedZero;"));

        // Assert
        Assert.That(reference.Difference, Is.Null);
        Assert.That(original, Is.EqualTo((0x12340000u, 8L, 4L)));
        Assert.That(faster, Is.EqualTo((0x12340000u, 4L, 2L)));
        Assert.That(early, Is.EqualTo((0x12340003u, 2L, 1L)));
    }

    [Test]
    public void genesis_polling_should_test_the_recovered_bit_after_each_live_read_and_resume_with_live_flags()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x200, 0x3239, 0x00C0, 0x0004, 0x0801, 0x0003, 0x67F4, 0x4E75);
        var compilation = new GenesisPipeline().Compile(rom.Bytes);
        var source = new RoutineSourceWriter().Write(compilation, "RecompiledProgram");
        (uint Value, long Visits, uint[] Steps) Run(string code, bool changeStatus = false)
        {
            var port = new ChangingPort(changeStatus);
            var memory = new GenesisMemory(rom.Bytes, new byte[65536], port);
            var machine = new RecompiledMachine(memory) { Status = 0x2700, Devices = port };
            machine.DataRegisters[1] = 0xABCD0000;
            machine.AddressRegisters[7] = 0xFFFE00;
            machine.PushLong(0x100);
            var program = new InMemoryCompiler().Compile(code).GetType("RecompiledProgram", true)!;
            program.GetMethod("Run")!.Invoke(Activator.CreateInstance(program, machine), [0x200u, 0x100u]);
            machine.RequireReturn(0x100);
            return (machine.DataRegisters[1], machine.RuleVisits.GetValueOrDefault(0x20Au), port.Steps.ToArray());
        }

        // Act
        var original = Run(source);
        var edited = Run(source.Replace("Bit => 3", "Bit => 4"));
        var resumed = Run(source, true);

        // Assert
        Assert.That(original.Visits, Is.EqualTo(4));
        Assert.That(original.Steps, Is.EqualTo(new[] { 0x200, 0x206, 0x20A, 0x200, 0x206, 0x20A, 0x20C }));
        Assert.That(original.Value, Is.EqualTo(0xABCD0008u));
        Assert.That(edited.Steps, Is.EqualTo(new[] { 0x200, 0x206, 0x20A, 0x20C }));
        Assert.That(edited.Value, Is.EqualTo(0xABCD0010u));
        Assert.That(resumed.Steps, Is.EqualTo(edited.Steps));
        Assert.That(resumed.Visits, Is.EqualTo(2));
    }

    private sealed class ChangingPort(bool changeStatus) : IRecompiledDevices
    {
        private readonly Queue<uint> values = new([16, 8]);
        public List<uint> Steps { get; } = [];

        public void Instruction(RecompiledMachine machine, uint address)
        {
            Steps.Add(address);
            if (address == 0x20A && changeStatus)
            {
                machine.Status = 0x2700;
            }
        }

        public uint Read(RecompiledMachine machine, uint address, RecompiledSize size)
        {
            Assert.That((address, size), Is.EqualTo((0xC00004u, RecompiledSize.Word)));
            return values.Dequeue();
        }

        public void Write(RecompiledMachine machine, uint address, RecompiledSize size, uint value)
        {
            throw new InvalidOperationException();
        }
    }

    [Test]
    public void genesis_choice_should_execute_the_shared_predicate_and_only_the_selected_value()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x200, 0x4A38, 0x9000, 0x6606, 0x143C, 0x0004, 0x6004, 0x143C, 0x0005, 0x11C2, 0x9001, 0x4E75);
        var compilation = new GenesisPipeline().Compile(rom.Bytes);
        var source = new RoutineSourceWriter().Write(compilation, "RecompiledProgram");
        var reference = new ProgramComparison().Run(rom.Bytes);
        (int Stored, uint Register, long Calls) Run(string code, byte input)
        {
            var memory = new ProgramRuntimeMemory(rom.Bytes);
            var machine = new RecompiledMachine(memory) { Status = 0x2700 };
            machine.AddressRegisters[7] = 0xFFFE00;
            machine.DataRegisters[2] = 0x11223344;
            machine.PushLong(0x100);
            memory.Write(machine, 0xFF9000, RecompiledSize.Byte, input);
            var program = new InMemoryCompiler().Compile(code).GetType("RecompiledProgram", true)!;
            program.GetMethod("Run")!.Invoke(Activator.CreateInstance(program, machine), [0x200u, 0x100u]);
            machine.RequireReturn(0x100);
            return (memory.PeekWord(0xFF9000), machine.DataRegisters[2], machine.RuleVisits.GetValueOrDefault(0x204u));
        }

        // Act
        var zero = Run(source, 0);
        var nonzero = Run(source, 1);
        var changed = Run(source.Replace("WhenNonzero => 5", "WhenNonzero => 7"), 1);
        var reversed = Run(source.Replace("bool zero) => zero;", "bool zero) => !zero;"), 0);

        // Assert
        Assert.That(reference.Difference, Is.Null);
        Assert.That(zero, Is.EqualTo((4, 0x11223304u, 2L)));
        Assert.That(nonzero, Is.EqualTo((0x105, 0x11223305u, 2L)));
        Assert.That(changed, Is.EqualTo((0x107, 0x11223307u, 2L)));
        Assert.That(reversed, Is.EqualTo((5, 0x11223305u, 2L)));
    }

    [Test]
    public void generated_updates_should_report_typed_live_values_once_before_the_later_store()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x200, 0x3638, 0x9000, 0x5043, 0x31C3, 0x9000, 0x4E75);
        var compilation = new GenesisPipeline().Compile(rom.Bytes);
        var source = new RoutineSourceWriter().Write(compilation, "RecompiledProgram") + """

            public sealed class Observer
            {
                public void Run(RecompiledMachine machine, Action<ushort, ushort> observe, Func<uint, uint> adjust)
                {
                    var program = new RecompiledProgram(machine);
                    var rule = program.Amounts.Update_000204;
                    rule.ModifyAmount = adjust;
                    rule.Calculated += change => observe(change.Before, change.After);
                    program.Run(0x200, 0x100);
                }
            }
            """;
        var memory = new ProgramRuntimeMemory(rom.Bytes);
        var machine = new RecompiledMachine(memory) { Status = 0x2700 };
        machine.AddressRegisters[7] = 0xFFFE00;
        machine.PushLong(0x100);
        memory.Write(machine, 0xFF9000, RecompiledSize.Word, 65534);
        var events = new List<(int Before, int After, int Stored)>();
        Action<ushort, ushort> observe = (before, after) => events.Add((before, after, memory.PeekWord(0xFF9000)));
        var calls = 0;
        Func<uint, uint> adjust = amount => amount + (uint)++calls;

        // Act
        var observer = new InMemoryCompiler().Compile(source).GetType("Observer", true)!;
        observer.GetMethod("Run")!.Invoke(Activator.CreateInstance(observer), [machine, observe, adjust]);
        machine.RequireReturn(0x100);

        // Assert
        Assert.That(calls, Is.EqualTo(1));
        Assert.That(events, Is.EqualTo(new[] { (65534, 7, 65534) }));
        Assert.That(memory.PeekWord(0xFF9000), Is.EqualTo(7));
    }

    [Test]
    public void register_update_should_run_the_portable_method_and_preserve_high_register_bits()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x200, 0x243C, 0x1122, 0x3344, 0x1438, 0x9000, 0x5302, 0x11C2, 0x9000, 0x4E75);
        var compilation = new GenesisPipeline().Compile(rom.Bytes);
        var source = new RoutineSourceWriter().Write(compilation, "RecompiledProgram");
        var reference = new ProgramComparison().Run(rom.Bytes);
        (uint Register, int Memory, ushort Flags) Run(string code)
        {
            var memory = new ProgramRuntimeMemory(rom.Bytes);
            var machine = new RecompiledMachine(memory) { Status = 0x2700 };
            machine.AddressRegisters[7] = 0xFFFE00;
            machine.PushLong(0x100);
            var program = new InMemoryCompiler().Compile(code).GetType("RecompiledProgram", true)!;
            program.GetMethod("Run")!.Invoke(Activator.CreateInstance(program, machine), [0x200u, 0x100u]);
            machine.RequireReturn(0x100);
            return (machine.DataRegisters[2], memory.PeekWord(0xFF9000), machine.Status);
        }

        // Act
        var original = Run(source);
        var edited = Run(source.Replace("value - Amount", "value - 3"));

        // Assert
        Assert.That(reference.Difference, Is.Null);
        Assert.That(original, Is.EqualTo((0x112233FFu, 0xFF00, 0x2718)));
        Assert.That(edited, Is.EqualTo((0x112233FDu, 0xFD00, 0x2718)));
    }
}
