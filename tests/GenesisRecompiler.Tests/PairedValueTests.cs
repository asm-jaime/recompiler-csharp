using GenesisRecompiler.Runtime;
using GenesisRecompiler.Tests.Programs;
using GenesisRecompiler.Writing;

namespace GenesisRecompiler.Tests;

public sealed class PairedValueTests
{
    [Test]
    public void genesis_paired_value_should_apply_one_typed_replacement_to_both_fields_and_preserve_upper_bits()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x200, 0x243C, 0x1234, 0x5678, 0x143C, 5, 0x11C2, 0x9000, 0x11C2, 0x9010, 0x4E75);
        var source = new RoutineSourceWriter().Write(new GenesisPipeline().Compile(rom.Bytes), "RecompiledProgram");
        var memory = new ProgramRuntimeMemory(rom.Bytes);
        var machine = new RecompiledMachine(memory) { Status = 0x2700 };
        machine.AddressRegisters[7] = 0xFFFE00;
        machine.PushLong(0x100);
        var type = new InMemoryCompiler().Compile(source).GetType("RecompiledProgram", true)!;
        var program = (IRecompiledProgram)Activator.CreateInstance(type, machine)!;
        var calls = new List<(string, uint, uint)>();
        program.BindAmounts((target, original, maximum) =>
        {
            calls.Add((target, original, maximum));
            return 9;
        });

        // Act
        program.Run(0x200, 0x100);
        machine.RequireReturn(0x100);
        var reference = new ProgramComparison().Run(rom.Bytes);

        // Assert
        Assert.That(reference.Difference, Is.Null);
        Assert.That(calls, Is.EqualTo(new[] { ("pair.ram-FF9000-FF9010.u8.value-5/1", 5u, 255u) }));
        Assert.That(machine.DataRegisters[2], Is.EqualTo(0x12345609));
        Assert.That(memory.PeekWord(0xFF9000), Is.EqualTo(0x0900));
        Assert.That(memory.PeekWord(0xFF9010), Is.EqualTo(0x0900));
        Assert.That(machine.RuleVisits[0x206], Is.EqualTo(1));
    }
}
