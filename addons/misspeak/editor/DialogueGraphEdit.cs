#if TOOLS
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Misscore;
using Misscore.Editor;

namespace Misspeak.Editor;

/// <summary>
/// The authoring surface of a dialogue: a box per step and per check. Steps hang under each other in
/// stacks — dragged close below another box, a box snaps in there; dragged away, it takes what hangs
/// below it along. Wires are detours, drawn as connections of the graph; checks hand themselves to
/// lines, options, cases and combinations along dashed wires, which no step ever follows.
/// <para>
/// Every change goes through <see cref="Commit"/>, which records a before/after snapshot with the
/// editor's undo manager. Texts are typed in the boxes; the parameters of actions and conditions are
/// edited in the Inspector, which keeps its own undo steps.
/// </para>
/// </summary>
[Tool]
public partial class DialogueGraphEdit : MissGraphEdit {
    /// <summary>The dialogue resource was changed and needs saving.</summary>
    [Signal]
    public delegate void DialogueDirtiedEventHandler();

    /// <summary>What is selected changed. Listeners read the actual selection themselves.</summary>
    [Signal]
    public delegate void SelectionMovedEventHandler();

    /// <summary>An edit was refused, with a short message saying why.</summary>
    [Signal]
    public delegate void EditRejectedEventHandler(string reason);

    /// <summary>
    /// Undo or redo reached an edit of a dialogue other than the open one. Expected to open that
    /// dialogue right away, before the signal returns.
    /// </summary>
    [Signal]
    public delegate void DialogueRequestedEventHandler(Resource dialogue);

    /// <summary>How close below a box another one has to be dropped to snap in under it, in graph units.</summary>
    public const float SnapReach = 36f;

    // Untyped so an assembly reload can restore them — see ReloadSafe.
    GodotObject _dialogue;
    GodotObject _picker;
    GodotObject _search;
    GodotObject _dashed;

    public Dialogue Dialogue => ReloadSafe.Get<Dialogue>(ref _dialogue);

    /// <summary>The node picker shared with the other Missfits editors, for changing what an action or condition box holds.</summary>
    public CreateNodeDialog Picker => ReloadSafe.Get<CreateNodeDialog>(ref _picker);

    /// <summary>"What goes here?"</summary>
    public StepSearch Search => ReloadSafe.Get<StepSearch>(ref _search);

    /// <summary>The dashed wires of the checks.</summary>
    public DashedWireOverlay Dashed => ReloadSafe.Get<DashedWireOverlay>(ref _dashed);

    internal const int MenuAdd = 0;
    internal const int MenuAddReroute = 1;
    internal const int MenuAddPort = 2;
    internal const int MenuCutWire = 3;
    internal const int MenuCutCheck = 4;
    internal const int MenuDelete = 5;
    internal const int MenuDuplicate = 6;
    internal const int MenuSetStart = 7;
    internal const int MenuTakeOut = 8;
    internal const int MenuTogglePort = 9;
    internal const int MenuRowUp = 10;
    internal const int MenuRowDown = 11;
    internal const int MenuRowDelete = 12;
    internal const int MenuUnwireChecks = 13;
    internal const int MenuChangeNode = 14;
    internal const int MenuType = 15;

    PopupMenu _menu;
    bool _rebuilding;
    bool _rebuildQueued;
    bool _layoutQueued;
    Vector2 _menuPosition;
    StringName _menuBox;
    string _menuKind = "";
    string _menuId = "";
    StringName _menuWireFrom;
    int _menuWirePort;
    DashedWire? _menuDashed;

    /// <summary>Where a box made by the search goes, and what it is wired to: a step's output, a check input, or a check's output.</summary>
    Vector2 _searchAt;
    string _searchFrom = "";
    string _searchFromPart = "";
    string _searchInto = "";
    string _searchIntoPart = "";
    string _searchCheckFrom = "";

    /// <summary>Where the boxes being dragged started, by name.</summary>
    readonly Godot.Collections.Dictionary<StringName, Vector2> _dragStart = [];

    /// <summary>A part to start typing into once the graph is rebuilt: box, kind, id.</summary>
    string _typeNextBox = "";
    string _typeNextKind = "";
    string _typeNextId = "";

    /// <summary>What the graph was last built from, so an edit made elsewhere is noticed.</summary>
    string _builtFrom = "";

    public override void _Ready() {
        base._Ready();
        RightDisconnects = false;
        ShowArrangeButton = false;
        MinimapEnabled = false;
        AddValidConnectionType(StepBox.CheckPort, StepBox.CheckPort);
        // A line has one input, for the wires that lead to it and the checks that decide on it.
        AddValidConnectionType(StepBox.CheckPort, StepBox.FlowPort);

        _menu = new PopupMenu { Name = "Menu" };
        AddChild(_menu, false, InternalMode.Back);
        _menu.Connect(PopupMenu.SignalName.IdPressed, new Callable(this, MethodName.OnMenuIdPressed));

        // Internal, so they never show up in the child scans that drive the graph.
        var picker = new CreateNodeDialog { Name = "Picker" };
        _picker = picker;
        AddChild(picker, false, InternalMode.Back);
        picker.Connect(CreateNodeDialog.SignalName.TypeChosen, new Callable(this, MethodName.OnTypeChosen));

        var search = new StepSearch { Name = "Search" };
        _search = search;
        AddChild(search, false, InternalMode.Back);
        search.Connect(StepSearch.SignalName.Chosen, new Callable(this, MethodName.OnSearchChosen));

        var dashed = new DashedWireOverlay { WireColor = StepBox.CheckColor };
        _dashed = dashed;
        AddChild(dashed);
        PlaceOverlays();

        Wire(GraphEdit.SignalName.ConnectionRequest, MethodName.OnConnectionRequest);
        Wire(GraphEdit.SignalName.DisconnectionRequest, MethodName.OnDisconnectionRequest);
        Wire(GraphEdit.SignalName.ConnectionToEmpty, MethodName.OnConnectionToEmpty);
        Wire(GraphEdit.SignalName.ConnectionFromEmpty, MethodName.OnConnectionFromEmpty);
        Wire(GraphEdit.SignalName.PopupRequest, MethodName.OnPopupRequest);
        Wire(GraphEdit.SignalName.DeleteNodesRequest, MethodName.OnDeleteNodesRequest);
        Wire(GraphEdit.SignalName.DuplicateNodesRequest, MethodName.OnDuplicateNodesRequest);
        Wire(GraphEdit.SignalName.BeginNodeMove, MethodName.OnBeginNodeMove);
        Wire(GraphEdit.SignalName.EndNodeMove, MethodName.OnEndNodeMove);
        Wire(GraphEdit.SignalName.NodeSelected, MethodName.OnNodeSelected);
        Wire(GraphEdit.SignalName.NodeDeselected, MethodName.OnNodeDeselected);
    }

    void Wire(StringName signal, StringName method) => Connect(signal, new Callable(this, method));

    /// <summary>Keeps both overlays right above the plain wires, beneath the boxes.</summary>
    void PlaceOverlays() {
        PlaceWireOverlay();
        var layer = GetChildren().FirstOrDefault(c => c.Name == "_connection_layer");
        if (Dashed is not { } dashed || layer == null || dashed.GetParent() != this) return;
        var at = Math.Min(layer.GetIndex() + 2, GetChildCount() - 1);
        if (dashed.GetIndex() != at) MoveChild(dashed, at);
    }

    // ---- loading -----------------------------------------------------------------------------

    public void LoadDialogue(Dialogue dialogue) {
        _dialogue = dialogue;
        dialogue?.EnsureNodeIds();
        // Godot switches processing on in _Ready only, which a reloaded assembly does not run again.
        SetProcess(true);
        RebuildGraph();
    }

    public IEnumerable<StepBox> Boxes() => GetChildren().OfType<StepBox>();

    public IEnumerable<CheckNodeBox> CheckBoxes() => GetChildren().OfType<CheckNodeBox>();

    public StepBox BoxFor(string stepId) => string.IsNullOrEmpty(stepId) ? null : Boxes().FirstOrDefault(b => b.Name == stepId);

    public CheckNodeBox CheckBoxFor(string checkId) => string.IsNullOrEmpty(checkId) ? null : CheckBoxes().FirstOrDefault(b => b.Name == checkId);

    void ClearGraph() {
        ClearConnections();
        // RemoveChild before QueueFree: a doomed box is still a child until the end of the frame,
        // and Godot would rename its replacement to "<id>@2", breaking every ConnectNode that follows.
        foreach (var box in GetChildren().OfType<GraphNode>().ToList()) {
            RemoveChild(box);
            box.QueueFree();
        }
    }

