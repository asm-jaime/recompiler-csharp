namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private readonly Dictionary<string, string> modEdits = [];

    private bool IsGameplay(Dictionary<string, string> files, string name) =>
        files.ContainsKey($"Rules/{name}/Movement.cs") || files.ContainsKey($"Rules/{name}/ActionRule.cs") ||
        files.ContainsKey($"Rules/{name}/DecimalAward.cs") || files.ContainsKey($"Rules/{name}/Steering.cs") ||
        files.ContainsKey($"Rules/{name}/Contact.cs") || files.ContainsKey($"Rules/{name}/BoundedCounter.cs") ||
        files.ContainsKey($"Rules/{name}/SlotMotion.cs") || files.ContainsKey($"Rules/{name}/SlotAction.cs") ||
        files.ContainsKey($"Rules/{name}/InputChoice.cs") || files.ContainsKey($"Rules/{name}/IndexedStep.cs");

    private void WriteGameplayMap(Dictionary<string, string> files, IEnumerable<string> actors)
    {
        var lines = new List<string>
        {
            "NES / Dendy | Where to start in the generated C#",
            "Open Rules/README.txt for the exact members called by the game and their source lines.",
            "Use the same rules in a .NET project. The game supplies the timing, reads and writes."
        };
        foreach (var actor in actors)
        {
            var origin = names?.Any(pair => !pair.Key.Contains('.') && pair.Value == actor && pair.Key != pair.Value) switch
            {
                true => "user name",
                _ => "generated name"
            };
            lines.Add("");
            lines.Add($"Recovered.{actor} ({origin})");
            var live = $"Recompiled/{actor}";
            if (files.ContainsKey($"{live}/ControllerEvidence.cs"))
            {
                lines.Add($"  Check P1 probes in {live}/ControllerEvidence.cs. They describe the recording only.");
            }
            if (files.ContainsKey($"{live}/ActorRoster.cs"))
            {
                lines.Add("  ActorRoster.Updating lists slots now. A slot can have a different occupant later.");
            }
            if (files.ContainsKey($"Rules/{actor}/DecimalAward.cs"))
            {
                lines.Add($"  Open Rules/{actor}/DecimalAward.cs at DecimalAward.Apply for digit carries and bonus lives.");
            }
            if (files.ContainsKey($"Rules/{actor}/Steering.cs"))
            {
                lines.Add($"  Open Rules/{actor}/Steering.cs at Steering.Turn to change the turn step and wrap.");
            }
            if (files.ContainsKey($"Rules/{actor}/BoundedCounter.cs"))
            {
                lines.Add($"  Open Rules/{actor}/BoundedCounter.cs at BoundedCounter.Increment to change how the count advances.");
            }
            if (files.ContainsKey($"Rules/{actor}/Contact.cs"))
            {
                lines.Add($"  Open Rules/{actor}/Contact.cs at Contact.Test to change the horizontal and vertical limits.");
            }
            if (files.ContainsKey($"Rules/{actor}/SlotMotion.cs"))
            {
                lines.Add($"  Open Rules/{actor}/SlotMotion.cs at SlotMotion.Advance for vertical movement and release timing.");
            }
            if (files.ContainsKey($"Rules/{actor}/SlotAction.cs"))
            {
                lines.Add($"  Open Rules/{actor}/SlotAction.cs at SlotAction.Start for slot priority and initial position.");
            }
            if (files.ContainsKey($"Rules/{actor}/InputChoice.cs"))
            {
                lines.Add($"  Open Rules/{actor}/InputChoice.cs at InputChoice.Select to change direction priority and action handling.");
            }
            if (movementBoundaries.ContainsKey(actor))
            {
                lines.Add($"  Open Rules/{actor}/Movement.cs at Movement.Move for the step and boundary check.");
                lines.Add("  Implement AdjustStep in a partial class to change the step before the boundary.");
            }
            if (files.ContainsKey($"{live}/LiveActors.cs"))
            {
                lines.Add($"  Open Rules/{actor}/Movement.cs at Movement.Update for the turn and proposed step.");
                lines.Add($"  Observe LiveActors.Selected and Proposed in {live}/LiveActors.cs.");
                if (files.ContainsKey($"Rules/{actor}/Attempt.cs"))
                {
                    lines.Add("  LiveActors.Attempted shows the turn, veto and displacement. An absent request is unknown.");
                    lines.Add($"  Follow StepChecks.Check in Rules/{actor}/StepChecks.cs for the two ordered vetoes.");
                }
                else
                {
                    lines.Add("  Check LiveActors.Finished and Drawn. Edit Movement.CanMove for the veto.");
                }
                lines.Add("  Edit Movement.ProposeX or ProposeY to change a signed step.");
            }
            if (files.ContainsKey($"{live}/LivePose.cs"))
            {
                lines.Add($"  Compare LiveActor.Pose.Facing in {live}/LivePose.cs with the requested direction.");
            }
            if (files.ContainsKey($"{live}/LiveInput.cs"))
            {
                lines.Add($"  Follow LiveActor.Selected to Movement.Run in Rules/{actor}/Requests.cs for idle and combined input.");
            }
            if (files.ContainsKey($"{live}/LiveActor.cs"))
            {
                lines.Add($"  Open Rules/{actor}/Movement.cs at Movement.Update for cell and offset changes.");
                lines.Add($"  Compare LiveActor.Requested with Finished in {live}/LiveActor.cs.");
                lines.Add("  Edit Movement.CanMove to change the result of a neighbor check.");
            }
            if (files.ContainsKey($"{live}/ActionRoster.cs"))
            {
                lines.Add($"  Watch ActionRoster.Selected in {live}/ActionRoster.cs. Read slots 1 through Count.");
            }
            if (files.ContainsKey($"{live}/LiveActions.cs"))
            {
                lines.Add($"  Follow LiveActions.Returned to Saved in {live}/LiveActions.cs.");
                lines.Add($"  Edit TestX or TestY in Rules/{actor}/ActionRule.cs to change a comparison.");
                lines.Add("  Other branches can change the action. Check the saved position for actual movement.");
            }
            if (files.ContainsKey($"{live}/LiveMotion.cs"))
            {
                lines.Add($"  Check LiveActions.Moved in {live}/LiveMotion.cs for fine offsets and facing.");
            }
            if (files.ContainsKey($"Rules/{actor}/ActionMovement.cs"))
            {
                lines.Add($"  Open Rules/{actor}/ActionMovement.cs at ActionMovement.Evaluate for the proposal, veto and result.");
            }
            if (files.ContainsKey($"Rules/{actor}/ActionChecks.cs"))
            {
                lines.Add($"  Follow Veto to the boundary and neighbor tests in Rules/{actor}/ActionChecks.cs.");
            }
            if (files.ContainsKey($"Rules/{actor}/ActionStep.cs"))
            {
                lines.Add($"  Edit the StayOn methods in Rules/{actor}/ActionStep.cs to change when a step crosses a cell.");
            }
            if (files.ContainsKey($"Rules/{actor}/IndexedStep.cs"))
            {
                lines.Add($"  Open Rules/{actor}/IndexedStep.cs at IndexedStep.Run for the loop and drawing indices.");
                lines.Add("  Edit IndexedStep.Choose or Advance to change the decision or step.");
            }
            if (files.ContainsKey($"{live}/DrawingCopies.cs"))
            {
                lines.Add($"  Follow Drawn in {live}/DrawingCopies.cs to the sprite buffer before upload.");
            }
            if (modEdits.TryGetValue(actor, out var edit))
            {
                lines.Add($"  {edit}");
            }
        }
        lines.Add("");
        if (files.ContainsKey("Contracts/README.txt"))
        {
            lines.Add("For a separate mod DLL, follow Contracts/README.txt.");
        }
        if (files.ContainsKey("Gameplay/Rule.cs"))
        {
            lines.Add("Gameplay/README.txt covers recorded choices, the legacy Rule.cs mod and undo.");
        }
        lines.Add("Use decisions.tsv for instruction origins and the reports below for trace evidence.");
        lines.Add("");
        files["map.txt"] = string.Join(Environment.NewLine, lines) + Environment.NewLine + files["map.txt"];
    }
}
