using Godot;

namespace Misspeak;

/// <summary>Joins other checks, conditions or combinations, into one.</summary>
[GlobalClass, Tool]
public partial class DialogueCombination : DialogueCheck {
    [Export]
    public CombineMode Mode { get; set; } = CombineMode.All;

    [Export]
    public Godot.Collections.Array<string> InputIds { get; set; } = [];

    public override void _ValidateProperty(Godot.Collections.Dictionary property) {
        base._ValidateProperty(property);
        if (property["name"].AsString() is nameof(InputIds)) property["usage"] = (int) PropertyUsageFlags.Storage;
    }
}