    /// <summary>
    /// Rebuilds every box and wire from the dialogue, keeping what was selected. Never call this
    /// straight out of a GraphEdit signal handler — freeing the boxes GraphEdit is working with crashes
    /// the editor. Use <see cref="QueueRebuild"/> from anything signal-driven.
    /// </summary>
    public void RebuildGraph() {
        _rebuildQueued = false;
        _rebuilding = true;

        var selected = GetChildren().OfType<GraphElement>().Where(b => b.Selected).Select(b => b.Name.ToString()).ToHashSet();
        var picked = Boxes().FirstOrDefault(b => b.Selected && b.PickedKind != "");
        var (pickedBox, pickedKind, pickedId) = (picked?.Name.ToString(), picked?.PickedKind, picked?.PickedId);

        ClearGraph();

        var dialogue = Dialogue;
        if (dialogue != null) {
            var spot = 0;
            foreach (var step in dialogue.Steps) {
                if (step == null || HasBox(step.Id)) continue;
                var box = new StepBox { Name = step.Id };
                AddChild(box);
                box.Bind(step);
                box.Connect(StepBox.SignalName.MenuRequested, new Callable(this, MethodName.OnBoxMenu));
                box.Connect(StepBox.SignalName.PartPicked, new Callable(this, MethodName.OnPartPicked));
                box.Connect(StepBox.SignalName.PartMenuRequested, new Callable(this, MethodName.OnPartMenu));
                box.Connect(StepBox.SignalName.PartActivated, new Callable(this, MethodName.OnPartActivated));
                box.Connect(StepBox.SignalName.PartTyped, new Callable(this, MethodName.OnPartTyped));
                box.Connect(StepBox.SignalName.ModeCycled, new Callable(this, MethodName.OnModeCycled));
                box.Connect(Control.SignalName.Resized, new Callable(this, MethodName.QueueLayout));
                box.Connect(Control.SignalName.MinimumSizeChanged, new Callable(this, MethodName.QueueLayout));
                TrackMoves(box);
                TrackStack(box);

                // A dialogue built in code has no positions yet; spread it out rather than piling it up.
                box.PositionOffset = step.GraphPosition != Vector2.Zero || dialogue.Steps.Count == 1
                    ? step.GraphPosition
                    : new Vector2(60 + 300 * (spot % 4), 60 + 200 * (spot / 4));
                spot++;
            }
            foreach (var check in dialogue.Checks) {
                if (check == null || HasBox(check.Id)) continue;
                var box = new CheckNodeBox { Name = check.Id };
                AddChild(box);
                box.Bind(check);
                box.Connect(CheckNodeBox.SignalName.MenuRequested, new Callable(this, MethodName.OnCheckMenu));
                box.Connect(CheckNodeBox.SignalName.Picked, new Callable(this, MethodName.OnCheckPicked));
                box.Connect(CheckNodeBox.SignalName.ModeCycled, new Callable(this, MethodName.OnCheckModeCycled));
                TrackMoves(box);
                box.PositionOffset = check.GraphPosition;
            }
            foreach (var reroute in dialogue.Reroutes) {
                if (reroute != null && !HasBox(reroute.Id)) AddRerouteBox(reroute);
            }
        }

        _builtFrom = Shape();
        RefreshBoxes();
        ConnectWires();
        Layout();
        UpdateFlips();
        _rebuilding = false;

        foreach (var element in GetChildren().OfType<GraphElement>()) element.Selected = selected.Contains(element.Name);
        if (BoxFor(pickedBox) is { } again) again.ShowPicked(pickedKind, pickedId);

        if (_live) PaintLive();
        if (_typeNextBox != "" && BoxFor(_typeNextBox) is { } typing) {
            var (kind, id) = (_typeNextKind, _typeNextId);
            _typeNextBox = "";
            Pick(typing.Name, kind, id);
            BeginTyping(typing, kind, id);
        }
    }

    /// <summary>The wires: detours as connections, checks as dashed lines.</summary>
    void ConnectWires() {
        var dialogue = Dialogue;
        if (dialogue == null) return;

        foreach (var box in Boxes()) {
            foreach (var (part, wire) in PartsOf(box.Step)) {
                var port = box.OutputPortOf(part);
                if (port >= 0 && ArrivalOf(wire) is { } to) ConnectNode(box.Name, port, to.Name, to.Port);
            }
        }
        foreach (var reroute in dialogue.Reroutes) {
            if (IsWired(reroute) && ArrivalOf(reroute.TargetId) is { } to) ConnectNode(reroute.Id, 0, to.Name, to.Port);
        }
        Dashed?.ShowWires(DashedWires());
    }

    /// <summary>The box and input port a wire to <paramref name="id"/> arrives at — a step's header or a reroute — or null.</summary>
    (StringName Name, int Port)? ArrivalOf(string id) {
        if (RerouteBoxFor(id) is { } reroute) return (reroute.Name, 0);
        if (BoxFor(id) is { ArrivalPort: >= 0 } box) return (box.Name, box.ArrivalPort);
        return null;
    }

    /// <summary>The wires that leave a step, by the part of the box they leave from.</summary>
    static IEnumerable<(string Part, string Wire)> PartsOf(DialogueStep step) => Dialogue.WiresOf(step).Select(w => (PartFromPort(w.Port), w.Wire));

    /// <summary>The runtime names ports <c>option:id</c>; the box names the same part so too, apart from the kind words.</summary>
    static string PartFromPort(string port) => port;

    IEnumerable<DashedWire> DashedWires() {
        var dialogue = Dialogue;
        foreach (var box in Boxes()) {
            foreach (var (part, ids) in CheckInputsOf(box.Step)) {
                var port = box.CheckPortOf(part);
                if (port < 0) continue;
                foreach (var id in ids) {
                    if (CheckBoxFor(id) is { } from) yield return new DashedWire(from.Name, 0, box.Name, port);
                }
            }
        }
        foreach (var check in dialogue.Checks.OfType<DialogueCombination>()) {
            foreach (var id in check.InputIds) {
                if (CheckBoxFor(id) is { } from && CheckBoxFor(check.Id) is { } to) yield return new DashedWire(from.Name, 0, to.Name, 0);
            }
        }
    }

    /// <summary>The check inputs of a step, by part, with the ids wired into each.</summary>
    static IEnumerable<(string Part, Godot.Collections.Array<string> Ids)> CheckInputsOf(DialogueStep step) {
        switch (step) {
            case DialogueLine line:
                yield return (StepBox.PartText, line.ConditionIds);
                break;
            case DialogueChoice choice:
                foreach (var option in choice.Options) {
                    if (option != null) yield return (StepBox.PartName(StepBox.PartOption, option.Id), option.ConditionIds);
                }
                break;
            case DialogueBranch branch:
                foreach (var @case in branch.Cases) {
                    if (@case != null) yield return (StepBox.PartName(StepBox.PartCase, @case.Id), @case.ConditionIds);
                }
                break;
        }
    }

    /// <summary>The ids wired into a check input, by box and part — of a step, or of a combination.</summary>
    Godot.Collections.Array<string> CheckInput(StringName boxName, string part) {
        if (CheckBoxFor(boxName)?.Check is DialogueCombination combination) return combination.InputIds;
        var step = BoxFor(boxName)?.Step;
        return step == null ? null : CheckInputsOf(step).FirstOrDefault(i => i.Part == part).Ids;
    }

    // ---- stacks ------------------------------------------------------------------------------

    void TrackStack(StepBox box) => box.Connect(GraphElement.SignalName.PositionOffsetChanged, new Callable(this, MethodName.OnStepMoved));

    /// <summary>The step a step hangs under, or null.</summary>
    StepBox AboveOf(StepBox box) => Dialogue?.Above(box.Step) is { } above ? BoxFor(above.Id) : null;

    /// <summary>The box and every box hanging below it, top to bottom.</summary>
    List<StepBox> ChainOf(StepBox box) {
        var chain = new List<StepBox>();
        var seen = new HashSet<string>();
        while (box != null && seen.Add(box.Name)) {
            chain.Add(box);
            box = box.Step.TakesBelow ? BoxFor(box.Step.Below) : null;
        }
        return chain;
    }

    void QueueLayout() {
        if (_layoutQueued) return;
        _layoutQueued = true;
        CallDeferred(MethodName.Layout);
    }

    /// <summary>Puts every box that hangs under another right below it.</summary>
    public void Layout() {
        _layoutQueued = false;
        _laying = true;
        foreach (var box in Boxes().ToList()) {
            if (AboveOf(box) == null || IsDraggedOut(box)) LayoutBelow(box);
        }
        _laying = false;
    }

