using Godot;
using Misscore;

namespace Misspeak;

/// <summary>
/// One box of a dialogue. Steps hang under each other in stacks, which run top to bottom
/// (<see cref="Below"/>), and lead elsewhere by wires, which are detours: the dialogue runs off
/// along the wire, and once nothing follows there, it comes back and carries on below the step the
/// wire left from.
/// </summary>
[Tool]
public partial class DialogueStep : MissResource {
    [Export]
    public string Id { get; set; } = BlackboardEntry.NewId();

    /// <summary>Where the box sits in the graph. A step that hangs under another is placed by that one instead.</summary>
    [Export]
    public Vector2 GraphPosition { get; set; }

    /// <summary>The step that hangs under this one in its stack, or empty.</summary>
    [Export]
    public string Below { get; set; } = "";

    /// <summary>
    /// The detour of an <see cref="DialogueEntry"/>, <see cref="DialogueLine"/> or
    /// <see cref="DialogueAction"/>: a step or a reroute, or empty. Choices and branches keep their
    /// wires with what they offer.
    /// </summary>
    [Export]
    public string Wire { get; set; } = "";

    /// <summary>Whether this kind of step has a wire of its own (<see cref="Wire"/>).</summary>
    public virtual bool HasWire => false;

    /// <summary>Whether anything can hang under this kind of step.</summary>
    public virtual bool TakesBelow => true;

    public override void _ValidateProperty(Godot.Collections.Dictionary property) {
        if (property["name"].AsString() is nameof(Id) or nameof(GraphPosition) or nameof(Below) or nameof(Wire)) {
            property["usage"] = (int) PropertyUsageFlags.Storage;
        }
    }
}
