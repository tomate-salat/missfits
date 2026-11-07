using Godot;
using Misscore;

namespace Misspeak;

/// <summary>One case of a <see cref="DialogueBranch"/>: taken when it has conditions and all of them hold.</summary>
[GlobalClass, Tool]
public partial class DialogueCase : MissResource {
    [Export]
    public string Id { get; set; } = BlackboardEntry.NewId();

    [Export]
    public Godot.Collections.Array<string> ConditionIds { get; set; } = [];

    [Export]
    public string Wire { get; set; } = "";

    public override void _ValidateProperty(Godot.Collections.Dictionary property) {
        if (property["name"].AsString() is nameof(Id) or nameof(ConditionIds) or nameof(Wire)) property["usage"] = (int) PropertyUsageFlags.Storage;
    }
}
