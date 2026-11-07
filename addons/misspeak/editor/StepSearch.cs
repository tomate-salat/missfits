#if TOOLS
using System.Collections.Generic;
using System.Linq;
using Godot;
using Misscore;
using Misscore.Editor;

namespace Misspeak.Editor;

/// <summary>
/// "What goes here?": a small window with a search field over every kind of step, every action and
/// every condition. Opened by Space on the canvas, or by a wire dropped on empty canvas — then it
/// offers only what fits that wire.
/// </summary>
[Tool]
public partial class StepSearch : PopupPanel {
    public const string KeyLine = "line";
    public const string KeyChoice = "choice";
    public const string KeyBranch = "branch";
    public const string KeyEntry = "entry";
    public const string KeyEnd = "end";
    public const string KeyLeave = "leave";
    public const string KeyCombination = "combination";
    public const string PrefixAction = "action:";
    public const string PrefixCondition = "condition:";

    /// <summary>Something was chosen: one of the keys above, or a prefix with a node type's full name.</summary>
    [Signal]
    public delegate void ChosenEventHandler(string key);

    /// <summary>What may be offered.</summary>
    public enum Offer {
        Everything,
        Steps,
        Checks,
    }

    LineEdit _filter;
    ItemList _list;
    readonly List<(string Key, string Text, string Group)> _items = [];

    public override void _Ready() {
        var rows = new VBoxContainer { CustomMinimumSize = new Vector2(280, 320) };
        _filter = new LineEdit { PlaceholderText = "What goes here?", ClearButtonEnabled = true };
        _filter.Connect(LineEdit.SignalName.TextChanged, new Callable(this, MethodName.OnFilterChanged));
        _filter.Connect(Control.SignalName.GuiInput, new Callable(this, MethodName.OnFilterInput));
        _filter.Connect(LineEdit.SignalName.TextSubmitted, new Callable(this, MethodName.OnSubmitted));
        _list = new ItemList { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        _list.Connect(ItemList.SignalName.ItemActivated, new Callable(this, MethodName.OnActivated));
        _list.Connect(ItemList.SignalName.ItemClicked, new Callable(this, MethodName.OnClicked));
        rows.AddChild(_filter);
        rows.AddChild(_list);
        AddChild(rows);
    }

    /// <summary>Opens at a point on the screen, with what <paramref name="offer"/> allows.</summary>
    public void OpenAt(Vector2 screenPosition, Offer offer) {
        NodeTypeRegistry.Refresh();
        _items.Clear();
        if (offer != Offer.Checks) {
            _items.Add((KeyLine, "Line", "Steps"));
            _items.Add((KeyChoice, "Choice", "Steps"));
            _items.Add((KeyBranch, "Branch", "Steps"));
            _items.Add((KeyEnd, "End", "Steps"));
            _items.Add((KeyLeave, "Leave choice", "Steps"));
            if (offer == Offer.Everything) _items.Add((KeyEntry, "Entry", "Steps"));
            foreach (var type in NodeTypeRegistry.Types.Where(t => typeof(ActionNode).IsAssignableFrom(t.Type))) {
                _items.Add((PrefixAction + type.Type.FullName, $"Action: {type.Name}", "Actions"));
            }
        }
        if (offer != Offer.Steps) {
            _items.Add((KeyCombination, "Combination (all, one or none of)", "Conditions"));
            foreach (var type in NodeTypeRegistry.Types.Where(t => typeof(ConditionNode).IsAssignableFrom(t.Type))) {
                _items.Add((PrefixCondition + type.Type.FullName, $"Condition: {type.Name}", "Conditions"));
            }
        }

        _filter.Text = "";
        Populate();
        Position = (Vector2I) screenPosition;
        Popup();
        _filter.GrabFocus();
    }

    /// <summary>The keys on offer right now, in order, as the filter leaves them.</summary>
    public IReadOnlyList<string> Shown => [.. Enumerable.Range(0, _list.ItemCount).Select(i => _list.GetItemMetadata(i).AsString())];

    void Populate() {
        _list.Clear();
        // Spaces count for nothing: "probeaction" finds "Probe action".
        var needle = Squeezed(_filter.Text);
        foreach (var (key, text, _) in _items) {
            if (needle != "" && !Squeezed(text).Contains(needle, System.StringComparison.OrdinalIgnoreCase)) continue;
            var index = _list.AddItem(text);
            _list.SetItemMetadata(index, key);
        }
        if (_list.ItemCount > 0) _list.Select(0);
    }

    static string Squeezed(string text) => (text ?? "").Replace(" ", "");

    void OnFilterChanged(string text) => Populate();

    /// <summary>Up and down move through the list without leaving the search field.</summary>
    void OnFilterInput(InputEvent @event) {
        if (@event is not InputEventKey { Pressed: true } key || _list.ItemCount == 0) return;
        var at = _list.GetSelectedItems().FirstOrDefault();
        var to = key.Keycode switch {
            Key.Down => Mathf.Min(at + 1, _list.ItemCount - 1),
            Key.Up => Mathf.Max(at - 1, 0),
            _ => -1,
        };
        if (to < 0) return;
        _list.Select(to);
        _list.EnsureCurrentIsVisible();
        _filter.AcceptEvent();
    }

    void OnSubmitted(string text) {
        var selected = _list.GetSelectedItems();
        if (selected.Length > 0) Choose(selected[0]);
    }

    void OnActivated(long index) => Choose((int) index);

    void OnClicked(long index, Vector2 at, long button) {
        if (button == (long) MouseButton.Left) Choose((int) index);
    }

    /// <summary>Takes the item at <paramref name="index"/> among those shown.</summary>
    public void Choose(int index) {
        if (index < 0 || index >= _list.ItemCount) return;
        var key = _list.GetItemMetadata(index).AsString();
        Hide();
        EmitSignal(SignalName.Chosen, key);
    }

    /// <summary>Filters as if typed. For tests.</summary>
    public void Filter(string text) {
        _filter.Text = text;
        Populate();
    }
}
#endif