    /// <summary>
    /// Lays a stack out from its top: every box as high as what it shows needs — no more, so a box
    /// shrinks again after typing — all as wide as the widest of them, each right under the one above.
    /// </summary>
    void LayoutBelow(StepBox top) {
        // One being dragged away from the stack goes where the mouse takes it, and lays out its own.
        var chain = ChainOf(top).TakeWhile((box, i) => i == 0 || !IsDraggedOut(box)).ToList();
        var width = chain.Max(box => box.GetCombinedMinimumSize().X);
        var y = top.PositionOffset.Y;
        for (var i = 0; i < chain.Count; i++) chain[i].JoinStack(above: i > 0, below: i < chain.Count - 1);
        foreach (var box in chain) {
            var size = new Vector2(width, box.GetCombinedMinimumSize().Y);
            if (!box.Size.IsEqualApprox(size)) box.Size = size;
            var at = new Vector2(top.PositionOffset.X, y);
            if (box != top && !box.PositionOffset.IsEqualApprox(at)) box.PositionOffset = at;
            y += size.Y - 2;
        }
    }

    bool _laying;

    /// <summary>A step moved: what hangs below follows, and while dragging, where it would snap in shows.</summary>
    /// <summary>Whether a box is being dragged while the box above it stays: it is on its way out of the stack, or into another place in it.</summary>
    bool IsDraggedOut(StepBox box) => _dragStart.ContainsKey(box.Name) && AboveOf(box) is { } above && !_dragStart.ContainsKey(above.Name);

    void OnStepMoved() {
        if (_rebuilding || _laying) return;
        Layout();
        if (_dragStart.Count > 0) ShowSnap();
    }

    /// <summary>Where a box would snap in if it were dropped now: under a box whose bottom it is close to.</summary>
    public StepBox SnapTarget(StepBox box) {
        if (box?.Step is null or DialogueEntry) return null;
        var chain = ChainOf(box).Select(b => b.Name).ToHashSet();
        return Boxes()
            .Where(t => !chain.Contains(t.Name) && !t.Selected && t.Step.TakesBelow)
            .Where(t => Mathf.Abs(t.PositionOffset.X - box.PositionOffset.X) < SnapReach * 1.5f
                        && Mathf.Abs(box.PositionOffset.Y - (t.PositionOffset.Y + t.Size.Y)) < SnapReach)
            .OrderBy(t => Mathf.Abs(box.PositionOffset.Y - (t.PositionOffset.Y + t.Size.Y)))
            .FirstOrDefault();
    }

    /// <summary>The boxes being moved that would leave or join a stack: those whose box above stays behind.</summary>
    IEnumerable<StepBox> MovingTops() => Boxes().Where(b => b.Selected && _dragStart.ContainsKey(b.Name) && AboveOf(b) is not { Selected: true });

    void ShowSnap() {
        var targets = MovingTops().Select(SnapTarget).Where(t => t != null).Select(t => t.Name).ToHashSet();
        foreach (var box in Boxes()) box.Hinted = targets.Contains(box.Name);
    }

    void OnBeginNodeMove() {
        _dragStart.Clear();
        foreach (var element in GetChildren().OfType<GraphElement>()) {
            if (element.Selected) _dragStart[element.Name] = element.PositionOffset;
        }
    }

    void OnEndNodeMove() {
        if (Dialogue == null || _rebuilding) return;
        foreach (var box in Boxes()) box.Hinted = false;

        var moved = MovingTops().Where(b => !b.PositionOffset.IsEqualApprox(_dragStart[b.Name])).ToList();
        var leaving = moved.Where(b => AboveOf(b) != null).ToList();
        var joining = moved.Select(b => (Box: b, Target: SnapTarget(b))).Where(p => p.Target != null).ToList();
        _dragStart.Clear();

        Commit(joining.Count > 0 ? "Misspeak: stack" : leaving.Count > 0 ? "Misspeak: take out of stack" : "Misspeak: move", () => {
            foreach (var box in leaving) {
                if (AboveOf(box)?.Step is { } above) above.Below = "";
            }
            foreach (var (box, target) in joining) Hang(box.Step, target.Step);
            KeepPositions();
        }, structural: joining.Count > 0 || leaving.Count > 0);
        Layout();
    }

    /// <summary>Hangs a step, with all below it, under another; what hung there before goes on below the last of them.</summary>
    void Hang(DialogueStep step, DialogueStep under) {
        var chain = ChainOf(BoxFor(step.Id)).Select(b => b.Step).ToList();
        var last = chain[^1];
        var before = under.Below;
        under.Below = step.Id;
        if (last.TakesBelow && before != step.Id) last.Below = before;
        else if (!string.IsNullOrEmpty(before) && Dialogue.FindStep(before) is { } loose && BoxFor(loose.Id) is { } looseBox) loose.GraphPosition = looseBox.PositionOffset;
    }

    /// <summary>Writes where every box sits back into what it shows.</summary>
    void KeepPositions() {
        foreach (var box in Boxes()) {
            if (box.Step != null) box.Step.GraphPosition = box.PositionOffset;
        }
        foreach (var box in CheckBoxes()) {
            if (box.Check != null) box.Check.GraphPosition = box.PositionOffset;
        }
        foreach (var box in RerouteBoxes()) {
            if (box.Reroute != null) box.Reroute.GraphPosition = box.PositionOffset;
        }
    }

    // ---- live debugging ----------------------------------------------------------------------

    bool _live;
    string _liveStep = "";
    string _liveLine = "";
    int _liveWaiting;
    string[] _liveTrail = [];

    /// <summary>Shows where a running dialogue is: the step it is at, and the wires it took since the player last did something.</summary>
    public void ShowLive(string stepId, string lineId, int waiting = 0, string[] trail = null) {
        _live = true;
        _liveStep = stepId ?? "";
        _liveLine = lineId ?? "";
        _liveWaiting = waiting;
        _liveTrail = trail ?? [];
        PaintLive();
    }

    void PaintLive() {
        if (_liveStep == "") {
            StopShowingLive();
            return;
        }
        foreach (var box in Boxes()) box.ShowLive(box.Name == _liveStep, _liveWaiting == (int) DialogueWait.Actions);
        PlaceOverlays();
        WireOverlay?.ShowWires(LiveWires());
    }

    public void ClearLive() {
        if (!_live) return;
        _live = false;
        StopShowingLive();
    }

    void StopShowingLive() {
        foreach (var box in Boxes()) box.ClearLive();
        WireOverlay?.ClearWires();
    }

    /// <summary>The wires to highlight: those taken, and while a choice waits, its options.</summary>
    List<LiveWire> LiveWires() {
        var wires = new List<LiveWire>();
        foreach (var taken in _liveTrail) {
            var parts = taken.Split('|');
            if (parts.Length != 2 || BoxFor(parts[0]) is not { } box) continue;
            var wire = PartsOf(box.Step).FirstOrDefault(p => p.Part == parts[1]).Wire;
            FollowWire(wires, box.Name, box.OutputPortOf(parts[1]), wire, taken: true);
        }
        if (BoxFor(_liveStep) is { Step: DialogueChoice choice } current) {
            foreach (var (part, wire) in PartsOf(choice)) FollowWire(wires, current.Name, current.OutputPortOf(part), wire, taken: false);
        }
        return wires;
    }

    // ---- keeping up with the dialogue --------------------------------------------------------

    string _previewLocale = "";

    public override void _Process(double delta) {
        // Choosing a language to preview in the 2D or 3D viewport tells the editor's own controls
        // nothing, so the graph looks for itself.
        var locale = SpeakLabels.PreviewLocale();
        if (locale == _previewLocale) return;
        _previewLocale = locale;
        RefreshBoxes();
    }

    void QueueRebuild() {
        if (_rebuildQueued) return;
        _rebuildQueued = true;
        CallDeferred(MethodName.RebuildGraph);
    }

    /// <summary>Re-reads names, texts and warnings without rebuilding.</summary>
    public void RefreshBoxes() {
        foreach (var box in Boxes()) box.Refresh(Dialogue);
        foreach (var box in CheckBoxes()) box.Refresh(Dialogue);
        foreach (var port in RerouteBoxes().Where(box => box.IsPort)) {
            var target = Dialogue?.Destination(port.Reroute.TargetId);
            port.ShowTarget(target == null ? null : Describe(target));
        }
    }

    /// <summary>A step as a port names it.</summary>
    static string Describe(DialogueStep step) => step switch {
        DialogueEntry entry => entry.Name,
        DialogueLine line => SpeakLabels.Short(line.Text, 24),
        DialogueAction action => SpeakLabels.Short(SpeakLabels.Runs(action.Action), 24),
        DialogueChoice => "choice",
        DialogueBranch => "branch",
        DialogueEnd => "end",
        _ => "leave",
    };

