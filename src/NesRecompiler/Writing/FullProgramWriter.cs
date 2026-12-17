using NesRecompiler.Decoding;
using NesRecompiler.Runtime;

namespace NesRecompiler.Writing;

internal sealed class FullProgramWriter
{
    private readonly InstructionWriter operations = new();

    public string Write(NromCartridge cartridge)
    {
        var decoder = new InstructionDecoder(cartridge);
        var instructions = new List<Instruction>();
        var identifiers = new byte[256];
        var widths = new byte[256];
        for (var index = 0; index < identifiers.Length; index++)
        {
            var opcode = (byte)index;
            if (decoder.DecodeCopy(0, 0, new byte[] { opcode, 0, 0 }) is { } instruction)
            {
                instructions.Add(instruction);
                identifiers[opcode] = checked((byte)instructions.Count);
                widths[opcode] = (byte)(instruction.NextAddress - 1);
            }
        }

        var program = cartridge.ProgramRom.Span;
        var bindings = new byte[program.Length * 3];
        for (var offset = 0; offset < program.Length; offset++)
        {
            var opcode = program[offset];
            bindings[offset * 3] = identifiers[opcode];
            for (var index = 1; index <= widths[opcode] && offset + index < program.Length; index++)
            {
                bindings[offset * 3 + index] = program[offset + index];
            }
        }
        var methods = instructions.Select(instruction => $"Run_{instruction.Opcode:X2}");
        return $$"""
            using System;
            using NesRecompiler.Runtime;

            public sealed class RecompiledProgram : IRecompiledProgram
            {
                private readonly record struct Call(Action<RecompiledMachine, ushort> Run, ushort Operand);
                private readonly Call[] program;

                public RecompiledProgram()
                {
                    Action<RecompiledMachine, ushort>[] methods = [Halt, {{string.Join(", ", methods)}}];
                    var bindings = Convert.FromBase64String(System.Text.Encoding.ASCII.GetString("{{Convert.ToBase64String(bindings)}}"u8));
                    program = new Call[bindings.Length / 3];
                    for (var offset = 0; offset < program.Length; offset++)
                    {
                        var start = offset * 3;
                        var operand = (ushort)(bindings[start + 1] | (bindings[start + 2] << 8));
                        program[offset] = new Call(methods[bindings[start]], operand);
                    }
                }

                public void Step(RecompiledMachine machine)
                {
                    machine.RequireImage("{{cartridge.ImageSha256}}");
                    if (machine.TryEnterInterrupt())
                    {
                        return;
                    }
                    if (!machine.ExecutingProgramRom || (machine.ProgramCounter & 1023) >= 1022)
                    {
                        StepLive(machine);
                        return;
                    }
                    var call = program[machine.ProgramOffset(0)];
                    call.Run(machine, call.Operand);
                }

                private void Halt(RecompiledMachine machine, ushort operand)
                {
                    if (machine.ExecutingProgramRom)
                    {
                        throw machine.MissingInstruction();
                    }
                    throw new InvalidOperationException($"CPU halted on JAM ${machine.CodeByte(0):X2} at CPU ${machine.ProgramCounter:X4}.");
                }

                private void StepLive(RecompiledMachine machine)
                {
                    switch (machine.CodeByte(0))
                    {
            {{string.Join(Environment.NewLine, instructions.Select(LiveCase))}}
                        default: Halt(machine, 0); return;
                    }
                }

            {{string.Join(Environment.NewLine, instructions.Select(Method))}}
            }
            """;
    }

    private string LiveCase(Instruction instruction)
    {
        var operand = instruction.NextAddress switch
        {
            1 => "0",
            2 => "machine.CodeByte(1)",
            _ => "(ushort)(machine.CodeByte(1) | machine.CodeByte(2) << 8)"
        };
        return $"            case 0x{instruction.Opcode:X2}: Run_{instruction.Opcode:X2}(machine, {operand}); return;";
    }

    private string Method(Instruction instruction)
    {
        var operand = instruction.HighOffset switch
        {
            null => "(byte)operand",
            _ => "operand"
        };
        return $"    private void Run_{instruction.Opcode:X2}(RecompiledMachine machine, ushort operand) {{ {operations.Write(instruction, operand)} }}";
    }
}
