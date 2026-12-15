using NesRecompiler.Decoding;
using NesRecompiler.Runtime;

namespace NesRecompiler.Discovery;

public sealed partial class ExecutionMap
{
    public List<HashSet<Instruction>> FrameSites { get; } = [];
    public Dictionary<Instruction, HashSet<string>> Roles { get; } = [];

    private void Role(Instruction instruction, string name)
    {
        if (!Roles.TryGetValue(instruction, out var roles))
        {
            roles = [];
            Roles.Add(instruction, roles);
        }
        roles.Add(name);
    }

    private void ObservePort(Instruction instruction, BusAccess access, bool data)
    {
        var address = access.Address;
        if (data && address is Ports.ControllerOne or Ports.ControllerTwo)
        {
            Role(instruction, "ControllerRead");
        }
        if (access.Kind != BusAccessKind.Write)
        {
            return;
        }
        if (address < 0x4000)
        {
            address = (ushort)(address & 0x2007);
        }
        switch (address)
        {
            case Ports.PpuData:
                Role(instruction, "VideoUpload");
                break;
            case Ports.OamDma or Ports.OamData:
                Role(instruction, "SpriteUpload");
                break;
            case >= 0x4000 and <= 0x4013 or Ports.AudioStatus or Ports.AudioFrameCounter:
                Role(instruction, "AudioWrite");
                break;
        }
    }
}
