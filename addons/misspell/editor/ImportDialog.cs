#if TOOLS
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Misspell.Editor;

/// <summary>
/// Picks texts from somewhere else — a translation CSV, or another set of catalogs — to import
/// into the open set, or to move there. The texts show as a tree of their keys, ticked to take;
/// ticking a folder ticks what is in it.
/// <para>
/// The source is plain C# and lost by an assembly reload, like the question; the panel asks again.
/// </para>
/// </summary>
[Tool]
public partial class ImportDialog : ConfirmationDialog {
    /// <summary>OK was pressed: the panel takes <see cref="Source"/>, <see cref="Picked"/> and <see cref="Move"/>.</summary>
    [Signal]
    public delegate void ChosenEventHandler();

    OptionButton _sources;
    CheckBox _move;
    Tree _tree;
    Label _summary;
    FileDialog _browse;
    readonly List<string> _paths = [];
    readonly Dictionary<TreeItem, CatalogRow> _rows = [];
    readonly Dictionary<string, TreeItem> _folders = [];
    bool _updating;

    public CatalogSet Target { get; private set; }
    public CatalogSet Source { get; private set; }
    public string SourcePath { get; private set; } = "";
    public bool SourceIsCsv => SourcePath.EndsWith(".csv", System.StringComparison.OrdinalIgnoreCase);
    public List<string> Problems { get; } = [];

    /// <summary>
    /// Move, not copy: the texts are taken out of the source. A CSV is only ever read.
    /// <para>
    /// An assembly reload saves and restores this like a field, in an order of its own: the check
    /// box may not be back yet. A throw there would leave every field after it empty.
    /// </para>
    /// </summary>
    public bool Move {
        get => _move?.ButtonPressed == true && !SourceIsCsv;
        set {
            if (_move != null) _move.ButtonPressed = value;
        }
    }

    public override void _Ready() {
        Title = "Import texts";
        OkButtonText = "Import";
        MinSize = new Vector2I(640, 520);

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 6);
        AddChild(box);

