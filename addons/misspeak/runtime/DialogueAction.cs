using Godot;
using Misscore;

namespace Misspeak;

/// <summary>Something that happens: one action, run until it no longer returns Running. Several are a stack.</summary>
[GlobalClass, Tool]
public partial class DialogueAction : DialogueStep {
    [Export]
    public MissNode Action { get; set; }

    public override bool HasWire => true;

    public override string ToString() => Action?.GetLabel() ?? "";
}
