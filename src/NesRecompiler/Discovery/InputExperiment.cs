using NesRecompiler.Runtime;

namespace NesRecompiler.Discovery;

public sealed record InputResponse(string Button, int Address, int First, int Differences, string Change, long ExtraWrites, byte Mask, string? Digest, SpriteLink? Coordinate);

public sealed partial class ExecutionMap
{
    private bool ReadController { get; set; }
    public int ProbeStart { get; private set; }
    public List<(byte First, byte Second, SuborKeys Keys)> Script { get; } = [];
    public List<InputResponse> Responses { get; } = [];
    public List<string> IncompleteProbes { get; } = [];

    private readonly HashSet<int> resetFrames = [];

    internal IEnumerable<string> ReplayLines()
    {
        for (var index = 0; index < Script.Count; index++)
        {
            var pads = Script[index];
            if (index == 0 || pads != Script[index - 1])
            {
                yield return $"{index + 1}={pads.First:X2},{pads.Second:X2}{pads.Keys.InputSuffix}";
            }
            if (resetFrames.Contains(index + 1))
            {
                yield return $"{index + 1}=reset";
            }
        }
    }

    private void Experiment(IRecompiledProgram program)
    {
        var coordinates = Sprites.Where(sprite => sprite.Component is "X" or "Y" && sprite.Buffer.HasValue)
            .OrderBy(sprite => sprite.Slot).DistinctBy(sprite => sprite.Buffer).ToDictionary(sprite => sprite.Buffer!.Value);
        string[] buttons = ["A", "B", "Select", "Start", "Up", "Down", "Left", "Right"];
        for (var index = 0; index < buttons.Length; index++)
        {
            var mask = (byte)(1 << index);
            if (Script.Skip(ProbeStart - 1).All(pads => (pads.First & mask) != 0))
            {
                continue;
            }
            var probe = DendyConsole.PowerOn(cartridge);
            var sample = new Probe(probe, Snapshots);
            probe.Cpu.BusAccessed += sample.Observe;
            try
            {
                foreach (var pads in Script)
                {
                    probe.PlayerOne = pads.First;
                    probe.PlayerTwo = pads.Second;
                    probe.Keys = pads.Keys;
                    probe.ResetPressed = resetFrames.Contains(probe.Frame + 1);
                    if (probe.Frame + 1 >= ProbeStart)
                    {
                        probe.PlayerOne |= mask;
                    }
                    probe.RunFrame(program);
                }
            }
            catch (Exception error) when (error is InvalidOperationException or InvalidDataException or NotSupportedException)
            {
                IncompleteProbes.Add($"{buttons[index]} frame {probe.Frame + 1} {error.Message}");
                continue;
            }
            for (var address = 0; address < 2048; address++)
            {
                var writes = Fields.GetValueOrDefault(address)?.Writers.Values.Sum() ?? 0;
                var extra = sample.Writes[address] - writes;
                if (sample.Count[address] > 0 || extra != 0)
                {
                    var coordinate = coordinates.GetValueOrDefault(address);
                    Responses.Add(new InputResponse(buttons[index], address, sample.First[address],
                        sample.Count[address], sample.Change(address), extra, mask, sample.Digest(address, coordinate), coordinate));
                }
            }
        }
    }

    private sealed class Probe(DendyConsole probe, List<byte[]> baseline)
    {
        public long[] Writes { get; } = new long[2048];
        public int[] Count { get; } = new int[2048];
        public int[] First { get; } = new int[2048];
        private readonly int[] step = new int[2048];
        private readonly byte[] previous = new byte[2048];
        private readonly List<byte[]> frames = [];
        private int index;

        public string? Digest(int address, SpriteLink? coordinate)
        {
            if (!Change(address).EndsWith("/frame") && (coordinate == null || Count[address] == 0))
            {
                return null;
            }
            var values = frames.Select(frame => frame[address]).ToArray();
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(values));
        }

        public void Observe(BusAccess access)
        {
            if (access is { Address: < 0x2000, Kind: BusAccessKind.Write })
            {
                Writes[access.Address & 0x7FF]++;
            }
            if (probe.Cycles != probe.LastFrameCycle)
            {
                return;
            }
            var original = baseline[index++];
            var snapshot = new byte[2048];
            frames.Add(snapshot);
            for (ushort address = 0; address < 2048; address++)
            {
                snapshot[address] = probe.Peek(address);
                var difference = (byte)(snapshot[address] - original[address]);
                if (difference != 0)
                {
                    Count[address]++;
                }
                var delta = (sbyte)(difference - previous[address]);
                if (First[address] == 0 && difference != 0)
                {
                    First[address] = index;
                    step[address] = delta;
                }
                if (delta != step[address])
                {
                    step[address] = 0;
                }
                previous[address] = difference;
            }
        }

        public string Change(int address)
        {
            if (Count[address] >= 3 && step[address] is 1 or -1)
            {
                return $"{step[address]:+0;-0}/frame";
            }
            return Count[address] switch { 0 => "writes only", _ => "different" };
        }
    }
}
