using System.Collections.Generic;
using System.Linq;
using Godot;
using Misscore;
using Misspeak.Legacy;

namespace Misspeak;

/// <summary>
/// An authored dialogue, saved as a single <c>.tres</c>: steps that hang under each other in stacks
/// and lead elsewhere by wires, and the checks that decide what is said, offered and taken. This is
/// a definition: it is never run directly, and any number of runners may play it, each on its own
/// copy.
/// </summary>
[GlobalClass, Tool]
public partial class Dialogue : MissResource, IBlackboardSource {
    [Export]
    public Godot.Collections.Array<DialogueStep> Steps { get; set; } = [];

    /// <summary>The conditions and combinations that lines, options and cases name by id.</summary>
    [Export]
    public Godot.Collections.Array<DialogueCheck> Checks { get; set; } = [];

    /// <summary>Waypoints for the wires of a graph editor. See <see cref="Destination"/>.</summary>
    [Export]
    public Godot.Collections.Array<MissReroute> Reroutes { get; set; } = [];

    /// <summary>The entry a dialogue starts at. Left empty, it is the first entry.</summary>
    [Export]
    public string StartId { get; set; } = "";

    [Export(PropertyHint.MultilineText)]
    public string Description { get; set; } = "";

    /// <summary>
    /// On, a line is translated with its speaker as the translation context, so the same words can
    /// be translated differently for different characters. Needs translations that carry contexts,
    /// i.e. gettext (<c>.po</c>) — a CSV translation has none, and would find nothing. Off by default.
    /// </summary>
    [Export]
    public bool SpeakerAsTranslationContext { get; set; }

    /// <summary>
    /// The values this dialogue works with: its actions and conditions link to entries by id through
    /// <see cref="BbParam{T}"/>, and its texts name them in <c>{braces}</c>.
    /// </summary>
    [Export]
    public Godot.Collections.Array<BlackboardEntry> Blackboard { get; set; } = [];

    // What a dialogue from before steps holds. Not exported: filled in when an older file is loaded,
    // never saved again, and used up by Upgrade.
    internal Godot.Collections.Array<LegacyDialogueSection> Sections { get; set; } = [];
    internal string StartSectionId { get; set; } = "";
    internal Godot.Collections.Array<DialogueSpeaker> Speakers { get; set; } = [];

    public override void _ValidateProperty(Godot.Collections.Dictionary property) {
        if (property["name"].AsString() is nameof(Blackboard) or nameof(StartId) or nameof(Reroutes) or nameof(Steps) or nameof(Checks)) {
            property["usage"] = (int) PropertyUsageFlags.Storage;
        }
    }

    // ---- finding ---------------------------------------------------------------------------

    public DialogueStep FindStep(string id) {
        if (string.IsNullOrEmpty(id)) return null;
        foreach (var step in Steps) {
            if (step?.Id == id) return step;
        }
        return null;
    }

    public DialogueCheck FindCheck(string id) {
        if (string.IsNullOrEmpty(id)) return null;
        foreach (var check in Checks) {
            if (check?.Id == id) return check;
        }
        return null;
    }

    public MissReroute FindReroute(string id) => MissReroute.Find(Reroutes, id);

    /// <summary>Where a wire leads, through any reroutes: a step, or null when it leads nowhere.</summary>
    public DialogueStep Destination(string wire) => FindStep(MissReroute.Resolve(Reroutes, wire));

    public IEnumerable<DialogueEntry> Entries => Steps.OfType<DialogueEntry>();

    /// <summary>The entry the dialogue starts at: the one marked, else the first.</summary>
    public DialogueEntry StartEntry => FindStep(StartId) as DialogueEntry ?? Entries.FirstOrDefault();

    public DialogueEntry FindEntryNamed(string name) => Entries.FirstOrDefault(entry => entry.Name == name);

    /// <summary>The step that <paramref name="step"/> hangs under, or null when it tops its stack.</summary>
    public DialogueStep Above(DialogueStep step)
        => step == null ? null : Steps.FirstOrDefault(other => other != null && other.Below == step.Id && other.TakesBelow);

    public IEnumerable<DialogueLine> Lines => Steps.OfType<DialogueLine>();

    // ---- older files -----------------------------------------------------------------------