        var from = new HBoxContainer();
        box.AddChild(from);
        from.AddChild(new Label { Text = "From" });
        _sources = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, FitToLongestItem = false, TooltipText = "Translation CSVs and the other catalogs of the project" };
        _sources.Connect(OptionButton.SignalName.ItemSelected, new Callable(this, MethodName.OnSourcePicked));
        from.AddChild(_sources);
        var browse = new Button { Text = "Browse…", TooltipText = "Pick a .csv, .pot or .po file" };
        browse.Connect(BaseButton.SignalName.Pressed, new Callable(this, MethodName.OnBrowse));
        from.AddChild(browse);

        _move = new CheckBox { Text = "Move: take the texts out of where they come from (saves both at once, cannot be undone)" };
        _move.Connect(BaseButton.SignalName.Toggled, new Callable(this, MethodName.OnMoveToggled));
        box.AddChild(_move);

        var ticks = new HBoxContainer();
        box.AddChild(ticks);
        var all = new Button { Text = "All", Flat = true };
        all.Connect(BaseButton.SignalName.Pressed, new Callable(this, MethodName.PickAll));
        ticks.AddChild(all);
        var none = new Button { Text = "None", Flat = true };
        none.Connect(BaseButton.SignalName.Pressed, new Callable(this, MethodName.PickNone));
        ticks.AddChild(none);

        _tree = new Tree { Columns = 2, HideRoot = true, ColumnTitlesVisible = true, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        _tree.SetColumnTitle(0, "Text");
        _tree.SetColumnTitle(1, "Translation");
        _tree.SetColumnExpandRatio(0, 2);
        _tree.Connect(Tree.SignalName.ItemEdited, new Callable(this, MethodName.OnItemEdited));
        box.AddChild(_tree);

        _summary = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(600, 0) };
        box.AddChild(_summary);

        _browse = new FileDialog {
            FileMode = FileDialog.FileModeEnum.OpenFile,
            Access = FileDialog.AccessEnum.Resources,
            Filters = ["*.csv, *.pot, *.po ; Translations"],
            UseNativeDialog = false,
        };
        _browse.Connect(FileDialog.SignalName.FileSelected, new Callable(this, MethodName.Load));
        AddChild(_browse);

        Connect(AcceptDialog.SignalName.Confirmed, new Callable(this, MethodName.OnConfirmed));
    }

    /// <summary>Asks what to import into <paramref name="target"/>, offering <paramref name="sources"/>; the first is shown.</summary>
    public void Ask(CatalogSet target, List<(string Title, string Path)> sources) {
        Target = target;
        _sources.Clear();
        _paths.Clear();
        foreach (var (title, path) in sources) {
            _sources.AddItem(title);
            _paths.Add(path);
        }
        if (_paths.Count > 0) {
            _sources.Select(0);
            Load(_paths[0]);
        } else {
            Load("");
        }
        PopupCentered(new Vector2I(720, 560));
    }

    void OnSourcePicked(long index) {
        if (index >= 0 && index < _paths.Count) Load(_paths[(int) index]);
    }

    void OnBrowse() => _browse.PopupCentered(new Vector2I(800, 500));

    /// <summary>Reads a source and shows its texts, all ticked but those this set has already.</summary>
    public void Load(string path) {
        SourcePath = path ?? "";
        Problems.Clear();
        if (SourcePath.Length == 0) Source = null;
        else if (SourceIsCsv) Source = CsvCatalog.Read(SourcePath, Problems);
        else Source = CatalogSet.Open(SourcePath);
        if (Source != null && Target != null && Source.Files.Any(f => Target.Files.Any(t => t.Path == f.Path))) {
            Problems.Add("that is the catalog open here");
            Source = null;
        }

        // A browsed file the list does not have gets an entry of its own.
        var index = _paths.IndexOf(SourcePath);
        if (index < 0 && SourcePath.Length > 0) {
            _paths.Add(SourcePath);
            _sources.AddItem(SourcePath);
            index = _paths.Count - 1;
        }
        _sources.Select(index);

        _move.Disabled = Source == null || SourceIsCsv;
        if (SourceIsCsv) _move.ButtonPressed = false;
        Fill();
    }

    void Fill() {
        _tree.Clear();
        _rows.Clear();
        _folders.Clear();
        var root = _tree.CreateItem();
        if (Source == null) {
            Update();
            return;
        }

        var preview = Source.Languages.FirstOrDefault();
        var faded = new Color(1, 1, 1, 0.45f);
        // Folders first in each folder, as in the table: they are made as the keys need them, the texts after.
        foreach (var row in Source.Rows) {
            foreach (var folder in TranslationTable.FoldersOf(row.Id)) Folder(folder, root);
        }
        foreach (var row in Source.Rows) {
            var folders = TranslationTable.FoldersOf(row.Id);
            var item = _tree.CreateItem(folders.Length > 0 ? _folders[folders[^1]] : root);
            _rows[item] = row;
            var name = row.Id[(row.Id.LastIndexOf(TranslationTable.PathSeparator) + 1)..];
            item.SetCellMode(0, TreeItem.TreeCellMode.Check);
            item.SetEditable(0, true);
            item.SetText(0, row.Context == null ? name : $"{name}  ({row.Context})");
            item.SetTooltipText(0, row.Id);
            var there = Target?.Rows.Any(r => r.Key == row.Key) == true;
            item.SetChecked(0, !there);
            var text = preview == null ? "" : Source.EntryOf(row, preview)?.StringAt(0) ?? "";
            item.SetText(1, there ? "already here — only empty translations are filled" : text.Replace("\n", " ⏎ "));
            item.SetTooltipText(1, there ? "" : text);
            if (there) {
                item.SetCustomColor(0, faded);
                item.SetCustomColor(1, faded);
            }
        }
        foreach (var folder in _folders.Values) UpdateFolder(folder);
        Update();
    }

    TreeItem Folder(string path, TreeItem root) {
        if (_folders.TryGetValue(path, out var item)) return item;
        var parent = TranslationTable.FoldersOf(path) is { Length: > 0 } up ? Folder(up[^1], root) : root;
        item = _tree.CreateItem(parent);
        item.SetCellMode(0, TreeItem.TreeCellMode.Check);
        item.SetEditable(0, true);
        item.SetText(0, path[(path.LastIndexOf(TranslationTable.PathSeparator) + 1)..]);
        item.SetTooltipText(0, path);
        if (HasThemeIcon("Folder", "EditorIcons")) item.SetIcon(0, GetThemeIcon("Folder", "EditorIcons"));
        _folders[path] = item;
        return item;
    }

    public TreeItem ItemOf(string key) => _rows.FirstOrDefault(p => p.Value.Key == key).Key;

    public TreeItem FolderItem(string path) => _folders.GetValueOrDefault(path);

    /// <summary>The texts ticked, in the order of the source.</summary>
    public List<CatalogRow> Picked => Source == null ? [] : [.. Source.Rows.Where(r => ItemOf(r.Key)?.IsChecked(0) == true)];

    /// <summary>Ticks a text or a folder, with all in it; the folders above follow.</summary>
    public void SetPicked(TreeItem item, bool on) {
        _updating = true;
        Tick(item, on);
        for (var up = item.GetParent(); up != null && up != _tree.GetRoot(); up = up.GetParent()) UpdateFolder(up);
        _updating = false;
        Update();
    }

    static void Tick(TreeItem item, bool on) {
        item.SetChecked(0, on);
        item.SetIndeterminate(0, false);
        foreach (var child in item.GetChildren()) Tick(child, on);
    }

    /// <summary>A folder is ticked when all in it are, half when some are.</summary>
    static void UpdateFolder(TreeItem folder) {
        var leaves = Leaves(folder).ToList();
        var on = leaves.Count(l => l.IsChecked(0));
        folder.SetChecked(0, leaves.Count > 0 && on == leaves.Count);
        folder.SetIndeterminate(0, on > 0 && on < leaves.Count);
    }

    static IEnumerable<TreeItem> Leaves(TreeItem item) => item.GetChildCount() == 0 ? [item] : item.GetChildren().SelectMany(Leaves);

    void OnItemEdited() {
        if (_updating || _tree.GetEdited() is not { } item) return;
        SetPicked(item, item.IsChecked(0));
    }

    public void PickAll() => PickEverything(true);

    public void PickNone() => PickEverything(false);

    void PickEverything(bool on) {
        if (_tree.GetRoot() is not { } root) return;
        foreach (var child in root.GetChildren()) SetPicked(child, on);
    }

    void OnMoveToggled(bool on) => Update();

    void Update() {
        var picked = Picked;
        OkButtonText = Move ? "Move" : "Import";
        GetOkButton().Disabled = picked.Count == 0;
        if (Source == null) {
            _summary.Text = Problems.Count > 0 ? $"Cannot import from there: {Problems[0]}." : "Pick where the texts come from.";
            return;
        }
        var parts = new List<string> { $"{picked.Count} of {Source.Rows.Count} texts ticked" };
        var languages = Source.Languages.Select(f => f.Locale)
            .Where(l => l.Length > 0 && Target != null && Target.Languages.All(t => !string.Equals(t.Locale, l, System.StringComparison.OrdinalIgnoreCase)))
            .ToList();
        if (languages.Count > 0) parts.Add($"new languages here: {string.Join(", ", languages)}");
        if (Move) parts.Add("both are saved at once");
        if (Problems.Count > 0) parts.Add($"⚠ {Problems[0]}{(Problems.Count > 1 ? $" (and {Problems.Count - 1} more, see Output)" : "")}");
        _summary.Text = string.Join(" · ", parts);
    }

    void OnConfirmed() => EmitSignal(SignalName.Chosen);
}
#endif
