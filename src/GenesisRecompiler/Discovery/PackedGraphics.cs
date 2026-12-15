using System.Buffers.Binary;
using GenesisRecompiler.Discovery;
using GenesisRecompiler.Host;

namespace GenesisRecompiler;

public sealed class PackedGraphics
{
    public IEnumerable<GraphicSource> Discover(RoutineMap map, byte[] rom)
    {
        return Tables(map, rom, 0x200).Concat(Tables(map, rom, 0x202));
    }

    private IEnumerable<GraphicSource> Tables(RoutineMap map, byte[] rom, int first)
    {
        var codec = new WordLz();
        var table = 0;
        var previous = -1;
        for (var pointer = first; pointer <= rom.Length - 4; pointer += 4)
        {
            var start = BinaryPrimitives.ReadInt32BigEndian(rom.AsSpan(pointer));
            if (start < 0x200 || start >= pointer || start % 2 != 0 || map.IsCode((uint)pointer))
            {
                continue;
            }
            if (previous != pointer - 4 || start >= table)
            {
                table = pointer;
            }
            previous = pointer;
            var end = table;
            if (pointer <= rom.Length - 8)
            {
                var next = BinaryPrimitives.ReadInt32BigEndian(rom.AsSpan(pointer + 4));
                if (next > start && next < table && next % 2 == 0)
                {
                    end = next;
                }
            }
            var stream = codec.Read(rom, start, end - start);
            if (stream is null || end - start - stream.Consumed > 3 ||
                stream.Bytes.Length == 0 || stream.Bytes.Length % 32 != 0 ||
                Enumerable.Range(start, stream.Consumed).Any(address => map.IsCode((uint)address)))
            {
                continue;
            }
            yield return new GraphicSource(start, pointer, stream.Consumed, stream.Bytes.Length / 32);
        }
    }
}
