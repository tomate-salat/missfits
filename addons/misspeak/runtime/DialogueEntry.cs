using Godot;

namespace Misspeak;

/// <summary>Where a dialogue can be started, by its <see cref="Name"/>. Which entry it starts at by default the dialogue says.</summary>
[GlobalClass, Tool]
public partial class DialogueEntry : DialogueStep {
    [Export]
    public string Name { get; set; } = "";

    public override bool HasWire => true;

    public override string ToString() => Name;
}