    /// <summary>
    /// Brings the graph up to date after something outside it changed the dialogue — the Inspector,
    /// say. Rebuilds only when boxes or wires came, went or moved; otherwise just re-reads.
    /// </summary>
    public void SyncWithDialogue() {
        Dialogue?.EnsureNodeIds();
        if (Shape() != _builtFrom) QueueRebuild();
        else if (!_rebuildQueued) RefreshBoxes();
    }

    /// <summary>The dialogue's structure in one string: which boxes, rows and wires there are.</summary>
    string Shape() {
        var dialogue = Dialogue;
        if (dialogue == null) return "";
        var steps = dialogue.Steps.Where(s => s != null).Select(s =>
            $"{s.Id}:{s.GetType().Name}>{s.Below}" + string.Concat(Dialogue.WiresOf(s).Select(w => $",{w.Port}>{w.Wire}"))
            + string.Concat(CheckInputsOf(s).Select(i => $"[{i.Part}:{string.Join(" ", i.Ids)}]")));
        var checks = dialogue.Checks.Where(c => c != null).Select(c => c is DialogueCombination m ? $"{c.Id}<{string.Join(" ", m.InputIds)}" : c.Id);
        var reroutes = dialogue.Reroutes.Where(r => r != null).Select(r => $"{r.Id}>{r.TargetId}{(r.Wireless ? "~" : "")}");
        return string.Join("|", steps) + "#" + string.Join("|", checks) + "#" + string.Join("|", reroutes);
    }

    // ---- selection ---------------------------------------------------------------------------

    void OnNodeSelected(Node node) {
        if (_rebuilding) return;
        EmitSignal(SignalName.SelectionMoved);
    }

    void OnNodeDeselected(Node node) {
        if (_rebuilding) return;
        EmitSignal(SignalName.SelectionMoved);
    }

    void OnPartPicked(StringName boxName, string kind, string id) => Pick(boxName, kind, id);

    void OnCheckPicked(StringName boxName) => Pick(boxName);

    /// <summary>Selects a box and, within a step's box, a part — or the step itself, with an empty kind.</summary>
    public void Pick(StringName boxName, string kind = "", string id = "") {
        var target = GetChildren().OfType<GraphElement>().FirstOrDefault(b => b.Name == boxName);
        if (target == null) return;

        foreach (var other in GetChildren().OfType<GraphElement>()) other.Selected = ReferenceEquals(other, target);
        if (target is StepBox box) box.ShowPicked(kind, id);
        HintTarget(PickedWire());
        EmitSignal(SignalName.SelectionMoved);
    }

    /// <summary>Where the picked option or case leads, so its target can be marked.</summary>
    string PickedWire() {
        var box = Boxes().FirstOrDefault(b => b.Selected);
        if (box == null || box.PickedKind is not (StepBox.PartOption or StepBox.PartCase or StepBox.PartElse)) return null;
        return PartsOf(box.Step).FirstOrDefault(p => p.Part == StepBox.PartName(box.PickedKind, box.PickedId)).Wire;
    }

    /// <summary>What is selected: an option, a case, the node of an action or condition, a step or check — or nothing.</summary>
    public Resource SelectedResource() {
        if (CheckBoxes().FirstOrDefault(b => b.Selected)?.Check is { } check) {
            return check is DialogueCondition { Condition: { } condition } ? condition : check;
        }
        var box = Boxes().FirstOrDefault(b => b.Selected);
        return box?.Step switch {
            null => null,
            DialogueChoice choice when box.PickedKind == StepBox.PartOption => (Resource) choice.FindOption(box.PickedId) ?? choice,
            DialogueBranch branch when box.PickedKind == StepBox.PartCase => (Resource) branch.FindCase(box.PickedId) ?? branch,
            DialogueAction { Action: { } action } => action,
            var step => step,
        };
    }

    // ---- menus -------------------------------------------------------------------------------

    void OnPopupRequest(Vector2 atPosition) {
        if (Dialogue == null) return;

        _menuPosition = (atPosition + ScrollOffset) / Zoom;
        _menuBox = null;
        TryWireAt(atPosition, out _menuWireFrom, out _menuWirePort);
        _menuDashed = _menuWireFrom == null ? Dashed?.WireAt(atPosition, WireReach) : null;

        _menu.Clear();
        if (_menuDashed != null) {
            _menu.AddItem("Delete wire", MenuCutCheck);
            PopupAt(_menu, GetScreenPosition() + atPosition);
            return;
        }
        _menu.AddItem("Add…", MenuAdd);
        _menu.AddItem(_menuWireFrom != null ? "Add reroute to this wire" : "Add reroute", MenuAddReroute);
        _menu.AddItem(_menuWireFrom != null ? "Add port to this wire" : "Add port", MenuAddPort);
        if (_menuWireFrom != null) {
            _menu.AddSeparator();
            _menu.AddItem("Delete wire", MenuCutWire);
        }
        PopupAt(_menu, GetScreenPosition() + atPosition);
    }

    protected override void RerouteMenuRequested(StringName boxName, Vector2 screenPosition) {
        if (RerouteBoxFor(boxName) == null) return;
        _menuBox = boxName;
        _menu.Clear();
        _menu.AddItem(RerouteBoxFor(boxName).IsPort ? "Show its wire (make it a reroute)" : "Hide its wire (make it a port)", MenuTogglePort);
        _menu.AddSeparator();
        _menu.AddItem("Delete", MenuDelete);
        PopupAt(_menu, screenPosition);
    }

    void OnBoxMenu(StringName boxName, Vector2 screenPosition) {
        if (BoxFor(boxName) is not { } box) return;
        Pick(boxName);
        _menuBox = boxName;
        _menu.Clear();
        if (box.Step is DialogueEntry) {
            _menu.AddItem("Start the dialogue here", MenuSetStart);
            _menu.SetItemDisabled(_menu.ItemCount - 1, Dialogue.StartEntry == box.Step);
        }
        if (box.Step is DialogueAction) _menu.AddItem("Change action…", MenuChangeNode);
        if (AboveOf(box) != null) _menu.AddItem("Take out of stack", MenuTakeOut);
        _menu.AddItem("Duplicate", MenuDuplicate);
        _menu.AddSeparator();
        _menu.AddItem("Delete", MenuDelete);
        PopupAt(_menu, screenPosition);
    }

    void OnCheckMenu(StringName boxName, Vector2 screenPosition) {
        if (CheckBoxFor(boxName) is not { } box) return;
        Pick(boxName);
        _menuBox = boxName;
        _menu.Clear();
        if (box.Check is DialogueCondition) _menu.AddItem("Change condition…", MenuChangeNode);
        if (box.Check is DialogueCombination { InputIds.Count: > 0 }) _menu.AddItem("Unwire what goes in", MenuUnwireChecks);
        _menu.AddItem("Duplicate", MenuDuplicate);
        _menu.AddSeparator();
        _menu.AddItem("Delete", MenuDelete);
        PopupAt(_menu, screenPosition);
    }

    void OnPartMenu(StringName boxName, string kind, string id, Vector2 screenPosition) {
        if (BoxFor(boxName) is not { } box) return;
        Pick(boxName, kind, id);
        _menuBox = boxName;
        _menuKind = kind;
        _menuId = id;
        _menu.Clear();
        if (kind is StepBox.PartText or StepBox.PartOption) _menu.AddItem("Type…", MenuType);
        if (kind is StepBox.PartOption or StepBox.PartCase) {
            var (index, count) = PlaceOf(box.Step, kind, id);
            _menu.AddItem("Move up", MenuRowUp);
            _menu.SetItemDisabled(_menu.ItemCount - 1, index <= 0);
            _menu.AddItem("Move down", MenuRowDown);
            _menu.SetItemDisabled(_menu.ItemCount - 1, index >= count - 1);
        }
        if (CheckInput(boxName, StepBox.PartName(kind, id)) is { Count: > 0 }) _menu.AddItem("Unwire its conditions", MenuUnwireChecks);
        if (box.Step is DialogueAction) _menu.AddItem("Change action…", MenuChangeNode);
        if (kind is StepBox.PartOption or StepBox.PartCase) {
            _menu.AddSeparator();
            _menu.AddItem(kind == StepBox.PartOption ? "Delete option" : "Delete case", MenuRowDelete);
        }
        if (_menu.ItemCount > 0) PopupAt(_menu, screenPosition);
    }

    static void PopupAt(PopupMenu menu, Vector2 screenPosition) {
        menu.Position = (Vector2I) screenPosition;
        menu.ResetSize();
        menu.Popup();
    }

