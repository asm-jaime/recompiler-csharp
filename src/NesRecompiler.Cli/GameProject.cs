using NesRecompiler.Host;
using NesRecompiler.Runtime;

namespace NesRecompiler.Cli;

internal sealed class GameProject(bool full, bool ntsc)
{
    public void Write(string output, byte[]? selectedImage, NromCartridge cartridge, CartridgeLayout? layout,
        Dictionary<string, string> files)
    {
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, ".gitignore"), "*\n");
        if (selectedImage is not null)
        {
            File.WriteAllBytes(Path.Combine(output, "rom.nes"), selectedImage);
        }
        new GraphicsResources().Export(Path.Combine(output, "resources"), cartridge);
        Directory.CreateDirectory(Path.Combine(output, "Contracts"));
        File.Copy(typeof(Retro.Modding.Modifier).Assembly.Location, Path.Combine(output, "Contracts", "Retro.Modding.dll"));
        if (full)
        {
            File.Copy(typeof(NromCartridge).Assembly.Location, Path.Combine(output, "Contracts", "NesRecompiler.Runtime.dll"));
        }
        var templates = Path.Combine(AppContext.BaseDirectory, "Templates");
        File.Copy(Path.Combine(templates, "gameplay-mods.txt"), Path.Combine(output, "gameplay-mods.txt"));
        foreach (var file in Directory.EnumerateFiles(templates, "*.cs", SearchOption.AllDirectories))
        {
            if (Path.GetFileName(file) == "VideoTransfer.cs" && !files.ContainsKey("ram-video.tsv"))
            {
                continue;
            }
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
              <ItemGroup Condition="Exists('Contracts/NesRecompiler.Runtime.dll') and '$(BuildRuntimeFromSource)' != 'true'">
                <Compile Remove="Runtime/**/*.cs" />
                <Reference Include="NesRecompiler.Runtime" HintPath="Contracts/NesRecompiler.Runtime.dll" />
              </ItemGroup>
              <ItemGroup>
                <Compile Remove="Facts/**/*.cs;Gameplay/**/*.cs;Contracts/**/*.cs" />
                <Reference Include="Retro.Modding" HintPath="Contracts/Retro.Modding.dll" />
                <None Update="instructions.tsv" CopyToOutputDirectory="PreserveNewest" />
                <None Update="resources/graphics/**/*.png;resources/palettes/*.txt;resources/graphics.txt;resources/index.html;resources/graphics/*.tsv"
                      CopyToPublishDirectory="PreserveNewest" />
              </ItemGroup>
            </Project>
            """);
        var hostOptions = new List<string>();
        if (layout is not null)
        {
            hostOptions.Add($"layout: new NesRecompiler.Runtime.CartridgeLayout({layout.HeaderSize}, " +
                $"{layout.ProgramSize}, {layout.CharacterSize}, {layout.Mapper}, {layout.Submapper}, " +
                $"{layout.ProgramRamSize}, {layout.CharacterRamSize}, {layout.Flags}, {layout.FooterSize})");
        }
        if (ntsc)
        {
            hostOptions.Add("ntsc: true");
        }
        File.WriteAllText(Path.Combine(output, "Program.cs"), $$"""
            using NesRecompiler.Host;

            return new GameHost({{string.Join(", ", hostOptions)}}).Run(args, new RecompiledProgram(), "{{cartridge.ImageSha256}}");
            """);
        files.TryAdd("editing.txt", """
            Read map.txt first. It summarizes this Dendy trace. For static projects regenerate
            into an empty folder with --trace FRAMES and input changes to collect runtime evidence.
            Use hexadecimal addresses and PRG offsets. Counts and frame numbers are decimal.

            Recovered decisions
              See Contracts/README.txt for typed DLLs and the independent Extra project when available.
              recovery.tsv groups discovery visits by PC and mapped bytes. Compare with --coverage after building.
              Open Rules/README.txt when present. Game.csproj builds the C# under Rules/.
              Use --coverage FILE during recording to list executed rules. Pass --break-rule "NAME"
              on another recording to stop before a rule. Use its exact Rule column, including spaces.
              Breakpoints and write watches show edit= for instructions with a rule.
              Back up any rule before editing it. Rebuild after changes or after undo.
              For a separate DLL, see Gameplay/README.txt when available. Decisions.cs is explanatory.
              Copy Gameplay/ to a new sibling for your mod and edit Rule.cs there.
              If movement.tsv exists, compare proposals and stores for one slot, then find
              its later uploads in drawing.tsv. A slot can be reused. Read Views.cs at
              the hook and confirm input responses on a second replay before naming roles.
              The game excludes Gameplay/ from its build. See decisions.tsv for live hooks
              and original sources. branches.tsv marks unobserved branch destinations.
              To keep confirmed names, copy names.json outside the project, edit the values
              using distinct PascalCase identifiers, and pass --names FILE before --trace
              on regeneration with the same image. Keep the original keys. Review your
              separate mod before porting its edits. Recovery covers selected patterns only.

            Find an edit
              1. Pick a button response in input.tsv or a coordinate in sprites.tsv.
                 A difference can be indirect. Check the frame, slot and source at another moment.
              2. Look up the RAM byte in fields.tsv. WritersPRG and ReadersPRG give offset:count.
                 Indexed and indirect accesses use the effective address. Interrupt pushes are
                 labeled interrupt. Data reads exclude dummy reads. RMW records both writes.
              3. Match PRG in instructions.tsv. Source gives file:line as generated.
                 After edits, use Method and the case label. See routines.tsv for roles.
                 objects.tsv lists regularly spaced fields touched in observed backward loops.
                 relations.tsv counts shrinking byte distances and equality coincidences.
                 phases.tsv lists changes in executed methods and coincident state changes.
                 Treat these patterns as candidates. Unseen paths can behave differently.

            From this directory, build with dotnet build Game.csproj -c Release.
            Use dotnet bin/Release/net10.0/Game.dll rom.nes followed by one of these examples.
              --play --input-log pads.txt
              --play --subor --input-log keys.txt
              --record keyboard 480 1=00,00,- 180=00,00,F2 195=00,00,-
              --record before 200 --input pads.txt --no-mods
              --record watch 200 --input pads.txt --frames 50-60 --watch-write 0311
              --record stop 200 --input pads.txt --frames 50-60 --break 00049 --ram 0300-0311
              --record first 200 --input pads.txt --save-state 100 checkpoint.txt
              --record rest 200 --load-state checkpoint.txt 140=80 150=00
            Substitute your image, final frame and addresses. Input lines are frame=P1 or
            frame=P1,P2 in hex button masks. Pass --input pads.txt to --trace FRAMES too.
            Press F11 for a soft reset. A separate frame=reset line resets after that
            frame and keeps the current input. It can share a frame with a pad change.
            For a Subor keyboard use frame=P1,P2,F2+C for simultaneous keys or
            frame=P1,P2,- to release all keys. Omitting the third field disconnects it.
            --play --subor redirects the keyboard to the base nine rows, including F1-F8.
            Physical gamepads still work. Use Pause to pause, F10 for sound and F12 to quit.
            Use --trace FRAMES --probe-frame N to add each P1 button from N in separate runs.
            Repeat --ram-trace FRAMES FILE before --trace for other paths that load code into RAM.
            Each starts from power-on. ram-code.tsv shows primary visits, ram-traces.tsv counts
            additional visits by trace number in command order. These paths only add RAM copies.
            Repeat --movement-trace FRAMES FILE before --trace to reach another movement boundary.
            For movement, each cold boot must show the entire routine. Only callers shared
            with the main trace can be linked. See movement-traces.tsv for additional visits.
            The same option can prove the busy exit of a two-slot action. Both traces must
            match throughout the routine. See action-traces.tsv for the additional visits.
            Action callers and recovery.tsv counts come from the main trace.
            By default probes start at the first of the last 60 frames if P1 was read.
            --frames N or --frames N-M limits debug output and breaks. --ram dumps at
            the recorded boundary or just before a breakpoint. --watch-write keeps running.
            A checkpoint stores cartridge identity and the input prefix. Load replays that
            prefix from power-on. Use the same code, resources and deterministic mods.
            Supply only later changes with absolute frame numbers. Battery saves used by
            --play are separate. Recordings and traces start without that persistent save.

            Traced projects include Facts/GameFacts.cs. Run the recorded checks with
              dotnet run -c Release --project Facts -- rom.nes
            Append bin/Release/net10.0 to include approved DLLs there. A changed fact
            exits with code 1. Compare the same inputs after undo. Patterns and checks
            cover this trace only. Inspect the detailed TSV rows before assigning meaning.

            Open resources/index.html to find sprites and backgrounds. See resources/graphics.txt.
            Run command.play.sh or command.play.ps1 after saving changes.
            See gameplay-mods.txt for trusted DLLs, RAM, controller and instruction hooks.

            Recompiled/Reset.cs starts at reset. Interrupts.cs holds observed interrupt entries.
            Routines/Bank_XX groups low-level methods by the physical bank of their entry.
            Names give hexadecimal PRG offset and CPU address. Follow Address_Routine references
            and transfers.tsv to calls. Check instructions.tsv for PC and each physical byte.
            A method handles one instruction per Step. Keep the dispatcher and cycle order intact.
            Unresolved/ and unresolved.tsv preserve other candidates, including possible data.

            Data/Ram.cs names addresses. Data/Rom_XX.cs holds bytes read as data in the trace.
            Use tables.tsv to look up offsets and readers. Edit values in place and keep each
            table length unchanged. Fetch checks always use the unmodified cartridge.
            To change an immediate operand, keep its original literal and add replacement.
            For example, machine.LoadAccumulatorImmediate(0x03, replacement: 0x05);
            LoadXImmediate and machine.Immediate accept the same named argument.
            Remove the argument to undo. Keep a private backup of edited files.
            """);
        foreach (var (relative, content) in files)
        {
            var path = Path.Combine(output, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content + Environment.NewLine);
        }
        Console.WriteLine($"Image SHA-256 {cartridge.ImageSha256}");
    }
}
