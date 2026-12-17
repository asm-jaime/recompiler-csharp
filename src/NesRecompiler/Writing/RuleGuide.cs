using NesRecompiler.Decoding;
using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private readonly List<(string Name, string Member, Instruction Code)> bindings = [];

    private void WriteRuleMap(Dictionary<string, string> files)
    {
        if (bindings.Count == 0)
        {
            return;
        }
        var locations = new List<string>();
        foreach (var (name, member, code) in bindings.OrderBy(item => item.Code.ProgramOffset))
        {
            var type = member switch
            {
                "UseZeroValue" or "WhenZero" or "WhenNonzero" => "Choice",
                "Bit" or "KeepWaiting" => "Poll",
                "Value" => "PairedValue",
                "Update" or "Repeat" when files.ContainsKey($"Rules/{name}/Counter.cs") => "Counter",
                "Update" => "RegisterUpdate",
                "CanUpdateFromZeroFlag" or "Advance" => "Update",
                _ => member.Split('.')[0]
            };
            var pc = routineEntries.GetValueOrDefault(code, code.Address);
            locations.Add($"        new(0x{pc:X4}, 0x{code.ProgramOffset:X5}, \"{name}.{member}\", \"Rules/{name}/{type}.cs\"),");
        }
        files["Recompiled/RuleMap.cs"] = $$"""
            using NesRecompiler.Runtime;

            public sealed partial class RecompiledProgram : IRuleMap
            {
                public RuleLocation[] RuleLocations =>
                [
            {{string.Join("\n", locations)}}
                ];
            }
            """;
    }

    private void WriteRuleGuide(Dictionary<string, string> files)
    {
        WriteRuleMap(files);
        var names = files.Keys.Where(path => path.StartsWith("Rules/") && path.EndsWith(".cs"))
            .Select(path => path.Split('/')[1]).Distinct()
            .OrderBy(name => !IsGameplay(files, name)).ThenBy(name => name, StringComparer.Ordinal).ToArray();
        if (names.Length == 0)
        {
            if (files.ContainsKey("Gameplay/Rule.cs") && files.ContainsKey("Contracts/README.txt"))
            {
                files["map.txt"] = "NES / Dendy | See Gameplay/README.txt for recorded choices, Rule.cs and undo." +
                    Environment.NewLine + Environment.NewLine + files["map.txt"];
            }
            return;
        }
        var guide = new List<string>
        {
            "Dendy | Recovered C#",
            "",
            "Game.csproj builds these rules. Each section lists the members the timed game calls.",
            "To try the rules alone, copy Rules/ into a new .NET 10 class library outside the game.",
            "For a game edit, change a listed member, rebuild Game.csproj and replay the same input.",
            "To stop before a rule, pass --break-rule with its exact Rule from --coverage. Quote names with spaces.",
            "Keep a clean copy for comparison. --original still runs your compiled source edits.",
            "",
            "recovery.tsv counts traced instructions by mapped bytes. Rule and Adapter describe generated bindings.",
            "Use --coverage on the generated game for actual calls and live fallbacks.",
            "For live events, construct the observer with the game's DendyConsole before running frames.",
            "The paths below start at the project root. See decisions.tsv for the original instructions.",
            "Unresolved/ contains unvisited code. These bindings describe possible calls on that path."
        };
        foreach (var name in names)
        {
            var rules = $"Rules/{name}";
            var live = $"Recompiled/{name}";
            guide.Add("");
            guide.Add($"Recovered.{name}");
            if (files.ContainsKey($"{live}/ControllerEvidence.cs"))
            {
                guide.Add($"  {live}/ControllerEvidence.cs");
                if (files.ContainsKey($"{live}/LiveActor.cs"))
                {
                    guide.Add("    ForActor tracks the first change to the cell or offset along each P1 direction.");
                }
                else
                {
                    guide.Add("    ForSlot compares the recorded axis response of a slot with other positions.");
                    if (files.ContainsKey($"{live}/LiveActions.cs"))
                    {
                        guide.Add("    ForOther tracks the other position used by the decision. Its probes have no slot.");
                    }
                }
                guide.Add("    Pass a Button for one probe. Probes gives the frames. A tie or missing result leaves the association open.");
                guide.Add("    Evidence belongs to the recording. It cannot identify a later occupant or establish ownership.");
            }
            if (files.ContainsKey($"{rules}/Request.cs"))
            {
                guide.Add($"  {rules}/Request.cs");
                if (sites.Any(site => site.Name == name && site.Role == "Bypass"))
                {
                    guide.Add("    Choose skips the boundary check when current equals Bypass. Adjust receives null for position.");
                    guide.Add("    Vetoing that request takes the position read path and skips the store.");
                }
                else
                {
                    guide.Add("    Choose returns a new request when the selected bit is set and position differs from boundary.");
                }
                guide.Add("    Null leaves the previous request in place. Adjust can veto or replace a request.");
                guide.Add("    Inactive input skips the position and boundary reads. See --coverage for timed exits.");
                guide.Add($"    See {live}/RequestAdapter.cs and decisions.tsv for the input, boundary and destination.");
            }
            if (files.ContainsKey($"{rules}/Change.cs"))
            {
                guide.Add($"  {rules}/Change.cs");
                guide.Add("    ShouldApply compares the requested and current values. Adjust can veto a change.");
                guide.Add("    The timed path calls the subroutine and reloads the request before storing it.");
                guide.Add("    Entering the branch without its comparison uses live flags. Check --coverage.");
            }
            if (files.ContainsKey($"{rules}/Crossing.cs"))
            {
                guide.Add($"  {rules}/Crossing.cs");
                guide.Add("    FellBelow detects a drop from at least Limit to less than Limit.");
                guide.Add("    Use Adjust in a separate partial class to change the decision after both reads.");
                guide.Add($"    See {live}/CrossingAdapter.cs for the previous and current fields.");
                guide.Add("    Already below skips the second read and the call. Timed exits use the original code.");
            }
            if (files.ContainsKey($"{rules}/DecimalAward.cs"))
            {
                guide.Add($"  {rules}/DecimalAward.cs");
                guide.Add("    Apply updates digits from the selected digit back toward the most significant digit.");
                guide.Add("    Pass digits most significant first, ending at the selected digit, then amount, mode and lives.");
                guide.Add("    A bonus transfers to the timed sound call. Remaining digits then use the timed path.");
                guide.Add($"    See {live}/DecimalAwardAdapter.cs for fields and the sound call.");
                guide.Add("");
            }
            if (files.ContainsKey($"{rules}/Steering.cs"))
            {
                guide.Add($"  {rules}/Steering.cs");
                guide.Add("    Direction checks left first. Pass its result to Turn with the current heading.");
                guide.Add("    Turn returns the intermediate byte and the wrapped heading. Change step to turn faster.");
                guide.Add($"    See {live}/SteeringAdapter.cs for the indexed fields and button masks.");
                guide.Add("    Hooks, stepping and interrupted updates can use timed code. Check --coverage.");
            }
            if (files.ContainsKey($"{rules}/BoundedCounter.cs"))
            {
                guide.Add($"  {rules}/BoundedCounter.cs");
                guide.Add("    Increment returns the next count below the limit. A null result skips the write.");
                guide.Add($"    See {live}/BoundedCounterAdapter.cs for the field and limit.");
                guide.Add("    Hooks, stepping and interrupted updates can use timed code. Check --coverage.");
            }
            if (files.ContainsKey($"{rules}/Spend.cs"))
            {
                guide.Add($"  {rules}/Spend.cs");
                guide.Add("    Remaining subtracts a cost and stops at zero. Use Adjust in a separate partial class to change it.");
                guide.Add($"    See {live}/SpendAdapter.cs for the value, saved previous value and cost.");
                guide.Add("    Hooks, stepping and interrupted updates can use timed code. Check --coverage.");
            }
            if (files.ContainsKey($"{rules}/WordSum.cs"))
            {
                guide.Add($"  {rules}/WordSum.cs");
                guide.Add("    Add returns the full sum of two unsigned 16-bit inputs. The game stores the low 16 bits.");
                guide.Add($"    Use Adjust in a separate partial class. See {live}/WordSumAdapter.cs for both fields.");
                guide.Add("    Each byte is written separately. An interrupt or frame boundary can split the update.");
                guide.Add("    Check --coverage for timed exits and changed high bytes. Hooks and steps use timed code.");
            }
            if (files.ContainsKey($"{rules}/Arithmetic.cs"))
            {
                guide.Add($"  {rules}/Arithmetic.cs");
                guide.Add("    Add or Subtract returns the full integer result for two byte inputs.");
                guide.Add("    Use Adjust in a separate partial class to change it. The game stores the low byte.");
                guide.Add($"    See {live}/ArithmeticAdapter.cs for inputs and destination. Hooks and stepping use timed code.");
            }
            if (files.ContainsKey($"{rules}/Transition.cs"))
            {
                guide.Add($"  {rules}/Transition.cs");
                guide.Add("    Steps follows table[current] repeatedly. Count zero means 256 steps.");
                guide.Add("    Implement Adjust in a separate partial class to change each successor.");
                guide.Add($"    See {live}/TransitionAdapter.cs for the table and counter. Debug steps and hooks use timed code.");
            }
            if (files.ContainsKey($"{rules}/Feedback.cs"))
            {
                guide.Add($"  {rules}/Feedback.cs");
                guide.Add("    Advance returns the next byte. Implement Adjust in a separate partial class to change it.");
                guide.Add($"    See {live}/FeedbackAdapter.cs for direct calls and decisions.tsv for callers and exits.");
                guide.Add("    Debug stepping, instruction hooks and indirect entries use the timed instructions.");
                guide.Add("    Interrupts and frame boundaries can also resume in the timed routine. Check --coverage.");
            }
            if (files.ContainsKey($"{rules}/Counter.cs"))
            {
                guide.Add($"  {rules}/Counter.cs");
                guide.Add("    Iterations runs the loop in isolation. Update changes the counter before Repeat tests for zero.");
                guide.Add("    The game uses the same two methods separately so interrupts can change the flags.");
            }
            if (files.ContainsKey($"{rules}/Poll.cs"))
            {
                guide.Add($"  {rules}/Poll.cs");
                guide.Add("    ReadsUntilReady takes a read function, a limit and an optional comparison value. Null means the limit expired.");
                guide.Add("    The game reads once per iteration. KeepWaiting uses the live zero flag. A changed Bit also changes the accumulator.");
                guide.Add("    The limit applies only to standalone calls. The game can keep waiting indefinitely.");
            }
            if (files.ContainsKey($"{rules}/Choice.cs"))
            {
                guide.Add($"  {rules}/Choice.cs");
                guide.Add("    Update selects WhenZero or WhenNonzero. Edit either value or the UseZeroValue decision.");
                guide.Add("    The game tests the live zero flag and loads only the selected value. A direct store keeps the accumulator.");
            }
            if (files.ContainsKey($"{rules}/AmountRules.cs"))
            {
                guide.Add($"  {rules}/AmountRules.cs");
                guide.Add("    AmountRules.Bind applies a modifier to each listed amount when the game uses it.");
                guide.Add("    Each target covers all listed updates for the same field, width and arithmetic.");
            }
            if (files.ContainsKey($"{rules}/PairedValue.cs"))
            {
                guide.Add($"  {rules}/PairedValue.cs");
                guide.Add("    The game loads Value once before both writes. Later uses of the same register see it too.");
            }
            if (files.ContainsKey($"{rules}/RegisterUpdate.cs"))
            {
                guide.Add($"  {rules}/RegisterUpdate.cs");
                guide.Add("    Update adds or subtracts Amount and wraps at one byte.");
                guide.Add("    On resume with a different carry the game uses the original instruction.");
            }
            if (files.ContainsKey($"{rules}/Update.cs"))
            {
                guide.Add($"  {rules}/Update.cs");
                guide.Add("    Update applies a conditional change. Edit Amount or the zero test in CanUpdate.");
                guide.Add("    The branch passes only zero or nonzero. Exact values are unavailable at that point.");
            }
            if (files.ContainsKey($"{rules}/ActionOrder.cs"))
            {
                guide.Add($"  {rules}/ActionOrder.cs");
                guide.Add("    Next advances an existing one-based slot. InRange decides when to wrap.");
                guide.Add($"  {live}/ActionRoster.cs");
                guide.Add("    Read slots 1 through Count. ActionRoster.Selected fires at the scheduled restore.");
                guide.Add("    Selection can skip the action decision. Count and occupants may change between calls.");
            }
            if (files.ContainsKey($"{rules}/ActionRule.cs"))
            {
                guide.Add($"  {rules}/ActionRule.cs");
                guide.Add("    TestX and TestY compare coordinates. Other branches can skip a comparison or change the action.");
                guide.Add($"  {live}/LiveActions.cs");
                guide.Add("    LiveActions.Returned reports the choice before dispatch. Saved gives the later stored position.");
                guide.Add("    An action names a possible effect. The coordinates can remain unchanged.");
            }
            if (files.ContainsKey($"{rules}/ActionMotion.cs"))
            {
                guide.Add($"  {rules}/ActionMotion.cs and {live}/LiveMotion.cs");
                guide.Add("    LiveActions.Moved compares the returned action with the final saved fields.");
                guide.Add("    Compare OffsetX and OffsetY even when CrossedCell is false. Missing axes are null.");
                guide.Add("    Facing is inferred from opposite horizontal actions. An unrecognized value is Unknown.");
            }
            if (files.ContainsKey($"{rules}/ActionMovement.cs"))
            {
                guide.Add($"  {rules}/ActionMovement.cs");
                guide.Add("    Evaluate takes a position, a returned action and two functions supplying neighbor values.");
                guide.Add("    Compare Proposal with Result. Unknown permission leaves Result null. Compare with LiveActions.Moved for the actual save.");
                guide.Add("    This standalone method combines the checks and step. The game calls their parts in instruction order.");
            }
            if (files.ContainsKey($"{rules}/ActionChecks.cs"))
            {
                guide.Add($"  {rules}/ActionChecks.cs");
                guide.Add("    Check methods take the cell and offset on the requested axis. Supply each neighbor read as a function.");
                guide.Add("    SkipChecksOn methods bypass both the boundary and neighbor checks. Reject methods test one value at a time.");
                guide.Add("    LiveActions.Moved reports Veto. FirstCheck and SecondCheck are null when absent. Unknown means the path was unresolved.");
            }
            if (files.ContainsKey($"{rules}/ActionStep.cs"))
            {
                guide.Add($"  {rules}/ActionStep.cs");
                guide.Add("    Pass the current cell and offset on the moving axis for an accepted step.");
                guide.Add("    StayOn methods test the offset after its change. Returning false crosses the cell.");
                if (bindings.Any(binding => binding.Name == name && binding.Member == "ActionStep.CenterX"))
                {
                    guide.Add("    Update takes both offsets and an accepted action. It aligns the other axis by one.");
                    guide.Add("    CenterX and CenterY set the alignment targets in both Update and the game.");
                    guide.Add("    Other users of the same alignment helpers also see a center edit.");
                }
                guide.Add("    The game keeps the original permission checks, cell writes and offset resets.");
            }
            if (files.ContainsKey($"{rules}/IndexedStep.cs"))
            {
                guide.Add($"  {rules}/IndexedStep.cs");
                guide.Add("    IndexedStep.Run updates entries in reverse order and returns their drawing indices.");
                guide.Add("    Direct branch entry uses CPU flags. Addition with carry uses the CPU operation.");
            }
            if (files.ContainsKey($"{rules}/Pose.cs"))
            {
                guide.Add($"  {rules}/Pose.cs and {live}/LivePose.cs");
                guide.Add("    LiveActor.Pose infers facing from the saved drawing frame and horizontal variant.");
                guide.Add("    Compare at Requested, Finished and Drawn. Facing can lag the request or change on a veto.");
            }
            if (files.ContainsKey($"{rules}/Requests.cs"))
            {
                guide.Add($"  {rules}/Requests.cs and {live}/LiveInput.cs");
                guide.Add("    LiveActor.Selected reports position and the direction bits saved for this update.");
                guide.Add("    Requests.Idle means no direction was selected. An unscheduled frame has no event.");
                guide.Add("    Movement.Run tries each selection in order. Check Requested for actual calls if later input changes.");
            }
            if (files.ContainsKey($"{rules}/Contact.cs"))
            {
                guide.Add($"  {rules}/Contact.cs");
                guide.Add("    Test compares two points against separate distance limits. Equality misses.");
                guide.Add("    WithinX controls the vertical check. Hit requires both axes to pass.");
            }
            if (files.ContainsKey($"{rules}/SlotMotion.cs"))
            {
                guide.Add($"  {rules}/SlotMotion.cs");
                guide.Add("    Advance takes the counter, all slots including free ones, and 256 bytes indexed by age.");
                guide.Add("    When Moved is true, use the returned heights and ages. A null State leaves the slot state unchanged.");
            }
            if (files.ContainsKey($"{rules}/SlotAction.cs"))
            {
                guide.Add($"  {rules}/SlotAction.cs");
                guide.Add("    Start takes the request, both slot states and the origin. Null leaves the request unchanged.");
                guide.Add("    A result selects a slot, sets its state and position, clears its extra field and consumes the request.");
                guide.Add("    The audio write and trigger remain in timed code.");
            }
            if (files.ContainsKey($"{rules}/InputChoice.cs"))
            {
                guide.Add($"  {rules}/InputChoice.cs");
                guide.Add("    Select uses both direction masks and the previous second request to choose one direction.");
                guide.Add("    Action is true on press, null to keep the current state while held, and false on release.");
            }
            if (files.ContainsKey($"{rules}/Movement.cs"))
            {
                guide.Add($"  {rules}/Movement.cs");
                if (files.ContainsKey($"{live}/LiveActor.cs"))
                {
                    guide.Add("    Movement.Update takes a position, a direction and a function that checks the next cell.");
                    guide.Add("    Moving toward the center skips the check. The game supplies the neighbor lookup.");
                    guide.Add($"    Restrict DLL target. {modEdits[name]}");
                    guide.Add("    CanEnterCell receives the current pixel position and request. A veto skips alignment and movement.");
                    guide.Add($"  {live}/LiveActor.cs");
                    guide.Add("    LiveActor.Requested gives the position and direction. Finished reports the actual result.");
                }
                else if (movementBoundaries.TryGetValue(name, out var boundary))
                {
                    switch (boundary)
                    {
                        case StopAtBoundary:
                            guide.Add("    Move takes a position and stops at the boundary. Null means no write.");
                            break;
                        case ChangeOffset:
                            guide.Add("    Move takes a position and an offset. A null position selects the new offset at the boundary.");
                            guide.Add("    Implement AdjustOffset in a partial class to change that offset step.");
                            break;
                        case ShiftObjects:
                            guide.Add("    Move takes a position and ObjectCount object positions for an active request.");
                            guide.Add("    It returns the next position or shifts the objects in place and returns null at the boundary.");
                            break;
                    }
                    guide.Add($"    See {live}/MovementAdapter.cs for mapped calls. Hooks and interrupted steps use timed code.");
                }
                else
                {
                    guide.Add("    Movement.Update takes one actor and returns the result of a requested step.");
                    guide.Add("    A turn adds the listed bias and applies the mask to align that axis.");
                    guide.Add("    Edit ProposeX or ProposeY to change the signed step. Both run even for a zero delta.");
                    guide.Add("    A resumed addition with carry set uses the original instruction.");
                    guide.Add($"  {live}/LiveActors.cs");
                    guide.Add("    LiveActors.Selected gives the slot and request. Compare Proposed with Finished.");
                    guide.Add("    A slot can be reused. A missing request does not establish why a slot stopped.");
                }
            }
            if (files.ContainsKey($"{rules}/Attempt.cs"))
            {
                guide.Add($"  {rules}/Attempt.cs");
                guide.Add("    LiveActors.Attempted joins BeforeTurn, Proposal and Result for one attempt.");
                guide.Add("    Turned compares headings. Aligned marks the alignment path. Missing turn evidence stays null.");
                guide.Add("    FirstCheck and SecondCheck hold the live values when seen. Veto identifies the failed check.");
                guide.Add("    DeltaX and DeltaY measure the wrapped step after alignment. A held store can have zero displacement.");
            }
            if (files.ContainsKey($"{rules}/StepChecks.cs"))
            {
                guide.Add($"  {rules}/StepChecks.cs");
                guide.Add("    StepChecks.Check takes the first byte and reads the second only if needed.");
                guide.Add("    RejectHigh vetoes either check. SkipMinimum lets that check pass. Each has its own minimum.");
                guide.Add("    The game chooses when to try a step and fetches the check values.");
                guide.Add("    Direct entry or an intervening interrupt resumes a branch on live flags.");
            }
            if (files.ContainsKey($"{live}/ActorRoster.cs"))
            {
                guide.Add($"  {live}/ActorRoster.cs");
                guide.Add("    ActorRoster.Read gives current state. Updating lists selected handlers that can do work.");
            }
            if (files.ContainsKey($"{live}/DrawingCopies.cs"))
            {
                var observer = files.ContainsKey($"{live}/LiveActor.cs") switch
                {
                    true => "LiveActor",
                    false => "DrawingCopies"
                };
                guide.Add($"  {live}/DrawingCopies.cs");
                guide.Add($"    {observer}.Drawn links the live position to each sprite buffer copy before upload.");
            }
            foreach (var binding in bindings.Where(binding => binding.Name == name))
            {
                if (binding.Member is "DecimalAward.Apply" or "Movement.Move" or "InputChoice.Select" or "SlotAction.Start" or "SlotMotion.Advance" or "Contact.Test")
                {
                    guide.Add($"  Game calls {binding.Member} through {live}/{binding.Member.Split('.')[0]}Adapter.cs");
                    foreach (var caller in sites.Where(item => item.Name == name && item.Role == "Caller"))
                    {
                        guide.Add($"    Caller {locations[caller.Site.Code]}");
                    }
                    continue;
                }
                guide.Add($"  Game calls {binding.Member} at {locations[binding.Code]}");
            }
        }
        files["Rules/README.txt"] = string.Join(Environment.NewLine, guide);
        if (files.ContainsKey("Contracts/README.txt"))
        {
            WriteGameplayMap(files, names.Where(name => IsGameplay(files, name)));
        }
    }
}
