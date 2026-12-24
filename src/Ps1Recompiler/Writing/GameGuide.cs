using Ps1Recompiler.Discovery;
using Recompiler.Core;

namespace Ps1Recompiler;

public sealed record ProgramPart(string Scope, Compilation<ProgramMap, ProgramData> Compilation, WrittenProgram Written)
{
    public SourceNames Names { get; } = new(Compilation.Program, Compilation.Analysis);

    public string Name => Scope.PadLeft(1, '-');
}

public sealed class GameGuide(string title, string bootPath, string image, uint entry, IReadOnlyList<ProgramPart> parts)
{
    public IReadOnlyDictionary<string, string> Files()
    {
        return new Dictionary<string, string>
        {
            ["map.txt"] = Map(),
            ["routines.tsv"] = Table("Program\tAddress\tFile\tSteps\tLoops\tCalls\tCalledBy", Routines),
            ["transfers.tsv"] = Table("Program\tFrom\tInstruction\tTo\tKind", Transfers),
            ["fields.tsv"] = Table("Program\tAddress\tName\tBytes\tRead\tWritten\tFunctions", Fields),
            ["tables.tsv"] = Table("Program\tAddress\tStride\tBytes\tWritten\tFunctions", Tables),
            ["jumps.tsv"] = Table("Program\tTable\tInstruction\tFunction\tTargets", Jumps),
            ["rules.tsv"] = Table("Program\tInstruction\tRule\tField\tAmount\tTarget\tFunction\tFile", Rules)
        };
    }

    private string Map()
    {
        var regions = parts.SelectMany(part => part.Written.Functions).SelectMany(function => function.Regions).ToArray();
        var data = parts.Select(part => part.Compilation.Analysis).ToArray();
        var first = parts[0];
        return $"""
            {title}
            Platform PlayStation. Program {bootPath}. SHA-256 {image}

            {parts.Count} programs, {parts.Sum(part => part.Written.Functions.Count)} functions, {parts.Sum(part => part.Compilation.Program.Blocks.Count)} blocks, {regions.Count(region => region.Loops)} loops, {parts.Sum(part => part.Compilation.Program.Tables.Count)} jump tables
            {data.Sum(part => part.Groups.Count)} groups of related fields, {data.Sum(part => part.Loose.Count)} other fields, {data.Sum(part => part.Tables.Count)} indexed tables, {data.Sum(part => part.Updates.Count)} editable amounts

            Start in {first.Written.Functions.First(function => function.Address == first.Compilation.Program.FunctionOf(entry)).File}
            Recompiled/Functions/   one file per function of the original program
            Recompiled/Data/        names of functions and memory fields. Rename one and every use follows
            Recompiled/Rules/       amounts the game adds to or takes from one field
            Recompiled/LoadedNN/    programs the game loaded from the disc during the trace, same layout
            Runtime/                the console
            Host/                   window, sound, controls, mods

            routines.tsv   function, file, loops, how many calls it makes and gets
            transfers.tsv  who calls or jumps to whom
            fields.tsv     memory fields and the functions that use them
            tables.tsv     tables read with an index
            jumps.tsv      switch tables
            rules.tsv      amounts, with the target name for a mod DLL
            Contracts/     the mod interface shared by every console

            Program in the tables is - for the boot program or LoadedNN. Code the trace did not reach is
            compiled from memory while the game runs. Recompile with a longer --trace or an --input script
            that visits the place to get it as C#.

            A method runs until it returns the address of the next one. Function is the start of
            an original function, Loop starts a loop and Step continues after a call. cpu.Spend adds
            console time. cpu.MustLeave lets the console handle an interrupt inside a loop.

            Build  dotnet build Game.csproj -c Release
            Play   ./command.play.sh
            Test   dotnet run -c Release -- DISC --frames 3000 --shots FOLDER --input FILE

            """;
    }

    private IEnumerable<string> Routines(ProgramPart part)
    {
        var program = part.Compilation.Program;
        var written = part.Written;
        var calls = program.Blocks.Values.Where(block => block.Called is not null).ToArray();
        var made = calls.ToLookup(block => program.FunctionOf(block.Address));
        var received = calls.ToLookup(block => block.Called!.Value);
        return written.Functions.Select(function =>
            $"{function.Address:X8}\t{function.File}\t{function.Regions.Count}\t{function.Regions.Count(region => region.Loops)}\t{made[function.Address].Count()}\t{received[function.Address].Count()}");
    }

    private IEnumerable<string> Transfers(ProgramPart part)
    {
        var program = part.Compilation.Program;
        foreach (var block in program.Blocks.Values)
        {
            var from = program.FunctionOf(block.Address);
            if (block.Called is { } called)
            {
                yield return $"{from:X8}\t{block.End - 8:X8}\t{called:X8}\tcall";
            }

            foreach (var next in block.Successors.Where(next => block.Ending != Ending.Leave && program.Blocks.ContainsKey(next) && program.FunctionOf(next) != from))
            {
                yield return $"{from:X8}\t{block.End - 8:X8}\t{next:X8}\tjump";
            }
        }
    }

    private IEnumerable<string> Fields(ProgramPart part)
    {
        var data = part.Compilation.Analysis;
        var names = part.Names;
        return data.Groups.SelectMany(group => group.Fields).Concat(data.Loose).OrderBy(field => field.Address).Select(field =>
            $"{field.Address:X8}\t{names.Data(field.Address)}\t{field.Width}\t{field.Read}\t{field.Written}\t{Functions(field.Routines)}");
    }

    private IEnumerable<string> Tables(ProgramPart part)
    {
        var data = part.Compilation.Analysis;
        return data.Tables.Select(table => $"{table.Address:X8}\t{table.Stride}\t{table.Width}\t{table.Written}\t{Functions(table.Functions)}");
    }

    private IEnumerable<string> Jumps(ProgramPart part)
    {
        var program = part.Compilation.Program;
        return program.Tables.Select(table =>
            $"{table.Address:X8}\t{table.Instruction:X8}\t{program.FunctionOf(table.Instruction):X8}\t{string.Join(' ', table.Targets.Select(target => $"{target:X8}"))}");
    }

    private IEnumerable<string> Rules(ProgramPart part)
    {
        var program = part.Compilation.Program;
        var data = part.Compilation.Analysis;
        var written = part.Written;
        var names = part.Names;
        var files = written.Functions.ToDictionary(function => function.Address, function => function.File);
        return data.Updates.Select(update =>
        {
            var address = update.Change.Address;
            var function = program.FunctionOf(address);
            var name = written.Rules[address];
            return $"{address:X8}\t{name}\t{names.Data((uint)update.Load.Field!.Offset)}\t{update.Change.Delta}\t{string.Join(' ', written.Amounts.TargetsFor(name))}\t{function:X8}\t{files[function]}";
        });
    }

    private string Functions(IEnumerable<uint> addresses)
    {
        return string.Join(' ', addresses.Select(address => $"{address:X8}"));
    }

    private string Table(string header, Func<ProgramPart, IEnumerable<string>> rows)
    {
        return string.Join('\n', parts.SelectMany(part => rows(part).Select(row => $"{part.Name}\t{row}")).Prepend(header)) + "\n";
    }
}