    /// <summary>
    /// Brings a dialogue from an older file up to date in memory: sections become stacks of steps,
    /// speakers that were names become speakers. True when anything changed — the editor then wants
    /// it saved.
    /// </summary>
    public bool Upgrade() {
        var changed = LegacyUpgrade.Speakers(this);
        if (Sections.Any(section => section != null)) {
            LegacyUpgrade.Sections(this);
            changed = true;
        }
        Sections.Clear();
        StartSectionId = "";
        return changed;
    }

    public List<DialogueSpeaker> SpeakersUsed() {
        Upgrade();
        return [.. Lines.Select(line => line.SpokenBy).Where(speaker => speaker != null).Distinct()];
    }

    public string ContextOf(DialogueLine line) => SpeakerAsTranslationContext ? line?.SpokenBy?.Name ?? "" : "";

    // ---- nodes -----------------------------------------------------------------------------

    /// <summary>Every action and condition node of the dialogue, with what they hold.</summary>
    public IEnumerable<MissNode> AllNodes() {
        foreach (var step in Steps) {
            if (step is DialogueAction { Action: { } action }) {
                foreach (var node in Walk(action)) yield return node;
            }
        }
        foreach (var check in Checks) {
            if (check is DialogueCondition { Condition: { } condition }) {
                foreach (var node in Walk(condition)) yield return node;
            }
        }
    }

    static IEnumerable<MissNode> Walk(MissNode node) {
        if (node == null) yield break;
        yield return node;
        foreach (var child in node.Children) {
            foreach (var descendant in Walk(child)) yield return descendant;
        }
    }

    IEnumerable<IBbParamHost> IBlackboardSource.ParamHosts() => AllNodes();

    public void EnsureNodeIds() {
        foreach (var node in AllNodes()) node.EnsureId();
    }

    // ---- checking --------------------------------------------------------------------------

    /// <summary>The wires that leave a step, each with the name of the port it leaves by.</summary>
    public static IEnumerable<(string Port, string Wire)> WiresOf(DialogueStep step) {
        switch (step) {
            case DialogueChoice choice:
                foreach (var option in choice.Options) {
                    if (option != null) yield return ($"option:{option.Id}", option.Wire);
                }
                break;
            case DialogueBranch branch:
                foreach (var @case in branch.Cases) {
                    if (@case != null) yield return ($"case:{@case.Id}", @case.Wire);
                }
                yield return ("else", branch.ElseWire);
                break;
            case { HasWire: true }:
                yield return ("wire", step.Wire);
                break;
        }
    }

    /// <summary>The check ids a step's lines, options or cases name.</summary>
    public static IEnumerable<string> CheckIdsOf(DialogueStep step) => step switch {
        DialogueLine line => line.ConditionIds,
        DialogueChoice choice => choice.Options.Where(o => o != null).SelectMany(o => o.ConditionIds),
        DialogueBranch branch => branch.Cases.Where(c => c != null).SelectMany(c => c.ConditionIds),
        _ => [],
    };

    /// <summary>The steps reachable from <paramref name="starts"/> by stacks and wires.</summary>
    public HashSet<DialogueStep> Reachable(IEnumerable<string> starts) {
        var seen = new HashSet<DialogueStep>();
        var todo = new Stack<DialogueStep>(starts.Select(Destination).Where(s => s != null));
        while (todo.Count > 0) {
            var step = todo.Pop();
            if (!seen.Add(step)) continue;
            if (step.TakesBelow && FindStep(step.Below) is { } below) todo.Push(below);
            foreach (var (_, wire) in WiresOf(step)) {
                if (Destination(wire) is { } next) todo.Push(next);
            }
        }
        return seen;
    }

    /// <summary>
    /// Whether a choice that repeats has no way out: neither an end nor a leave can be reached from
    /// its options. One that repeats until all are picked always has one.
    /// </summary>
    public bool IsTrapped(DialogueChoice choice)
        => choice?.Mode == ChoiceMode.Repeat
           && !Reachable(choice.Options.Where(o => o != null).Select(o => o.Wire)).Any(step => step is DialogueEnd or DialogueLeave);

    /// <summary>Whether wiring <paramref name="input"/> into <paramref name="combination"/> would make it depend on itself.</summary>
    public bool WouldLoop(DialogueCombination combination, string input) {
        var todo = new Stack<string>([input]);
        var seen = new HashSet<string>();
        while (todo.Count > 0) {
            var id = todo.Pop();
            if (id == combination.Id) return true;
            if (!seen.Add(id) || FindCheck(id) is not DialogueCombination inner) continue;
            foreach (var next in inner.InputIds) todo.Push(next);
        }
        return false;
    }

