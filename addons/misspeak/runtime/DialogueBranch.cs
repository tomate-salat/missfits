using Godot;

namespace Misspeak;

/// <summary>
/// Takes the detour of the first case whose conditions hold, else that of <see cref="ElseWire"/>,
/// and then carries on below: an "if" in the middle of a stack.
/// </summary>
[GlobalClass, Tool]
public partial class DialogueBranch : DialogueStep {
    [Export]
    public Godot.Collections.Array<DialogueCase> Cases { get; set; } = [];

    [Export]
    public string ElseWire { get; set; } = "";

    public DialogueCase FindCase(string id) {
        foreach (var @case in Cases) {
            if (@case?.Id == id) return @case;
        }
        return null;
    }

    public override void _ValidateProperty(Godot.Collections.Dictionary property) {
        base._ValidateProperty(property);
        if (property["name"].AsString() is nameof(ElseWire)) property["usage"] = (int) PropertyUsageFlags.Storage;
    }
}
