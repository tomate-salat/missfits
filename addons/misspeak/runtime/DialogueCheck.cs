using Godot;
using Misscore;

namespace Misspeak;

/// <summary>
/// A box that holds or does not: a <see cref="DialogueCondition"/> or a
/// <see cref="DialogueCombination"/>. Lines, options and cases name the checks they need by id, so
/// one check can serve many.
/// </summary>
[Tool]
public partial class DialogueCheck : MissResource {
    [Export]
    public string Id { get; set; } = BlackboardEntry.NewId();

    [Export]
    public Vector2 GraphPosition { get; set; }

    public override void _ValidateProperty(Godot.Collections.Dictionary property) {
        if (property["name"].AsString() is nameof(Id) or nameof(GraphPosition)) property["usage"] = (int) PropertyUsageFlags.Storage;
    }
}