    internal void OnMenuIdPressed(long id) {
        switch (id) {
            case MenuAdd: OpenSearch(_menuPosition, StepSearch.Offer.Everything); break;
            case MenuAddReroute: AddReroute(_menuPosition, _menuWireFrom, _menuWirePort); break;
            case MenuAddPort: AddReroute(_menuPosition, _menuWireFrom, _menuWirePort, port: true); break;
            case MenuCutWire: CutWire(_menuWireFrom, _menuWirePort); break;
            case MenuCutCheck when _menuDashed is { } wire: CutCheck(wire); break;
            case MenuDelete: DeleteBoxes([_menuBox]); break;
            case MenuDuplicate: Duplicate([_menuBox]); break;
            case MenuSetStart: SetStart(_menuBox); break;
            case MenuTakeOut: TakeOut(_menuBox); break;
            case MenuTogglePort: SetPort(_menuBox, RerouteBoxFor(_menuBox)?.IsPort != true); break;
            case MenuRowUp: MoveRow(_menuBox, _menuKind, _menuId, -1); break;
            case MenuRowDown: MoveRow(_menuBox, _menuKind, _menuId, 1); break;
            case MenuRowDelete: DeleteRow(_menuBox, _menuKind, _menuId); break;
            case MenuUnwireChecks: UnwireChecks(_menuBox, CheckBoxFor(_menuBox) != null ? CheckNodeBox.PartCombo : StepBox.PartName(_menuKind, _menuId)); break;
            case MenuChangeNode: OfferNodeTypes(_menuBox); break;
            case MenuType when BoxFor(_menuBox) is { } box: BeginTyping(box, _menuKind, _menuId); break;
        }
    }

    // ---- keys --------------------------------------------------------------------------------

    public override void _GuiInput(InputEvent @event) {
        base._GuiInput(@event);
        if (@event is not InputEventKey { Pressed: true, Echo: false } key || Dialogue == null) return;

        switch (key.Keycode) {
            case Key.Space when !key.CtrlPressed:
                OpenSearch((GetLocalMousePosition() + ScrollOffset) / Zoom, StepSearch.Offer.Everything);
                AcceptEvent();
                break;
            case Key.F2 when Boxes().FirstOrDefault(b => b.Selected) is { } box:
                var (kind, id) = box.PickedKind != "" ? (box.PickedKind, box.PickedId) : DefaultTyping(box.Step);
                if (kind != "") BeginTyping(box, kind, id);
                AcceptEvent();
                break;
        }
    }

    static (string Kind, string Id) DefaultTyping(DialogueStep step) => step switch {
        DialogueLine => (StepBox.PartText, ""),
        DialogueEntry => (StepBox.PartTitle, ""),
        _ => ("", ""),
    };

    // ---- search ------------------------------------------------------------------------------

    /// <summary>Opens "What goes here?" for a box at <paramref name="at"/>, in graph units.</summary>
    public void OpenSearch(Vector2 at, StepSearch.Offer offer, string from = "", string fromPart = "", string into = "", string intoPart = "", string checkFrom = "") {
        _searchAt = at;
        (_searchFrom, _searchFromPart, _searchInto, _searchIntoPart, _searchCheckFrom) = (from, fromPart, into, intoPart, checkFrom);
        Search?.OpenAt(GetScreenPosition() + at * Zoom - ScrollOffset, offer);
    }

    internal void OnSearchChosen(string key) {
        if (Dialogue == null) return;
        if (Made(key) is { } step) AddStep(step, _searchAt, _searchFrom, _searchFromPart);
        else if (MadeCheck(key) is { } check) AddCheck(check, _searchAt, _searchInto, _searchIntoPart, _searchCheckFrom);
    }

    static DialogueStep Made(string key) {
        if (key.StartsWith(StepSearch.PrefixAction)) {
            var type = NodeTypeRegistry.FindByName(key[StepSearch.PrefixAction.Length..])?.Type;
            return type == null ? null : new DialogueAction { Action = NodeTypeRegistry.Create(type) };
        }
        return key switch {
            StepSearch.KeyLine => new DialogueLine(),
            StepSearch.KeyChoice => new DialogueChoice { Options = [new DialogueOption { Text = "Option" }] },
            StepSearch.KeyBranch => new DialogueBranch { Cases = [new DialogueCase()] },
            StepSearch.KeyEntry => new DialogueEntry { Name = "Entry" },
            StepSearch.KeyEnd => new DialogueEnd(),
            StepSearch.KeyLeave => new DialogueLeave(),
            _ => null,
        };
    }

    static DialogueCheck MadeCheck(string key) {
        if (key == StepSearch.KeyCombination) return new DialogueCombination();
        if (!key.StartsWith(StepSearch.PrefixCondition)) return null;
        var type = NodeTypeRegistry.FindByName(key[StepSearch.PrefixCondition.Length..])?.Type;
        return type == null ? null : new DialogueCondition { Condition = NodeTypeRegistry.Create(type) };
    }

    // ---- adding ------------------------------------------------------------------------------

    /// <summary>Adds a step at a point of the graph, wired from a part of another step if given. A line opens for typing.</summary>
    public DialogueStep AddStep(DialogueStep step, Vector2 at, string from = "", string fromPart = "") {
        if (Dialogue == null || step == null) return null;
        step.GraphPosition = at;
        if (step is DialogueEntry entry) entry.Name = UniqueEntryName(entry.Name);
        var source = BoxFor(from)?.Step;
        var reroute = RerouteBoxFor(from)?.Reroute;

        Commit($"Misspeak: add {Word(step)}", () => {
            Dialogue.Steps.Add(step);
            if (step is DialogueEntry && Dialogue.StartEntry == step) Dialogue.StartId = step.Id;
            if (source != null) SetWire(source, fromPart, step.Id);
            else if (reroute != null) reroute.TargetId = step.Id;
        });
        if (step is DialogueLine) TypeAfterRebuild(step.Id, StepBox.PartText, "");
        return step;
    }

    string UniqueEntryName(string wanted) {
        if (Dialogue.FindEntryNamed(wanted) == null) return wanted;
        for (var i = 2; ; i++) {
            if (Dialogue.FindEntryNamed($"{wanted} {i}") == null) return $"{wanted} {i}";
        }
    }

    static string Word(DialogueStep step) => step switch {
        DialogueEntry => "entry",
        DialogueLine => "line",
        DialogueAction => "action",
        DialogueChoice => "choice",
        DialogueBranch => "branch",
        DialogueEnd => "end",
        _ => "leave",
    };

    /// <summary>Adds a check at a point of the graph; wired into a check input if given, and fed by another check if given.</summary>
    public DialogueCheck AddCheck(DialogueCheck check, Vector2 at, string into = "", string intoPart = "", string fedBy = "") {
        if (Dialogue == null || check == null) return null;
        check.GraphPosition = at;
        Commit(check is DialogueCombination ? "Misspeak: add combination" : "Misspeak: add condition", () => {
            Dialogue.Checks.Add(check);
            if (!string.IsNullOrEmpty(into) && CheckInput(into, intoPart) is { } ids) ids.Add(check.Id);
            if (check is DialogueCombination combination && !string.IsNullOrEmpty(fedBy)) combination.InputIds.Add(fedBy);
        });
        return check;
    }

    public void SetStart(StringName boxName) {
        if (BoxFor(boxName)?.Step is not DialogueEntry entry || Dialogue.StartEntry == entry) return;
        Commit($"Misspeak: start at {entry.Name}", () => Dialogue.StartId = entry.Id, structural: false);
    }

    public void TakeOut(StringName boxName) {
        if (BoxFor(boxName) is not { } box || AboveOf(box)?.Step is not { } above) return;
        Commit("Misspeak: take out of stack", () => {
            above.Below = "";
            box.Step.GraphPosition = box.PositionOffset + new Vector2(box.Size.X + 40, 0);
        });
    }

    // ---- wires -------------------------------------------------------------------------------

    /// <summary>Sets where a part of a step leads: <c>wire</c>, <c>option:id</c>, <c>case:id</c> or <c>else</c>.</summary>
    static void SetWire(DialogueStep step, string part, string target) {
        switch (step) {
            case DialogueChoice choice when part.StartsWith(StepBox.PartOption + ":"):
                if (choice.FindOption(part[(StepBox.PartOption.Length + 1)..]) is { } option) option.Wire = target;
                break;
            case DialogueBranch branch when part == StepBox.PartElse:
                branch.ElseWire = target;
                break;
            case DialogueBranch branch when part.StartsWith(StepBox.PartCase + ":"):
                if (branch.FindCase(part[(StepBox.PartCase.Length + 1)..]) is { } @case) @case.Wire = target;
                break;
            case { HasWire: true } when part == StepBox.PartWire:
                step.Wire = target;
                break;
        }
    }

    static string WireOf(DialogueStep step, string part) => PartsOf(step).FirstOrDefault(p => p.Part == part).Wire;

