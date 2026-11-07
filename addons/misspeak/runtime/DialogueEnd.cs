using Godot;

namespace Misspeak;

/// <summary>Ends the whole dialogue on the spot, however deep in detours it is.</summary>
[GlobalClass, Tool]
public partial class DialogueEnd : DialogueStep {
    public override bool TakesBelow => false;
}
