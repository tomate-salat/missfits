#if TOOLS
using System.Linq;
using Godot;
using Misscore;
using Misscore.Editor;

namespace Misspeak.Editor;

/// <summary>
/// A check in the graph: a condition, or a combination of other checks. Its one output is wired,
/// dashed, into the inputs of lines, options, cases and combinations; a combination has an input of
/// its own that takes any number of wires.
/// </summary>
[Tool]
public partial class CheckNodeBox : MissGraphBox {
    public const string PartCheck = "check";
    public const string PartCombo = "combo";

    /// <summary>The box was right-clicked; the position is in screen coordinates.</summary>
    [Signal]
    public delegate void MenuRequestedEventHandler(StringName boxName, Vector2 screenPosition);

    /// <summary>The box was clicked, to inspect its condition.</summary>
    [Signal]
    public delegate void PickedEventHandler(StringName boxName);

    /// <summary>The mode button of a combination was pressed.</summary>
    [Signal]
    public delegate void ModeCycledEventHandler(StringName boxName);

    // Untyped so an assembly reload can restore it — see ReloadSafe.
    GodotObject _check;

    public DialogueCheck Check => ReloadSafe.Get<DialogueCheck>(ref _check);

    Label _value;
    Button _mode;

    public void Bind(DialogueCheck check) {
        _check = check;
        Name = check.Id;
        CustomMinimumSize = new Vector2(220, 0);
        AddThemeConstantOverride("separation", 2);
        Theme = ZoomFonts.ThemeFor(this);
        Restyle(false);

        var header = new HBoxContainer { Name = "Header", CustomMinimumSize = new Vector2(0, 20) };
        var kind = new Label { Name = "Kind", Text = check is DialogueCombination ? "Combination" : "Condition", MouseFilter = MouseFilterEnum.Pass, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        kind.AddThemeFontSizeOverride("font_size", 11);
        kind.AddThemeColorOverride("font_color", new Color(1, 1, 1, 0.6f));
        _value = new Label { Name = "Live", MouseFilter = MouseFilterEnum.Pass };
        _value.AddThemeFontSizeOverride("font_size", 11);
        header.AddChild(kind);
        header.AddChild(_value);
        AddChild(header);

        var row = new GraphRow();
        row.Build(check is DialogueCombination ? PartCombo : PartCheck, "");
        // A condition with a long summary would push the box wide; the whole of it is in the tooltip.
        row.GetNode<Label>("Line/Text").ClipText = true;
        row.GetNode<Label>("Line/Text").TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        row.Connect(GraphRow.SignalName.Picked, new Callable(this, MethodName.OnRowPicked));
        AddChild(row);

        if (check is DialogueCombination) {
            _mode = new Button { Name = "Mode", Flat = true, FocusMode = FocusModeEnum.None, TooltipText = "Holds when all, one or none of what is wired into it holds" };
            _mode.AddThemeFontSizeOverride("font_size", 12);
            _mode.Connect(BaseButton.SignalName.Pressed, new Callable(this, MethodName.OnModePressed));
            row.GetNode("Line").AddChild(_mode);
            row.GetNode("Line").MoveChild(_mode, 0);
        }
        HideTitlebar();
    }

    void Restyle(bool current) {
        var style = new StyleBoxFlat {
            BgColor = new Color("#2d2a24"),
            BorderColor = current ? GraphRow.Running : new Color("#5a4a26"),
            ContentMarginLeft = 12,
            ContentMarginRight = 12,
            ContentMarginTop = 3,
            ContentMarginBottom = 5,
        };
        style.SetBorderWidthAll(2);
        style.SetCornerRadiusAll(4);
        var selected = (StyleBoxFlat) style.Duplicate();
        selected.BorderColor = new Color("#8ab4f8");
        AddThemeStyleboxOverride("panel", style);
        AddThemeStyleboxOverride("panel_selected", selected);
    }

    public void Refresh(Dialogue dialogue) {
        if (Check is not { } check) return;
        FlattenTitlebar();
        var row = GetChildren().OfType<GraphRow>().First();
        switch (check) {
            case DialogueCondition condition:
                row.Show(SpeakLabels.Short(SpeakLabels.Runs(condition.Condition), 40), SpeakLabels.Problem(condition.Condition, dialogue), Selected);
                row.TooltipText = SpeakLabels.Runs(condition.Condition);
                break;
            case DialogueCombination combination:
                _mode.Text = SpeakLabels.Mode(combination.Mode);
                var problem = combination.InputIds.Count == 0 ? "nothing wired into it" : SpeakLabels.ChecksProblem(combination.InputIds, dialogue);
                row.Show($"{combination.InputIds.Count}", problem, Selected);
                break;
        }
        SetSlot(0, false, StepBox.CheckPort, StepBox.CheckColor, false, StepBox.CheckPort, StepBox.CheckColor);
        SetSlot(1, check is DialogueCombination, StepBox.CheckPort, StepBox.CheckColor, true, StepBox.CheckPort, StepBox.CheckColor);
    }

    /// <summary>The input of a combination; -1 for a condition, which takes none.</summary>
    public int InputPort => Check is DialogueCombination ? 0 : -1;

    /// <summary>While a game runs: whether the check held when the runner last looked, or null when not known.</summary>
    public void ShowHeld(bool? held) {
        _value.Text = held == null ? "" : held.Value ? "yes" : "no";
        _value.AddThemeColorOverride("font_color", held == true ? GraphRow.Success : GraphRow.Failure);
    }

    void OnRowPicked(string kind, string id) => EmitSignal(SignalName.Picked, Name);

    void OnModePressed() => EmitSignal(SignalName.ModeCycled, Name);

    public override void _GuiInput(InputEvent @event) {
        if (@event is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right } click) return;
        EmitSignal(SignalName.MenuRequested, Name, GetScreenPosition() + click.Position);
        AcceptEvent();
    }
}
#endif