    /// <summary>
    /// A wire was dragged from an output onto an input: a step's output onto a step or reroute leads
    /// it there; a check's onto a check input hands it over; a reroute's leads it on.
    /// </summary>
    void OnConnectionRequest(StringName fromNode, long fromPort, StringName toNode, long toPort) {
        if (CheckBoxFor(fromNode)?.Check is { } check) {
            var part = CheckBoxFor(toNode) != null ? CheckNodeBox.PartCombo : BoxFor(toNode)?.PartOfInput((int) toPort);
            if (string.IsNullOrEmpty(part)) EmitSignal(SignalName.EditRejected, "Conditions go into lines, options, cases and combinations.");
            else WireCheck(check, toNode, part);
            return;
        }
        if (BoxFor(toNode) is { ArrivalPort: < 0 }) return;
        if (BoxFor(fromNode) is { } box && box.PartOfOutput((int) fromPort) is { } fromPart) LeadTo(box.Step, fromPart, toNode);
        else if (RerouteBoxFor(fromNode)?.Reroute is { } reroute) LeadOn(reroute, toNode);
    }

    public void LeadTo(DialogueStep from, string part, string targetId) {
        if (from == null || WireOf(from, part) == targetId) return;
        if (from.Id == targetId && from is not (DialogueLine or DialogueAction)) {
            EmitSignal(SignalName.EditRejected, "A choice or branch cannot lead to itself.");
            return;
        }
        Commit("Misspeak: wire", () => SetWire(from, part, targetId));
    }

    /// <summary>Hands a check to an input — a step's part, or a combination — unless it is there already or would feed itself.</summary>
    public void WireCheck(DialogueCheck check, StringName toNode, string part) {
        if (check == null || part == null || CheckInput(toNode, part) is not { } ids || ids.Contains(check.Id)) return;
        if (CheckBoxFor(toNode)?.Check is DialogueCombination combination && Dialogue.WouldLoop(combination, check.Id)) {
            EmitSignal(SignalName.EditRejected, "A combination cannot take what it feeds itself.");
            return;
        }
        Commit("Misspeak: wire condition", () => ids.Add(check.Id));
    }

    void OnDisconnectionRequest(StringName fromNode, long fromPort, StringName toNode, long toPort) => CutWire(fromNode, (int) fromPort);

    /// <summary>A wire dropped on empty canvas: from a step, a new step there; from a check, a check there.</summary>
    void OnConnectionToEmpty(StringName fromNode, long fromPort, Vector2 releasePosition) {
        var at = (releasePosition + ScrollOffset) / Zoom;
        if (CheckBoxFor(fromNode) != null) OpenSearch(at, StepSearch.Offer.Checks, checkFrom: fromNode);
        else if (BoxFor(fromNode)?.PartOfOutput((int) fromPort) is { } part) OpenSearch(at, StepSearch.Offer.Steps, from: fromNode, fromPart: part);
        else if (RerouteBoxFor(fromNode) != null) OpenSearch(at, StepSearch.Offer.Steps, from: fromNode);
    }

    /// <summary>A check input dragged onto empty canvas: a new check there, wired into it.</summary>
    void OnConnectionFromEmpty(StringName toNode, long toPort, Vector2 releasePosition) {
        var at = (releasePosition + ScrollOffset) / Zoom - new Vector2(190, 0);
        if (CheckBoxFor(toNode) != null) OpenSearch(at, StepSearch.Offer.Checks, into: toNode, intoPart: CheckNodeBox.PartCombo);
        else if (BoxFor(toNode)?.PartOfInput((int) toPort) is { Length: > 0 } part) OpenSearch(at, StepSearch.Offer.Checks, into: toNode, intoPart: part);
    }

    /// <summary>Deletes the wire leaving a box's port. The part stays, and then takes no detour.</summary>
    public void CutWire(StringName fromNode, int fromPort) {
        if (BoxFor(fromNode) is { } box && box.PartOfOutput(fromPort) is { } part) {
            if (string.IsNullOrEmpty(WireOf(box.Step, part))) return;
            Commit("Misspeak: delete wire", () => SetWire(box.Step, part, ""));
        }
        else if (RerouteBoxFor(fromNode)?.Reroute is { } reroute && !string.IsNullOrEmpty(reroute.TargetId)) {
            Commit("Misspeak: delete wire", () => reroute.TargetId = "");
        }
    }

    /// <summary>Takes one check out of the input it is wired into.</summary>
    public void CutCheck(DashedWire wire) {
        var part = CheckBoxFor(wire.To) != null ? CheckNodeBox.PartCombo : BoxFor(wire.To)?.PartOfInput(wire.ToPort);
        if (part == null || CheckInput(wire.To, part) is not { } ids || !ids.Contains(wire.From)) return;
        Commit("Misspeak: delete condition wire", () => ids.Remove(wire.From));
    }

    public void UnwireChecks(StringName boxName, string part) {
        if (CheckInput(boxName, part) is not { Count: > 0 } ids) return;
        Commit("Misspeak: unwire conditions", () => ids.Clear());
    }

    // ---- reroutes ----------------------------------------------------------------------------

    /// <summary>Adds a reroute centred on a point; given the wire it is put into, it takes that wire over.</summary>
    public MissReroute AddReroute(Vector2 position, StringName wireFrom = null, int wirePort = 0, bool port = false) {
        if (Dialogue == null) return null;
        var box = BoxFor(wireFrom);
        var part = box?.PartOfOutput(wirePort);
        var before = RerouteBoxFor(wireFrom)?.Reroute;
        var reroute = new MissReroute {
            Wireless = port,
            GraphPosition = position - RerouteBox.BodySize / 2,
            TargetId = part != null ? WireOf(box.Step, part) ?? "" : before?.TargetId ?? "",
        };
        Commit(port ? "Misspeak: add port" : "Misspeak: add reroute", () => {
            Dialogue.Reroutes.Add(reroute);
            if (part != null) SetWire(box.Step, part, reroute.Id);
            else if (before != null) before.TargetId = reroute.Id;
        });
        return reroute;
    }

    public void SetPort(StringName boxName, bool port) {
        var reroute = RerouteBoxFor(boxName)?.Reroute;
        if (reroute == null || reroute.Wireless == port) return;
        Commit(port ? "Misspeak: hide a reroute's wire" : "Misspeak: show a reroute's wire", () => reroute.Wireless = port);
    }

    protected override void WireDoubleClicked(Vector2 position, StringName fromNode, int fromPort) {
        if (Dialogue != null) AddReroute(position, fromNode, fromPort);
    }

    public void LeadOn(MissReroute reroute, string targetId) {
        if (reroute == null || reroute.TargetId == targetId) return;
        if (MissReroute.WouldLoop(Dialogue.Reroutes, reroute, targetId)) {
            EmitSignal(SignalName.EditRejected, "A reroute cannot lead back to itself.");
            return;
        }
        Commit("Misspeak: lead reroute on", () => reroute.TargetId = targetId);
    }

    // ---- deleting and duplicating ------------------------------------------------------------

    void OnDeleteNodesRequest(Godot.Collections.Array<StringName> nodes) {
        if (Dialogue == null) return;
        // Delete with an option or case picked removes that row, not its step.
        var picked = Boxes().FirstOrDefault(b => b.Selected && b.PickedKind is StepBox.PartOption or StepBox.PartCase);
        if (picked != null && nodes.Count == 1 && nodes[0] == picked.Name) {
            DeleteRow(picked.Name, picked.PickedKind, picked.PickedId);
            return;
        }
        DeleteBoxes(nodes);
    }

    /// <summary>
    /// Deletes steps, checks and reroutes in one step. A stack closes over a step taken out of it;
    /// wires to a deleted step are kept as parts without a detour; checks leave every input they
    /// were wired into; what led to a deleted reroute leads on to where the reroute led.
    /// </summary>
    public void DeleteBoxes(IEnumerable<StringName> boxNames) {
        var names = boxNames.Where(n => n != null).ToList();
        var steps = names.Select(n => BoxFor(n)?.Step).Where(s => s != null).ToList();
        var checks = names.Select(n => CheckBoxFor(n)?.Check).Where(c => c != null).ToList();
        var reroutes = names.Select(n => RerouteBoxFor(n)?.Reroute).Where(r => r != null).ToList();
        if (steps.Count + checks.Count + reroutes.Count == 0) return;

        Commit(steps.Count + checks.Count + reroutes.Count == 1 ? "Misspeak: delete" : "Misspeak: delete boxes", () => {
            KeepPositions();
            foreach (var reroute in reroutes) Bypass(reroute);
            foreach (var step in steps) {
                var above = Dialogue.Above(step);
                if (above != null) above.Below = step.TakesBelow ? step.Below : "";
                Dialogue.Steps.Remove(step);
                foreach (var other in Dialogue.Steps) {
                    if (other == null) continue;
                    foreach (var (part, wire) in PartsOf(other).ToList()) {
                        if (wire == step.Id) SetWire(other, part, "");
                    }
                }
                foreach (var reroute in Dialogue.Reroutes) {
                    if (reroute != null && reroute.TargetId == step.Id) reroute.TargetId = "";
                }
                if (Dialogue.StartId == step.Id) Dialogue.StartId = "";
            }
            foreach (var check in checks) {
                Dialogue.Checks.Remove(check);
                foreach (var step in Dialogue.Steps) {
                    if (step == null) continue;
                    foreach (var (_, ids) in CheckInputsOf(step)) ids.Remove(check.Id);
                }
                foreach (var combination in Dialogue.Checks.OfType<DialogueCombination>()) combination.InputIds.Remove(check.Id);
            }
        });
    }

