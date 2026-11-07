#if TOOLS
using System.Linq;
using Godot;
using Misscore;
using Misscore.Editor;

namespace Misspeak.Editor;

/// <summary>
/// One step of a dialogue in the graph, kept small: a line, an entry, an action or an end is one
/// row, with the input its wires arrive at on the left and the output its detour leaves by on the
/// right; its kind shows as the stripe down its side. A choice or a branch has a header, which takes
/// the wires, and a row per option or case, each with an input for checks and its own output.
/// <para>
/// Every row names its part (<see cref="GraphRow.Kind"/> and <see cref="GraphRow.Id"/>): <c>wire</c>
/// for the detour of an entry, line or action, <c>option</c> and <c>case</c> by id, <c>else</c>;
/// <c>text</c> for a line's words. Ports are looked up by part, never kept: GraphEdit numbers them
/// by the slots that have one, so the numbers follow the rows.
/// </para>
/// </summary>
[Tool]
public partial class StepBox : MissGraphBox {
    /// <summary>Port type of the wires a dialogue runs along.</summary>
    public const int FlowPort = 0;

    /// <summary>Port type of the dashed wires that hand a check to an input.</summary>
    public const int CheckPort = 1;

    public const string PartWire = "wire";
    public const string PartText = "text";
    public const string PartOption = "option";
    public const string PartCase = "case";
    public const string PartElse = "else";
    public const string PartAdd = "add";
    public const string PartAction = "action";
    public const string PartSpeaker = "speaker";
    public const string PartTitle = "name";

    public static readonly Color FlowColor = new("#d0d3d8");
    public static readonly Color CheckColor = new("#e3b341");
    static readonly Color Edge = new("#3b3f46");
    static readonly Color SelectedEdge = new("#8ab4f8");

    public static Color KindColor(DialogueStep step) => step switch {
        DialogueLine => new Color("#7f77dd"),
        DialogueChoice => new Color("#1d9e75"),
        DialogueBranch => new Color("#d4537e"),
        DialogueAction => new Color("#d85a30"),
        _ => new Color("#888780"),
    };

    /// <summary>The box was right-clicked away from its rows; the position is in screen coordinates.</summary>
    [Signal]
    public delegate void MenuRequestedEventHandler(StringName boxName, Vector2 screenPosition);

    /// <summary>A part of the box was clicked — or the box itself, with an empty kind.</summary>
    [Signal]
    public delegate void PartPickedEventHandler(StringName boxName, string kind, string id);

    /// <summary>A part was right-clicked.</summary>
    [Signal]
    public delegate void PartMenuRequestedEventHandler(StringName boxName, string kind, string id, Vector2 screenPosition);

    /// <summary>A part was double-clicked: the graph decides whether there is anything to type.</summary>
    [Signal]
    public delegate void PartActivatedEventHandler(StringName boxName, string kind, string id);

    /// <summary>Typing into a part was finished with <paramref name="text"/>; <paramref name="onward"/> when Enter asked for what comes next.</summary>
    [Signal]
    public delegate void PartTypedEventHandler(StringName boxName, string kind, string id, string text, bool onward);

    /// <summary>The mode button of a choice was pressed.</summary>
    [Signal]
    public delegate void ModeCycledEventHandler(StringName boxName);

    // Untyped so an assembly reload can restore it — see ReloadSafe.
    GodotObject _step;

    public DialogueStep Step => ReloadSafe.Get<DialogueStep>(ref _step);

    public string PickedKind { get; private set; } = "";
    public string PickedId { get; private set; } = "";

    /// <summary>Whether a running game last reported the dialogue to be at this step.</summary>
    public bool IsCurrent { get; private set; }

    /// <summary>Whether the step has a header: a choice or a branch, which have rows below it. Every other step is one row.</summary>
    public static bool HasHeader(DialogueStep step) => step is DialogueChoice or DialogueBranch;

    /// <summary>The one row of an end or a leave.</summary>
    public const string PartEnd = "end";

    Label _kind;
    Label _speaker;
    Label _warning;
    Button _mode;

