using Godot;

namespace Misspeak;

/// <summary>
/// Something said: shown, and the dialogue waits for the player to carry on. A line whose
/// conditions do not hold is skipped, its detour with it. A line without text says nothing and
/// only takes its detour.
/// </summary>
[GlobalClass, Tool]
public partial class DialogueLine : DialogueStep {
    /// <summary>Who says it — a speaker shared by every dialogue they speak in; or null.</summary>
    [Export]
    public DialogueSpeaker SpokenBy { get; set; }

    [Export(PropertyHint.MultilineText)]
    public string Text { get; set; } = "";

    /// <summary>The <see cref="DialogueCheck"/>s that have to hold for the line to be said.</summary>
    [Export]
    public Godot.Collections.Array<string> ConditionIds { get; set; } = [];

    public override bool HasWire => true;

    public override void _ValidateProperty(Godot.Collections.Dictionary property) {
        base._ValidateProperty(property);
        if (property["name"].AsString() is nameof(ConditionIds)) property["usage"] = (int) PropertyUsageFlags.Storage;
    }

    public override string ToString() => string.IsNullOrEmpty(SpokenBy?.Name) ? Text : $"{SpokenBy.Name}: {Text}";
}