    void Bypass(MissReroute reroute) {
        foreach (var step in Dialogue.Steps) {
            if (step == null) continue;
            foreach (var (part, wire) in PartsOf(step).ToList()) {
                if (wire == reroute.Id) SetWire(step, part, reroute.TargetId);
            }
        }
        foreach (var other in Dialogue.Reroutes) {
            if (other != null && other.TargetId == reroute.Id) other.TargetId = reroute.TargetId;
        }
        Dialogue.Reroutes.Remove(reroute);
    }

    void OnDuplicateNodesRequest() => Duplicate(GetChildren().OfType<GraphElement>().Where(b => b.Selected).Select(b => b.Name));

    /// <summary>
    /// Copies steps and checks, a little offset. Stacks and wires among the copies stay among the
    /// copies; wires to anything not copied keep leading there.
    /// </summary>
    public void Duplicate(IEnumerable<StringName> boxNames) {
        var names = boxNames.Where(n => n != null).ToList();
        var steps = names.Select(n => BoxFor(n)?.Step).Where(s => s != null).ToList();
        var checks = names.Select(n => CheckBoxFor(n)?.Check).Where(c => c != null).ToList();
        if (steps.Count + checks.Count == 0) return;

        var ids = new Dictionary<string, string>();
        var copies = steps.Select(s => {
            var copy = (DialogueStep) s.Duplicate(true);
            // A speaker stays who they are, not a copy of them.
            if (copy is DialogueLine said) said.SpokenBy = ((DialogueLine) s).SpokenBy;
            copy.Id = BlackboardEntry.NewId();
            ids[s.Id] = copy.Id;
            copy.GraphPosition = (BoxFor(s.Id)?.PositionOffset ?? s.GraphPosition) + new Vector2(40, 40);
            return copy;
        }).ToList();
        var checkCopies = checks.Select(c => {
            var copy = (DialogueCheck) c.Duplicate(true);
            copy.Id = BlackboardEntry.NewId();
            ids[c.Id] = copy.Id;
            copy.GraphPosition = (CheckBoxFor(c.Id)?.PositionOffset ?? c.GraphPosition) + new Vector2(40, 40);
            return copy;
        }).ToList();
        string Map(string id) => id != null && ids.TryGetValue(id, out var mapped) ? mapped : id;

        foreach (var copy in copies) {
            copy.Below = ids.ContainsKey(copy.Below) ? Map(copy.Below) : "";
            foreach (var (part, wire) in PartsOf(copy).ToList()) SetWire(copy, part, Map(wire));
            foreach (var (_, inputs) in CheckInputsOf(copy)) {
                for (var i = 0; i < inputs.Count; i++) inputs[i] = Map(inputs[i]);
            }
            switch (copy) {
                case DialogueChoice choice:
                    foreach (var option in choice.Options) option.Id = BlackboardEntry.NewId();
                    break;
                case DialogueBranch branch:
                    foreach (var @case in branch.Cases) @case.Id = BlackboardEntry.NewId();
                    break;
                case DialogueEntry entry:
                    entry.Name = UniqueEntryName(entry.Name);
                    break;
            }
        }
        foreach (var copy in checkCopies.OfType<DialogueCombination>()) {
            for (var i = 0; i < copy.InputIds.Count; i++) copy.InputIds[i] = Map(copy.InputIds[i]);
        }

        Commit("Misspeak: duplicate", () => {
            foreach (var copy in copies) Dialogue.Steps.Add(copy);
            foreach (var copy in checkCopies) Dialogue.Checks.Add(copy);
        });
        CallDeferred(MethodName.SelectOnly, new Godot.Collections.Array<string>(ids.Values));
    }

    public void SelectOnly(Godot.Collections.Array<string> names) {
        foreach (var element in GetChildren().OfType<GraphElement>()) element.Selected = names.Contains(element.Name);
    }

    // ---- rows --------------------------------------------------------------------------------

    static (int Index, int Count) PlaceOf(DialogueStep step, string kind, string id) => step switch {
        DialogueChoice choice when kind == StepBox.PartOption => (choice.Options.IndexOf(choice.FindOption(id)), choice.Options.Count),
        DialogueBranch branch when kind == StepBox.PartCase => (branch.Cases.IndexOf(branch.FindCase(id)), branch.Cases.Count),
        _ => (-1, 0),
    };

    public void MoveRow(StringName boxName, string kind, string id, int by) {
        var step = BoxFor(boxName)?.Step;
        var (index, count) = PlaceOf(step, kind, id);
        var target = index + by;
        if (index < 0 || target < 0 || target >= count) return;

        Commit($"Misspeak: reorder {kind}s", () => {
            if (step is DialogueChoice choice) {
                var option = choice.Options[index];
                choice.Options.RemoveAt(index);
                choice.Options.Insert(target, option);
            }
            else if (step is DialogueBranch branch) {
                var @case = branch.Cases[index];
                branch.Cases.RemoveAt(index);
                branch.Cases.Insert(target, @case);
            }
        });
    }

    public void DeleteRow(StringName boxName, string kind, string id) {
        var step = BoxFor(boxName)?.Step;
        var (index, _) = PlaceOf(step, kind, id);
        if (index < 0) return;
        Commit($"Misspeak: delete {kind}", () => {
            if (step is DialogueChoice choice) choice.Options.RemoveAt(index);
            else if (step is DialogueBranch branch) branch.Cases.RemoveAt(index);
        });
    }

    /// <summary>Adds an option to a choice — which then opens for typing — or a case to a branch.</summary>
    public void AddRow(StringName boxName) {
        switch (BoxFor(boxName)?.Step) {
            case DialogueChoice choice:
                var option = new DialogueOption { Text = "Option" };
                Commit("Misspeak: add option", () => choice.Options.Add(option));
                TypeAfterRebuild(choice.Id, StepBox.PartOption, option.Id);
                break;
            case DialogueBranch branch:
                Commit("Misspeak: add case", () => branch.Cases.Add(new DialogueCase()));
                break;
        }
    }

    void OnModeCycled(StringName boxName) {
        if (BoxFor(boxName)?.Step is not DialogueChoice choice) return;
        var next = choice.Mode switch {
            ChoiceMode.Once => ChoiceMode.Repeat,
            ChoiceMode.Repeat => ChoiceMode.UntilAllPicked,
            _ => ChoiceMode.Once,
        };
        Commit($"Misspeak: choice {SpeakLabels.Mode(next)}", () => choice.Mode = next, structural: false);
    }

    void OnCheckModeCycled(StringName boxName) {
        if (CheckBoxFor(boxName)?.Check is not DialogueCombination combination) return;
        var next = combination.Mode switch {
            CombineMode.All => CombineMode.Any,
            CombineMode.Any => CombineMode.None,
            _ => CombineMode.All,
        };
        Commit($"Misspeak: combination {SpeakLabels.Mode(next)}", () => combination.Mode = next, structural: false);
    }

    // ---- typing ------------------------------------------------------------------------------

    void OnPartActivated(StringName boxName, string kind, string id) {
        if (BoxFor(boxName) is not { } box) return;
        switch (kind) {
            case StepBox.PartAdd:
                AddRow(boxName);
                break;
            case StepBox.PartAction:
                OfferNodeTypes(boxName);
                break;
            default:
                BeginTyping(box, kind, id);
                break;
        }
    }

    /// <summary>Opens a part for typing, if it is one that takes text.</summary>
    public void BeginTyping(StepBox box, string kind, string id) {
        switch (box.Step) {
            case DialogueLine line when kind == StepBox.PartText:
                box.BeginTyping(kind, id, line.Text, multiline: true);
                break;
            case DialogueLine line when kind == StepBox.PartSpeaker:
                box.BeginTyping(kind, id, line.SpokenBy?.Name ?? "", multiline: false);
                break;
            case DialogueEntry entry when kind == StepBox.PartTitle:
                box.BeginTyping(kind, id, entry.Name, multiline: false);
                break;
            case DialogueChoice choice when kind == StepBox.PartOption && choice.FindOption(id) is { } option:
                box.BeginTyping(kind, id, option.Text, multiline: false);
                break;
        }
    }

