using GenesisRecompiler.Runtime;
using GenesisRecompiler.Tests.Programs;
using GenesisRecompiler.Writing;

namespace GenesisRecompiler.Tests;

public sealed class RegisterUpdateTests
{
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
