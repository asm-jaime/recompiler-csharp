using NesRecompiler.Runtime;

namespace NesRecompiler.Host;

public sealed class GameHost
{
    public int Run(string[] args, IRecompiledProgram program)
    {
        if (args.Length == 0)
        {
            Console.Error.WriteLine("Supply the original .nes image.");
            return 2;
        }
        try
        {
            var cartridge = NromCartridge.FromINes(File.ReadAllBytes(args[0]));
            var machine = new RecompiledMachine(cartridge);
            for (var step = 0; step < 100000; step++)
            {
                program.Step(machine);
            }
            Console.WriteLine($"PC={machine.ProgramCounter:X4} cycles={machine.Cycles} RAM[2]={machine.PeekZeroPage(2):X2}");
            return 0;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or NotSupportedException
            or InvalidOperationException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }
}