    void TypeAfterRebuild(string boxName, string kind, string id) => (_typeNextBox, _typeNextKind, _typeNextId) = (boxName, kind, id);

    void OnPartTyped(StringName boxName, string kind, string id, string text, bool onward) {
        if (BoxFor(boxName)?.Step is not { } step) return;
        switch (step) {
            case DialogueLine line when kind == StepBox.PartText:
                if (onward) {
                    // Enter goes on to the next line, said by the same speaker until told otherwise.
                    var next = new DialogueLine { SpokenBy = line.SpokenBy, Below = line.Below };
                    Commit("Misspeak: type line", () => {
                        line.Text = text;
                        line.Below = next.Id;
                        Dialogue.Steps.Add(next);
                    });
                    TypeAfterRebuild(next.Id, StepBox.PartText, "");
                }
                else if (text != line.Text) {
                    Commit("Misspeak: type line", () => line.Text = text, structural: false);
                }
                break;
            case DialogueLine line when kind == StepBox.PartSpeaker:
                var speaker = SpeakerNamed(text.Trim());
                if (speaker != line.SpokenBy) Commit("Misspeak: set speaker", () => line.SpokenBy = speaker, structural: false);
                break;
            case DialogueEntry entry when kind == StepBox.PartTitle:
                var name = text.Trim();
                if (name == entry.Name || name == "") break;
                if (Dialogue.FindEntryNamed(name) != null) {
                    EmitSignal(SignalName.EditRejected, $"Another entry is called {name} already.");
                    break;
                }
                Commit("Misspeak: rename entry", () => entry.Name = name, structural: false);
                break;
            case DialogueChoice choice when kind == StepBox.PartOption && choice.FindOption(id) is { } option:
                if (text != option.Text) Commit("Misspeak: type option", () => option.Text = text, structural: false);
                break;
        }
    }

    /// <summary>The speaker of that name: one this dialogue already has, else one with a file in the project, else a new one kept in the dialogue. Nobody for an empty name.</summary>
    DialogueSpeaker SpeakerNamed(string name) {
        if (name == "") return null;
        return Dialogue.SpeakersUsed().FirstOrDefault(s => s.Name == name)
               ?? (Engine.IsEditorHint() ? SpeakerEditorProperty.ProjectSpeakers().FirstOrDefault(s => s.Name == name) : null)
               ?? new DialogueSpeaker { Name = name };
    }

    // ---- what an action or condition box holds -----------------------------------------------

    StringName _pickingFor;

    void OfferNodeTypes(StringName boxName) {
        _pickingFor = boxName;
        if (BoxFor(boxName)?.Step is DialogueAction) Picker.OpenFor("Choose the action", "Choose", typeof(ActionNode));
        else if (CheckBoxFor(boxName)?.Check is DialogueCondition) Picker.OpenFor("Choose the condition", "Choose", typeof(ConditionNode));
    }

    internal void OnTypeChosen(string typeName) {
        var type = NodeTypeRegistry.FindByName(typeName)?.Type;
        if (type == null) return;
        if (BoxFor(_pickingFor)?.Step is DialogueAction action) {
            var node = NodeTypeRegistry.Create(type);
            Commit($"Misspeak: action {NodeAttributes.NameOf(type)}", () => action.Action = node, structural: false);
        }
        else if (CheckBoxFor(_pickingFor)?.Check is DialogueCondition condition) {
            var node = NodeTypeRegistry.Create(type);
            Commit($"Misspeak: condition {NodeAttributes.NameOf(type)}", () => condition.Condition = node, structural: false);
        }
    }

    // ---- undo/redo ---------------------------------------------------------------------------

    /// <summary>
    /// Applies <paramref name="mutate"/> and records it as one undoable action. Undo and redo restore
    /// a snapshot rather than replaying the edit.
    /// </summary>
    /// <param name="structural">False for edits that leave every box, row and wire where it is.</param>
    void Commit(string actionName, Action mutate, bool structural = true) {
        var before = TakeSnapshot();
        mutate();
        var after = TakeSnapshot();

        var undoRedo = Engine.IsEditorHint() ? EditorInterface.Singleton?.GetEditorUndoRedo() : null;
        if (undoRedo != null) {
            // Not marked unsaved in Godot's history: saving the dialogue cannot mark that history
            // saved again. The panel tracks unsaved dialogues.
            undoRedo.CreateAction(actionName, UndoRedo.MergeMode.Disable, Dialogue, false, false);
            undoRedo.AddDoMethod(this, MethodName.RestoreSnapshot, after);
            undoRedo.AddUndoMethod(this, MethodName.RestoreSnapshot, before);
            // The mutation is already applied, so do not let CommitAction replay it.
            undoRedo.CommitAction(false);
        }

        if (structural) QueueRebuild();
        else RefreshBoxes();
        EmitSignal(SignalName.DialogueDirtied);
    }

    /// <summary>
    /// Every value the dialogue's steps, options, cases, checks and reroutes keep, with the objects
    /// themselves, so undo brings a deleted one back as the same object. What an action or condition
    /// node holds is not in it: the Inspector keeps its own undo steps for that.
    /// </summary>
    internal Godot.Collections.Dictionary TakeSnapshot() {
        var parts = new Godot.Collections.Array();
        void Keep(Resource part) {
            if (part != null) parts.Add(new Godot.Collections.Dictionary { { "of", part }, { "values", ValuesOf(part) } });
        }
        foreach (var step in Dialogue.Steps) {
            Keep(step);
            switch (step) {
                case DialogueChoice choice:
                    foreach (var option in choice.Options) Keep(option);
                    break;
                case DialogueBranch branch:
                    foreach (var @case in branch.Cases) Keep(@case);
                    break;
            }
        }
        foreach (var check in Dialogue.Checks) Keep(check);
        foreach (var reroute in Dialogue.Reroutes) Keep(reroute);

        return new Godot.Collections.Dictionary {
            { "dialogue", Dialogue },
            { "start", Dialogue.StartId },
            { "steps", (Godot.Collections.Array) Dialogue.Steps.Duplicate() },
            { "checks", (Godot.Collections.Array) Dialogue.Checks.Duplicate() },
            { "reroutes", (Godot.Collections.Array) Dialogue.Reroutes.Duplicate() },
            { "parts", parts },
        };
    }

    /// <summary>The values an object stores, by name — arrays copied, objects in them as themselves.</summary>
    static Godot.Collections.Dictionary ValuesOf(GodotObject target) {
        var values = new Godot.Collections.Dictionary();
        foreach (var property in target.GetPropertyList()) {
            var usage = (PropertyUsageFlags) property["usage"].AsInt64();
            var name = property["name"].AsStringName();
            // What the scripts keep; not what every resource has, and never the script itself.
            var text = name.ToString();
            if ((usage & PropertyUsageFlags.Storage) == 0 || text == "script" || text.StartsWith("resource_") || text.StartsWith("metadata/")) continue;
            var value = target.Get(name);
            values[name] = value.VariantType == Variant.Type.Array ? value.AsGodotArray().Duplicate() : value;
        }
        return values;
    }

    public void RestoreSnapshot(Godot.Collections.Dictionary snapshot) {
        // Undo is shared by every dialogue edited this session: an edit of another dialogue is shown
        // by opening that dialogue, never applied to whichever one happens to be open.
        if (snapshot.TryGetValue("dialogue", out var owner) && owner.AsGodotObject() is Dialogue other && !ReferenceEquals(other, Dialogue)) {
            EmitSignal(SignalName.DialogueRequested, other);
            if (!ReferenceEquals(other, Dialogue)) return;
        }
        if (Dialogue == null) return;

        foreach (var item in snapshot["parts"].AsGodotArray()) {
            var kept = item.AsGodotDictionary();
            if (kept["of"].AsGodotObject() is not GodotObject part) continue;
            foreach (var (name, value) in kept["values"].AsGodotDictionary()) {
                part.Set(name.AsStringName(), value.VariantType == Variant.Type.Array ? value.AsGodotArray().Duplicate() : value);
            }
        }
        Dialogue.Steps = [.. snapshot["steps"].AsGodotArray().Select(v => v.AsGodotObject()).OfType<DialogueStep>()];
        Dialogue.Checks = [.. snapshot["checks"].AsGodotArray().Select(v => v.AsGodotObject()).OfType<DialogueCheck>()];
        Dialogue.Reroutes = [.. snapshot["reroutes"].AsGodotArray().Select(v => v.AsGodotObject()).OfType<MissReroute>()];
        Dialogue.StartId = snapshot["start"].AsString();

        QueueRebuild();
        EmitSignal(SignalName.DialogueDirtied);
    }
}
#endif
