using Godot;
using Misscore;

namespace Misspeak;

/// <summary>One condition node; it holds when it returns Success.</summary>
[GlobalClass, Tool]
public partial class DialogueCondition : DialogueCheck {
    [Export]
    public MissNode Condition { get; set; }

    public override string ToString() => Condition?.GetLabel() ?? "";
}
