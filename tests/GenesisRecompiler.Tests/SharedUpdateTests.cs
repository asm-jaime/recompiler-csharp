using GenesisRecompiler.Runtime;
using GenesisRecompiler.Tests.Programs;
using GenesisRecompiler.Writing;

namespace GenesisRecompiler.Tests;

public sealed class SharedUpdateTests
{
    [Test]
    public void genesis_profile_should_distinguish_the_conditional_test_from_a_skipped_or_executed_amount()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x200, 0x4A78, 0x9000, 0x6704, 0x5378, 0x9000, 0x4E75);
        var source = new RoutineSourceWriter().Write(new GenesisPipeline().Compile(rom.Bytes), "RecompiledProgram");
        var type = new InMemoryCompiler().Compile(source).GetType("RecompiledProgram", true)!;
        RecompiledMachine Run(ushort value)
        {
            var memory = new ProgramRuntimeMemory(rom.Bytes);
            var machine = new RecompiledMachine(memory) { Status = 0x2700, Profile = new InstructionProfile() };
            machine.AddressRegisters[7] = 0xFFFE00;
            machine.PushLong(0x100);
            memory.Write(machine, 0xFF9000, RecompiledSize.Word, value);
            type.GetMethod("Run")!.Invoke(Activator.CreateInstance(type, machine), [0x200u, 0x100u]);
            machine.RequireReturn(0x100);
            return machine;
        }

        // Act
        var stopped = Run(0);
        var advanced = Run(1);

        // Assert
        Assert.That(stopped.RuleVisits[0x206], Is.EqualTo(1));
        Assert.That(stopped.Profile!.Rules.Keys, Is.EqualTo(new[] { 0x204 }));
        Assert.That(advanced.RuleVisits[0x206], Is.EqualTo(2));
        Assert.That(advanced.Profile!.Rules.Keys, Is.EquivalentTo(new[] { 0x204, 0x206 }));
        Assert.That(advanced.Profile.Rules.Values, Is.All.EqualTo(0x206));
    }

    [Test]
    public void genesis_game_should_run_shared_updates_for_indexed_steps_and_word_countdowns()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x200, 0x207C, 0x00FF, 0x1000, 0x7203, 0x6116, 0x6604, 0x5230, 0x1000)
            .Words(0x210, 0x4A78, 0x9000, 0x6704, 0x5378, 0x9000, 0x4E75)
            .Words(0x220, 0x4A30, 0x1020, 0x4E75);
        var compilation = new GenesisPipeline().Compile(rom.Bytes);
        var writer = new RoutineSourceWriter();
        var source = writer.Write(compilation, "RecompiledProgram");
        var files = writer.WriteFiles(compilation, "RecompiledProgram");
        var reference = new ProgramComparison().Run(rom.Bytes);

        // Act
        var allowed = Run(rom.Bytes, source, 0, 0x100);
        var denied = Run(rom.Bytes, source, 2, 0);
        var inverted = Run(rom.Bytes, source.Replace("condition == 0", "condition != 0"), 2, 1);
        var doubled = Run(rom.Bytes, source.Replace("Amount => 1", "Amount => 2"), 0, 0x100);

        // Assert
        Assert.That(reference.Difference, Is.Null);
        Assert.That(allowed, Is.EqualTo((0, 255)));
        Assert.That(denied, Is.EqualTo((255, 0)));
        Assert.That(inverted, Is.EqualTo((0, 0)));
        Assert.That(doubled, Is.EqualTo((1, 254)));
        Assert.That(files.Keys.Count(path => path.StartsWith("Rules/")), Is.EqualTo(2));
    }

    private (int Position, int Remaining) Run(byte[] rom, string source, byte blocked, ushort timer)
    {
        var memory = new ProgramRuntimeMemory(rom);
        var machine = new RecompiledMachine(memory) { Status = 0x2700 };
        machine.AddressRegisters[7] = 0xFFFE00;
        machine.PushLong(0x100);
        memory.Write(machine, 0xFF1003, RecompiledSize.Byte, 255);
        memory.Write(machine, 0xFF1023, RecompiledSize.Byte, blocked);
        memory.Write(machine, 0xFF9000, RecompiledSize.Word, timer);
        var program = new InMemoryCompiler().Compile(source).GetType("RecompiledProgram", true)!;
        program.GetMethod("Run")!.Invoke(Activator.CreateInstance(program, machine), [0x200u, 0x100u]);
        machine.RequireReturn(0x100);
        return (memory.PeekWord(0xFF1002) & 255, memory.PeekWord(0xFF9000));
    }
}