    public string[] Validate() {
        var problems = new List<string>();
        if (!Steps.Any(s => s != null)) {
            problems.Add("The dialogue has no steps.");
            return [.. problems];
        }
        if (StartEntry == null) problems.Add("The dialogue has no entry to start at.");
        else if (!string.IsNullOrEmpty(StartId) && FindStep(StartId) is not DialogueEntry) problems.Add("The start entry no longer exists.");

        foreach (var step in Steps) {
            if (step == null) continue;
            var name = Describe(step);
            if (!string.IsNullOrEmpty(step.Below) && FindStep(step.Below) == null) problems.Add($"{name}: what hung under it no longer exists.");
            foreach (var (_, wire) in WiresOf(step)) {
                if (!string.IsNullOrEmpty(wire) && Destination(wire) == null) problems.Add($"{name}: a wire leads to a step that no longer exists, or a reroute that ends nowhere.");
            }
            foreach (var id in CheckIdsOf(step)) {
                if (FindCheck(id) == null) problems.Add($"{name}: names a condition that no longer exists.");
            }
            switch (step) {
                case DialogueAction { Action: null }:
                    problems.Add($"{name}: has no action.");
                    break;
                case DialogueChoice choice when !choice.Options.Any(o => o != null):
                    problems.Add($"{name}: has no options.");
                    break;
                case DialogueChoice choice when IsTrapped(choice):
                    problems.Add($"{name}: repeats, and no end or leave can be reached from it.");
                    break;
                case DialogueBranch branch when branch.Cases.Any(c => c != null && c.ConditionIds.Count == 0):
                    problems.Add($"{name}: a case without conditions is never taken.");
                    break;
            }
        }
        foreach (var check in Checks) {
            switch (check) {
                case DialogueCondition { Condition: null }:
                    problems.Add("A condition box has no condition.");
                    break;
                case DialogueCombination combination when combination.InputIds.Any(id => FindCheck(id) == null):
                    problems.Add("A combination names a condition that no longer exists.");
                    break;
            }
        }

        foreach (var node in AllNodes()) {
            foreach (var warning in node.GetConfigurationWarnings()) problems.Add($"{node.GetLabel()}: {warning}");
            foreach (var problem in LinkProblems(node)) problems.Add($"{node.GetLabel()}: {problem}");
        }
        return [.. problems];
    }

    static string Describe(DialogueStep step) => step switch {
        DialogueEntry entry => $"entry '{entry.Name}'",
        DialogueLine line => $"line '{Shorten(line.Text)}'",
        DialogueAction action => $"action '{action}'",
        DialogueChoice => "a choice",
        DialogueBranch => "a branch",
        _ => step.GetType().Name,
    };

    static string Shorten(string text) => text.Length <= 30 ? text : text[..30] + "…";

    public IEnumerable<string> LinkProblems(MissNode node) {
        if (node == null) yield break;
        foreach (var (member, param) in node.BlackboardParams()) {
            if (!param.IsLinked) continue;

            var entry = this.FindEntry(param.EntryId);
            if (entry == null) {
                yield return $"{member.Name} is linked to a blackboard entry that no longer exists ({param.EntryName})";
            }
            else if (!BbTypes.Accepts(member.ValueType, entry)) {
                var expected = BbTypes.Describe(member.ValueType);
                yield return $"{member.Name} expects {BbTypes.Label(expected.VariantType, expected.ClassName)}, " +
                             $"but {entry.Name} is {entry.TypeLabel}";
            }
        }
    }

    // ---- translation -----------------------------------------------------------------------

    public IEnumerable<(string Text, string Context)> TranslatableTexts() {
        Upgrade();
        var seen = new HashSet<(string, string)>();
        foreach (var step in Steps) {
            switch (step) {
                case DialogueLine line:
                    var speaker = line.SpokenBy?.Name;
                    if (!string.IsNullOrEmpty(speaker) && seen.Add((speaker, ""))) yield return (speaker, "");
                    if (!string.IsNullOrEmpty(line.Text) && seen.Add((line.Text, ContextOf(line)))) yield return (line.Text, ContextOf(line));
                    break;
                case DialogueChoice choice:
                    foreach (var option in choice.Options) {
                        if (!string.IsNullOrEmpty(option?.Text) && seen.Add((option.Text, ""))) yield return (option.Text, "");
                    }
                    break;
            }
        }
    }
}
