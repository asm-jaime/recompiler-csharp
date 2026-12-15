using NesRecompiler.Discovery;
using Recompiler.Core;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteCellPose(Dictionary<string, string> files, string name, CellActor actor)
    {
        if (new CellPoseRecovery(map).Find(actor) is not { } pose)
        {
            return;
        }
        FrameRange Range(PoseRange range)
        {
            RecordCellSite(name, range.Direction + "FirstFrame", range.First);
            RecordCellSite(name, range.Direction + "LastFrame", range.Last);
            return new FrameRange(range.First.Operand, range.Last.Operand);
        }
        Record(name, "DrawingFrame", pose.Frame);
        RecordCellSite(name, "LeftVariant", pose.Left.Variant!);
        RecordCellSite(name, "RightVariant", pose.Right.Variant!);
        var field = pose.Left.VariantStore!.Operand;
        files[$"Rules/{name}/Pose.cs"] = new PoseSource(name).Write(Range(pose.Left), Range(pose.Up), Range(pose.Down));
        files[$"Recompiled/{name}/LivePose.cs"] = $$"""
            using NesRecompiler.Runtime;

            namespace Recovered.{{name}};

            public sealed partial class LiveActor
            {
                private DendyConsole display = null!;

                partial void InstallPose(DendyConsole console) => display = console;

                public Pose Pose => new(display.Peek(0x{{pose.Frame.Code.Operand:X2}}), display.Peek(0x{{field:X2}}) switch
                {
                    {{pose.Left.Variant!.Operand}} => Direction.Left,
                    {{pose.Right.Variant!.Operand}} => Direction.Right,
                    _ => Direction.Unknown
                });
            }
            """;
    }
}