    /// <summary>Who says a line, as the box shows it — or null for a box that is no line.</summary>
    public string SpeakerText => _speaker?.Text;

    public void Bind(DialogueStep step) {
        _step = step;
        Name = step.Id;
        CustomMinimumSize = new Vector2(200, 0);
        AddThemeConstantOverride("separation", 1);
        Theme = ZoomFonts.ThemeFor(this);
        Restyle();

        if (HasHeader(step)) {
            var header = new HBoxContainer { Name = "Header", CustomMinimumSize = new Vector2(0, 18) };
            header.AddThemeConstantOverride("separation", 4);
            _kind = new Label { Name = "Kind", MouseFilter = MouseFilterEnum.Pass, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            _kind.AddThemeFontSizeOverride("font_size", 11);
            _kind.AddThemeColorOverride("font_color", new Color(1, 1, 1, 0.6f));
            header.AddChild(_kind);
            if (step is DialogueChoice) {
                _mode = SmallButton("Mode", "What happens once the detour of the option picked is through: go on below, offer the choice again, or offer it again without what was picked");
                _mode.Connect(BaseButton.SignalName.Pressed, new Callable(this, MethodName.OnModePressed));
                header.AddChild(_mode);
            }
            _warning = new Label { Name = "Warning", MouseFilter = MouseFilterEnum.Pass };
            _warning.AddThemeColorOverride("font_color", new Color("#ffd24a"));
            header.AddChild(_warning);
            var add = SmallButton("Add", step is DialogueChoice ? "Add an option" : "Add a case");
            add.Text = "+";
            add.Connect(BaseButton.SignalName.Pressed, new Callable(this, MethodName.OnAddPressed));
            header.AddChild(add);
            AddChild(header);
        }

        switch (step) {
            case DialogueEntry:
                AddRow(PartWire, "");
                break;
            case DialogueLine:
                var text = AddRow(PartText, "");
                // Who says it leads the row, in the colour of lines; a double-click on it changes them.
                _speaker = new Label { Name = "Speaker", MouseFilter = MouseFilterEnum.Ignore };
                _speaker.AddThemeFontSizeOverride("font_size", 12);
                _speaker.AddThemeColorOverride("font_color", KindColor(step).Lightened(0.35f));
                if (BlackboardStyles.BoldFont() is { } bold) _speaker.AddThemeFontOverride("font", ZoomFonts.Sharp(bold));
                text.GetNode("Line").AddChild(_speaker);
                text.GetNode("Line").MoveChild(_speaker, 0);
                text.Connect(Control.SignalName.GuiInput, new Callable(this, MethodName.OnLineInput));
                break;
            case DialogueAction:
                AddRow(PartAction, "");
                break;
            case DialogueChoice choice:
                foreach (var option in choice.Options) {
                    if (option != null) AddRow(PartOption, option.Id);
                }
                break;
            case DialogueBranch branch:
                foreach (var @case in branch.Cases) {
                    if (@case != null) AddRow(PartCase, @case.Id);
                }
                AddRow(PartElse, "");
                break;
            default:
                AddRow(PartEnd, "");
                break;
        }

        Connect(GraphElement.SignalName.NodeDeselected, new Callable(this, MethodName.OnDeselected));
        HideTitlebar();
    }

    static Button SmallButton(string name, string tooltip) {
        var button = new Button { Name = name, Flat = true, FocusMode = FocusModeEnum.None, TooltipText = tooltip };
        button.AddThemeFontSizeOverride("font_size", 11);
        foreach (var state in new[] { "normal", "hover", "pressed", "focus" }) {
            var style = new StyleBoxFlat { BgColor = new Color(1, 1, 1, state == "hover" ? 0.1f : 0.04f), ContentMarginLeft = 5, ContentMarginRight = 5 };
            style.SetCornerRadiusAll(3);
            button.AddThemeStyleboxOverride(state, style);
        }
        return button;
    }

    GraphRow AddRow(string kind, string id) {
        var row = new GraphRow();
        row.Build(kind, id, 0);
        row.CustomMinimumSize = new Vector2(0, 18);
        row.Connect(GraphRow.SignalName.Picked, new Callable(this, MethodName.OnRowPicked));
        row.Connect(GraphRow.SignalName.MenuRequested, new Callable(this, MethodName.OnRowMenu));
        row.Connect(GraphRow.SignalName.Activated, new Callable(this, MethodName.OnRowActivated));
        AddChild(row);
        return row;
    }

    public GraphRow Row(string kind, string id = "") => GetChildren().OfType<GraphRow>().FirstOrDefault(r => r.Kind == kind && r.Id == (id ?? ""));

    bool _joinedAbove;
    bool _joinedBelow;

    /// <summary>Says whether a box hangs right above or below this one in its stack.</summary>
    public void JoinStack(bool above, bool below) {
        if (_joinedAbove == above && _joinedBelow == below) return;
        (_joinedAbove, _joinedBelow) = (above, below);
        Restyle();
    }

    void Restyle() {
        AddThemeStyleboxOverride("panel", Outline(selected: false));
        AddThemeStyleboxOverride("panel_selected", Outline(selected: true));
    }

    StyleBoxFlat Outline(bool selected) {
        var style = new StyleBoxFlat {
            BgColor = selected ? new Color("#31353c") : new Color("#2a2d32"),
            BorderColor = IsCurrent ? GraphRow.Running : selected ? SelectedEdge : Edge,
            ContentMarginLeft = 10,
            ContentMarginRight = 10,
            ContentMarginTop = 3,
            ContentMarginBottom = 3,
        };
        style.SetBorderWidthAll(1);
        // The kind shows as a stripe down the left.
        style.BorderWidthLeft = 4;
        style.SetCornerRadiusAll(4);
        // Where boxes of a stack meet, they meet square, so the stack reads as one.
        if (_joinedAbove) style.CornerRadiusTopLeft = style.CornerRadiusTopRight = 0;
        if (_joinedBelow) style.CornerRadiusBottomLeft = style.CornerRadiusBottomRight = 0;
        return style;
    }

    public override void _Draw() {
        base._Draw();
        // The stripe in the kind's colour, over the left edge of the outline.
        if (Step is { } step) DrawRect(new Rect2(0, 1, 4, Size.Y - 2), KindColor(step));
    }

    // ---- reading ---------------------------------------------------------------------------

    /// <summary>Re-reads what the step holds. No row is created or freed.</summary>
    public void Refresh(Dialogue dialogue) {
        var step = Step;
        if (step == null) return;

        FlattenTitlebar();
        if (_kind != null) _kind.Text = step is DialogueChoice ? "Choice" : "Branch";
        Title = step.GetType().Name;
        if (_mode != null && step is DialogueChoice choice) _mode.Text = SpeakLabels.Mode(choice.Mode);
        if (_speaker != null && step is DialogueLine said) _speaker.Text = SpeakLabels.Speaker(said);

        var problem = step switch {
            DialogueChoice c when dialogue?.IsTrapped(c) == true => "repeats, and no end or leave can be reached from its options",
            DialogueChoice c when !c.Options.Any(o => o != null) => "has no options",
            _ => "",
        };
        if (_warning != null) {
            _warning.Text = problem == "" ? "" : "⚠";
            _warning.TooltipText = problem;
        }

        // Slots follow the children. A header takes the wires that arrive; a step of one row takes
        // them on that row. Rows send detours on to the right; options and cases take checks on the left.
        var first = 0;
        if (HasHeader(step)) {
            SetSlot(0, true, FlowPort, FlowColor, false, FlowPort, FlowColor);
            first = 1;
        }
        for (var slot = first; slot < GetChildCount(); slot++) {
            if (GetChild(slot) is not GraphRow row) continue;
            var (text, warning, checks, leaves) = Read(row, step, dialogue);
            row.Show(text, warning, IsPicked(row));
            if (slot == 0) SetSlot(0, step is not DialogueEntry, FlowPort, FlowColor, leaves, FlowPort, FlowColor);
            else SetSlot(slot, checks, CheckPort, CheckColor, leaves, FlowPort, FlowColor);
        }
    }

    (string Text, string Warning, bool Checks, bool Leaves) Read(GraphRow row, DialogueStep step, Dialogue dialogue) {
        switch (row.Kind) {
            case PartWire when step is DialogueEntry entry:
                var name = string.IsNullOrEmpty(entry.Name) ? "(unnamed)" : entry.Name;
                var twice = dialogue != null && dialogue.Entries.Count(e => e.Name == entry.Name) > 1 ? "another entry has the same name" : "";
                return ($"{(dialogue?.StartEntry == entry ? "▶" : "▷")} {name}", Join(twice, SpeakLabels.WireProblem(entry.Wire, dialogue)), false, true);
            case PartText when step is DialogueLine line:
                var gate = line.ConditionIds.Count == 0 ? "" : $"   if {SpeakLabels.Checks(line.ConditionIds, dialogue)}";
                return (SpeakLabels.Says(line, dialogue) + gate, Join(SpeakLabels.WireProblem(line.Wire, dialogue), SpeakLabels.ChecksProblem(line.ConditionIds, dialogue)), false, true);
            case PartAction when step is DialogueAction action:
                return ($"▸ {SpeakLabels.Runs(action.Action)}", Join(SpeakLabels.Problem(action.Action, dialogue), SpeakLabels.WireProblem(action.Wire, dialogue)), false, true);
            case PartOption when step is DialogueChoice choice && choice.FindOption(row.Id) is { } option:
                var shown = option.ConditionIds.Count == 0 ? "" : $"   if {SpeakLabels.Checks(option.ConditionIds, dialogue)}";
                return (SpeakLabels.Option(option) + shown, Join(SpeakLabels.WireProblem(option.Wire, dialogue), SpeakLabels.ChecksProblem(option.ConditionIds, dialogue)), true, true);
            case PartCase when step is DialogueBranch branch && branch.FindCase(row.Id) is { } @case:
                var when = @case.ConditionIds.Count == 0 ? "if ?" : $"if {SpeakLabels.Checks(@case.ConditionIds, dialogue)}";
                var never = @case.ConditionIds.Count == 0 ? "never taken: wire a condition into it" : "";
                return (when, Join(never, SpeakLabels.WireProblem(@case.Wire, dialogue), SpeakLabels.ChecksProblem(@case.ConditionIds, dialogue)), true, true);
            case PartElse when step is DialogueBranch branch:
                return ("otherwise", SpeakLabels.WireProblem(branch.ElseWire, dialogue), false, true);
            case PartEnd:
                return (step is DialogueEnd ? "■ End" : "⏏ Leave choice", "", false, false);
            default:
                return (row.Text, "", false, false);
        }
    }

    static string Join(params string[] problems) => string.Join("\n", problems.Where(p => !string.IsNullOrEmpty(p)));

    // ---- ports -----------------------------------------------------------------------------

    /// <summary>The output port of a part — <c>wire</c>, <c>option:id</c>, <c>case:id</c>, <c>else</c> — or -1.</summary>
    public int OutputPortOf(string part) {
        var port = 0;
        for (var slot = 0; slot < GetChildCount(); slot++) {
            if (!IsSlotEnabledRight(slot)) continue;
            if (OutputPartOf(slot) == part) return port;
            port++;
        }
        return -1;
    }

    /// <summary>The part an output port belongs to, or null.</summary>
    public string PartOfOutput(int port) {
        for (var slot = 0; slot < GetChildCount(); slot++) {
            if (!IsSlotEnabledRight(slot)) continue;
            if (port-- == 0) return OutputPartOf(slot);
        }
        return null;
    }

    /// <summary>
    /// The input a part takes checks at — <c>text</c>, <c>option:id</c>, <c>case:id</c> — or -1. A
    /// line takes them at the one input it has, where the wires that lead to it arrive as well.
    /// </summary>
    public int CheckPortOf(string part) {
        if (Step is DialogueLine) return part == PartText ? ArrivalPort : -1;
        var port = 0;
        for (var slot = 0; slot < GetChildCount(); slot++) {
            if (!IsSlotEnabledLeft(slot)) continue;
            if (slot > 0 && PartOf(slot) == part) return port;
            port++;
        }
        return -1;
    }

    /// <summary>The part an input port takes checks for: <c>text</c> at a line's one input, empty where only wires arrive.</summary>
    public string PartOfInput(int port) {
        if (Step is DialogueLine) return port == ArrivalPort ? PartText : null;
        for (var slot = 0; slot < GetChildCount(); slot++) {
            if (!IsSlotEnabledLeft(slot)) continue;
            if (port-- == 0) return slot == 0 ? "" : PartOf(slot);
        }
        return null;
    }

    /// <summary>The input port wires arrive at, or -1 for an entry, which has none.</summary>
    public int ArrivalPort => GetChildCount() > 0 && IsSlotEnabledLeft(0) ? 0 : -1;

    string PartOf(int slot) => GetChild(slot) is GraphRow row ? PartName(row.Kind, row.Id) : "";

    /// <summary>The part an output belongs to: the row of an entry, line or action leaves by its step's one wire.</summary>
    string OutputPartOf(int slot) => GetChild(slot) is GraphRow { Kind: PartText or PartAction or PartWire } ? PartWire : PartOf(slot);

    public static string PartName(string kind, string id) => string.IsNullOrEmpty(id) ? kind : $"{kind}:{id}";

    // ---- picking ---------------------------------------------------------------------------

    bool IsPicked(GraphRow row) => Selected && PickedKind == row.Kind && PickedId == row.Id;

    /// <summary>Marks a row — or the step itself, with an empty kind — as what is being inspected.</summary>
    public void ShowPicked(string kind, string id) {
        PickedKind = kind ?? "";
        PickedId = id ?? "";
        foreach (var row in GetChildren().OfType<GraphRow>()) row.Show(row.Text, row.Warning, IsPicked(row));
    }

    void OnDeselected() => ShowPicked("", "");

    void OnRowPicked(string kind, string id) => EmitSignal(SignalName.PartPicked, Name, kind, id);

    void OnRowMenu(string kind, string id, Vector2 screenPosition) => EmitSignal(SignalName.PartMenuRequested, Name, kind, id, screenPosition);

    void OnRowActivated(string kind, string id) {
        // An entry's row is its name.
        if (kind == PartWire && Step is DialogueEntry) kind = PartTitle;
        EmitSignal(SignalName.PartActivated, Name, kind, id);
    }

    void OnModePressed() => EmitSignal(SignalName.ModeCycled, Name);

    void OnAddPressed() => EmitSignal(SignalName.PartActivated, Name, PartAdd, "");

    /// <summary>A double-click on who says a line types them; anywhere else on the row, the text.</summary>
    public void OnLineInput(InputEvent @event) {
        if (@event is not InputEventMouseButton { Pressed: true, DoubleClick: true, ButtonIndex: MouseButton.Left } click || _speaker == null) return;
        if (Row(PartText) is not { } row || !_speaker.GetGlobalRect().Grow(2).HasPoint(row.GetGlobalTransform() * click.Position)) return;
        GetViewport()?.SetInputAsHandled();
        EmitSignal(SignalName.PartActivated, Name, PartSpeaker, "");
    }

    public override void _GuiInput(InputEvent @event) {
        if (@event is not InputEventMouseButton { Pressed: true } click) return;

        if (click.ButtonIndex == MouseButton.Left) {
            // A click on the box that is not on a row goes back to the step itself.
            if (PickedKind != "") EmitSignal(SignalName.PartPicked, Name, "", "");
        }
        else if (click.ButtonIndex == MouseButton.Right) {
            EmitSignal(SignalName.MenuRequested, Name, GetScreenPosition() + click.Position);
            AcceptEvent();
        }
    }

    // ---- live --------------------------------------------------------------------------------

    /// <summary>Opacity of a step the running dialogue is not at.</summary>
    public const float DimmedAlpha = 0.5f;

    public void ShowLive(bool current, bool running) {
        IsCurrent = current;
        Modulate = new Color(1, 1, 1, current ? 1f : DimmedAlpha);
        Restyle();
        foreach (var row in GetChildren().OfType<GraphRow>()) {
            row.ShowStatus(current && running && row.Kind is PartText or PartAction ? MissStatus.Running : null);
        }
    }

    public void ClearLive() {
        IsCurrent = false;
        Modulate = Colors.White;
        Restyle();
        foreach (var row in GetChildren().OfType<GraphRow>()) row.ShowStatus(null);
    }

    // ---- typing ------------------------------------------------------------------------------

    /// <summary>The field open for typing, if any.</summary>
    public Control Typing { get; private set; }

    string _typingKind = "";
    string _typingId = "";

    /// <summary>
    /// Opens a field over a part to type into, holding <paramref name="text"/>. Enter finishes it —
    /// Shift+Enter breaks the line where <paramref name="multiline"/> — Escape drops it, and so does
    /// clicking elsewhere, which keeps what was typed.
    /// </summary>
    public void BeginTyping(string kind, string id, string text, bool multiline) {
        EndTyping(keep: false);
        Control host = kind switch { PartSpeaker => _speaker, PartTitle => Row(PartWire), _ => Row(kind, id) };
        if (host == null) return;

        _typingKind = kind;
        _typingId = id ?? "";
        Control field;
        if (multiline) {
            var edit = new TextEdit {
                Text = text,
                WrapMode = TextEdit.LineWrappingMode.Boundary,
                ScrollFitContentHeight = true,
                CustomMinimumSize = new Vector2(200, 0),
            };
            edit.Connect(Control.SignalName.GuiInput, new Callable(this, MethodName.OnTypingInput));
            edit.Connect(Control.SignalName.FocusExited, new Callable(this, MethodName.OnTypingLeft));
            field = edit;
        }
        else {
            var line = new LineEdit { Text = text, SelectAllOnFocus = true, CustomMinimumSize = new Vector2(120, 0) };
            line.Connect(Control.SignalName.GuiInput, new Callable(this, MethodName.OnTypingInput));
            line.Connect(Control.SignalName.FocusExited, new Callable(this, MethodName.OnTypingLeft));
            field = line;
        }
        field.Name = "Typing";
        field.AddThemeFontSizeOverride("font_size", 12);

        if (host is GraphRow row) {
            row.GetNode<Control>("Line").Visible = false;
            row.AddChild(field);
        }
        else {
            host.Visible = false;
            host.GetParent().AddChild(field);
            host.GetParent().MoveChild(field, host.GetIndex() + 1);
            field.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        }
        Typing = field;
        field.GrabFocus();
        if (field is TextEdit area) area.SelectAll();
    }

    public void OnTypingInput(InputEvent @event) {
        if (@event is not InputEventKey { Pressed: true } key) return;
        switch (key.Keycode) {
            case Key.Escape:
                GetViewport()?.SetInputAsHandled();
                EndTyping(keep: false);
                break;
            case Key.Enter or Key.KpEnter when !key.ShiftPressed:
                GetViewport()?.SetInputAsHandled();
                EndTyping(keep: true, onward: true);
                break;
            case Key.Tab:
                GetViewport()?.SetInputAsHandled();
                EndTyping(keep: true);
                break;
        }
    }

    public void OnTypingLeft() => EndTyping(keep: true);

    /// <summary>Closes the field, telling what was typed unless <paramref name="keep"/> is off.</summary>
    public void EndTyping(bool keep, bool onward = false) {
        var field = Typing;
        if (field == null) return;
        Typing = null;

        var text = field switch {
            TextEdit edit => edit.Text,
            LineEdit line => line.Text,
            _ => "",
        };
        if (field.GetParent() is GraphRow row) row.GetNode<Control>("Line").Visible = true;
        else if (_typingKind == PartSpeaker && _speaker != null) _speaker.Visible = true;
        field.QueueFree();
        if (field.IsInsideTree()) field.GetParent().RemoveChild(field);

        if (keep) EmitSignal(SignalName.PartTyped, Name, _typingKind, _typingId, text, onward);
    }
}
#endif
