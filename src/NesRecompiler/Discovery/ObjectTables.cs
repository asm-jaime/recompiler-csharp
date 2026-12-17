using NesRecompiler.Decoding;

namespace NesRecompiler.Discovery;

public sealed record ObjectTable(int Count, int Stride, string Register, int Start, int End, int[] Bases, int[] Sites);
public sealed record SpriteLink(int Slot, string Component, int? Buffer, int Source, int Site);

public sealed partial class ExecutionMap
{
    private readonly Dictionary<Instruction, HashSet<int>> indexed = [];
    private readonly int?[] lastSource = new int?[2048];
    private int? dmaByte;
    public HashSet<SpriteLink> Sprites { get; } = [];

    private void ObserveSprite(byte value)
    {
        var buffer = dmaByte;
        dmaByte = null;
        var dma = dmaRemaining > 0;
        if (dma)
        {
            dmaRemaining--;
        }
        if (!console.SpriteWritesEnabled)
        {
            return;
        }
        var destination = (byte)(console.SpriteAddress - 1);
        var component = (destination % 4) switch { 0 => "Y", 1 => "Tile", 2 => "Flags", _ => "X" };
        var source = copySource?.Address;
        var site = active;
        if (dma)
        {
            site = dmaSource;
            source = buffer;
            if (buffer is int address)
            {
                Actors.Upload(frame, destination, address, value);
                source = lastSource[address] ?? address;
            }
        }
        if (source is int origin && site != null)
        {
            Sprites.Add(new SpriteLink(destination / 4, component, buffer, origin, site.ProgramOffset));
        }
    }

    private void ObserveIndex(Instruction instruction, int address)
    {
        if (instruction.Mode is not (AddressMode.AbsoluteX or AddressMode.AbsoluteY or AddressMode.ZeroPageX or AddressMode.ZeroPageY))
        {
            return;
        }
        if (!indexed.TryGetValue(instruction, out var values))
        {
            values = [];
            indexed.Add(instruction, values);
        }
        values.Add(address);
    }

    public IEnumerable<ObjectTable> ObjectTables()
    {
        foreach (var (branch, targets) in links.OrderBy(pair => pair.Key.ProgramOffset))
        {
            if (branch.Mode != AddressMode.Relative || (sbyte)branch.Operand >= 0)
            {
                continue;
            }
            var end = branch.ProgramOffset;
            var start = end + 2 + (sbyte)branch.Operand;
            if (!targets.Any(target => target.ProgramOffset == start))
            {
                continue;
            }
            var sites = indexed.Where(pair => pair.Key.ProgramOffset >= start && pair.Key.ProgramOffset < end && pair.Value.Count > 1)
                .Select(pair => new
                {
                    Site = pair.Key,
                    Register = pair.Key.Mode switch { AddressMode.AbsoluteX or AddressMode.ZeroPageX => "X", _ => "Y" },
                    Addresses = pair.Value.Order().ToArray()
                });
            foreach (var group in sites.GroupBy(site => new
            {
                site.Register,
                Indices = string.Join(",", site.Addresses.Select(address => address - (site.Site.Operand & 0x7FF))),
                Buffer = site.Addresses.All(address => Fields[address].SpriteBuffer)
            }))
            {
                var addresses = group.First().Addresses;
                var stride = addresses[1] - addresses[0];
                if (!addresses.Select((address, index) => address == addresses[0] + index * stride).All(equal => equal))
                {
                    continue;
                }
                var bases = group.Select(site => site.Addresses[0]).Distinct().Order().ToArray();
                if (bases.Length < 2)
                {
                    continue;
                }
                yield return new ObjectTable(addresses.Length, stride, group.Key.Register, start, end,
                    bases, group.Select(site => site.Site.ProgramOffset).Order().ToArray());
            }
        }
    }
}
