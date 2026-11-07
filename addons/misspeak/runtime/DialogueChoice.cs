using Godot;

namespace Misspeak;

/// <summary>The player picks one of the <see cref="Options"/> whose conditions hold. With none to offer, the dialogue carries on below.</summary>
[GlobalClass, Tool]
public partial class DialogueChoice : DialogueStep {
    [Export]
    public ChoiceMode Mode { get; set; } = ChoiceMode.Once;

    [Export]
    public Godot.Collections.Array<DialogueOption> Options { get; set; } = [];

    public DialogueOption FindOption(string id) {
        foreach (var option in Options) {
            if (option?.Id == id) return option;
        }
        return null;
    }
}
