using NesRecompiler.Decoding;
using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteCellDrawing(Dictionary<string, string> files, string name, CellActor actor)
    {
        var start = actor.Y.Screen;
        if (start.ActiveCalls.ToArray() is not [var call] || call.Continuations.ToArray() is not [var end])
        {
            return;
        }
        var page = actor.CopyY.Code.Operand;
        var copies = new List<(TraceSite Store, TraceSite Complete)>();
        var next = page;
        foreach (var site in actor.CopyY.Block().Take(48))
        {
            if (site.Code.Operation is Operation.TransferAccumulatorToY or Operation.LoadY or Operation.IncrementY or Operation.DecrementY)
            {
                break;
            }
            if (site.Code is not { Operation: Operation.StoreAccumulator, Mode: AddressMode.AbsoluteY })
            {
                continue;
            }
            if (site.Code.Operand != next)
            {
                continue;
            }
            if (next % 4 == 0)
            {
                next += 3;
                continue;
            }
            if (site.Next is not { } complete || complete.Predecessors.Count != 1 ||
                site.Predecessors is not [{ Code: { Operation: Operation.LoadAccumulator, Mode: AddressMode.ZeroPage } } read] ||
                read.Code.Operand != actor.X.Screen.Code.Operand)
            {
                break;
            }
            copies.Add((site, complete));
            next++;
        }
        if (copies.Count == 0)
        {
            return;
        }
        Record(name, "StartDrawing", start);
        Record(name, "ReturnFromDrawing", end);
        foreach (var pair in copies)
        {
            Record(name, "Drawn", pair.Complete);
        }
        var hooks = copies.Select(pair => pair.Complete).Append(start).Append(end).Distinct()
            .Select(site => $"        console.BeforeInstruction(0x{site.Code.ProgramOffset:X5}, ObserveDrawing);");
        var cases = copies.Select(pair =>
            $"            case 0x{pair.Complete.Pc:X4}: Copy(ram, registers[2] + {pair.Store.Code.Operand - page - 3}); break;");
        files[$"Recompiled/{name}/DrawingCopies.cs"] = $$"""
            using System;
            using NesRecompiler.Runtime;

            namespace Recovered.{{name}};

            public readonly record struct SpriteCopy(Position Position, int Sprite, byte ScreenX, byte ScreenY);

            public sealed partial class LiveActor
            {
                public event Action<SpriteCopy>? Drawn;
                private Position? drawing;

                partial void InstallDrawing(DendyConsole console)
                {
            {{string.Join("\n", hooks)}}
                }

                private void ObserveDrawing(int frame, int pc, int offset, Span<byte> ram, Span<byte> registers)
                {
                    switch (pc)
                    {
                        case 0x{{start.Pc:X4}}: drawing = Read(ram); break;
                        case 0x{{end.Pc:X4}}: drawing = null; break;
            {{string.Join("\n", cases)}}
                    }
                }

                private void Copy(ReadOnlySpan<byte> ram, int offset)
                {
                    if (drawing is { } position && offset <= 252 && offset % 4 == 0)
                    {
                        var address = 0x{{page:X4}} + offset;
                        Drawn?.Invoke(new SpriteCopy(position, offset / 4, ram[address + 3], ram[address]));
                    }
                }
            }
            """;
    }
}
