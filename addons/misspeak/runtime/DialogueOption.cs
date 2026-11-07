using Godot;
using Misscore;

namespace Misspeak;

/// <summary>One option of a <see cref="DialogueChoice"/>: offered while its conditions hold; once picked, its <see cref="Wire"/> is the detour.</summary>
[GlobalClass, Tool]
public partial class DialogueOption : MissResource {
    [Export]
    public string Id { get; set; } = BlackboardEntry.NewId();

    [Export(PropertyHint.MultilineText)]
    public string Text { get; set; } = "";

    [Export]
    public Godot.Collections.Array<string> ConditionIds { get; set; } = [];

    [Export]
    public string Wire { get; set; } = "";

    public override void _ValidateProperty(Godot.Collections.Dictionary property) {
        if (property["name"].AsString() is nameof(Id) or nameof(ConditionIds) or nameof(Wire)) property["usage"] = (int) PropertyUsageFlags.Storage;
    }

    public override string ToString() => Text;
}
