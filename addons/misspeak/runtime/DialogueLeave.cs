using Godot;

namespace Misspeak;

/// <summary>Leaves the innermost choice that repeats: the dialogue carries on below that choice.</summary>
[GlobalClass, Tool]
public partial class DialogueLeave : DialogueStep {
    public override bool TakesBelow => false;
}
