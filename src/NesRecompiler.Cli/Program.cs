using NesRecompiler;
using NesRecompiler.Runtime;

if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: NesRecompiler.Cli image.nes output-directory [hex-entry ...]");
    return 2;
}

try
{
    var cartridge = NromCartridge.FromINes(File.ReadAllBytes(args[0]));
    var output = Path.GetFullPath(args[1]);
    if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
    {
        throw new IOException($"Output directory must be empty to preserve edits. Choose another directory: {output}");
    }

    var entries = args.Skip(2).Select(value => Convert.ToUInt16(value, 16));
    var compilation = new NesPipeline().CompileGame(cartridge, entries);
    Directory.CreateDirectory(output);
    File.WriteAllText(Path.Combine(output, ".gitignore"), "*\n");
    var templates = Path.Combine(AppContext.BaseDirectory, "Templates");
    foreach (var file in Directory.EnumerateFiles(templates, "*.cs", SearchOption.AllDirectories))
    {
        var target = Path.Combine(output, Path.GetRelativePath(templates, file));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(file, target);
    }
    foreach (var command in Directory.EnumerateFiles(templates, "command.*"))
    {
        var target = Path.Combine(output, Path.GetFileName(command));
        File.Copy(command, target);
        if (!OperatingSystem.IsWindows() && Path.GetExtension(target) == ".sh")
        {
            File.SetUnixFileMode(target, File.GetUnixFileMode(target) | UnixFileMode.UserExecute);
        }
    }
    File.WriteAllText(Path.Combine(output, "Game.csproj"), """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net10.0</TargetFramework>
            <OutputType>Exe</OutputType>
            <ImplicitUsings>enable</ImplicitUsings>
            <Nullable>enable</Nullable>
          </PropertyGroup>
        </Project>
        """);
    File.WriteAllText(Path.Combine(output, "Program.cs"), $$"""
        using NesRecompiler.Host;

        return new GameHost().Run(args, new RecompiledProgram(), "{{cartridge.ImageSha256}}");
        """);
    File.WriteAllText(Path.Combine(output, "RecompiledProgram.cs"), compilation.Source);
    var addressColumn = cartridge.UsesMmc3 switch
    {
        true => "OffsetIn8KiBBank",
        false => "CPU"
    };
    var map = compilation.Instructions.OrderBy(i => i.ProgramOffset)
        .Select(i => $"{i.Address:X4}\t{i.ProgramOffset:X4}\t{i.OperandOffset:X4}\t{i.HighOffset:X4}\t{i.Operation}\t{i.Mode}\t{i.Operand:X4}");
    File.WriteAllLines(Path.Combine(output, "instructions.tsv"),
        map.Prepend($"{addressColumn}\tPRG\tOperandPRG\tHighPRG\tOperation\tMode\tOperand"));
    Console.WriteLine($"Generated {compilation.Instructions.Count} instructions in {output}");
    Console.WriteLine($"Image SHA-256 {cartridge.ImageSha256}");
    return 0;
}
catch (Exception error) when (error is IOException or InvalidDataException or NotSupportedException
    or FormatException or OverflowException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
