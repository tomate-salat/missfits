#if TOOLS
using System.Collections.Generic;
using System.Linq;
using Godot;
using Misscore;
using Misscore.Editor;
using Misspeak;
using Misspeak.Editor;
using Misspeak.Legacy;
using Misspeak.Tests;

/// <summary>
/// Self test of the dialogue graph editor, run outside the editor: the panel and its graph work
/// without one, only the editor's undo history and the Inspector are missing.
/// <code>
/// godot --headless --path &lt;project&gt; res://addons/misspeak/tests/editor_self_test.tscn
/// </code>
/// </summary>
public partial class SpeakEditorSelfTest : Node {
    readonly List<string> _failures = [];
    int _checks;

    DialogueEditorPanel _panel;
    DialogueGraphEdit _graph;
    Dialogue _dialogue;
    DialogueEntry _entry;
    DialogueLine _welcome;
    DialogueLine _question;
    DialogueChoice _choice;
    DialogueOption _buy;
    DialogueOption _nothing;
    DialogueLine _blade;
    DialogueCondition _gold;
    readonly DialogueSpeaker _smith = new() { Name = "Smith" };

    Resource _lastEdited;

    public override async void _Ready() {
        // The probes are hidden from the pickers in the editor; the tests create them through one.
        NodeTypeRegistry.IncludeTestTypes = true;
        BuildDialogue();

        _panel = new DialogueEditorPanel();
        AddChild(_panel);
        _panel.Size = new Vector2(1400, 800);
        _panel.EditInInspector = resource => {
            _lastEdited = resource;
            _panel.Highlight(resource);
        };
        _panel.OpenDialogue(_dialogue);
        _graph = _panel.Graph;
        await Settle();

        EditorSourcesDoNotWireDelegates();
        BoxesRowsAndWiresExist();
        await StacksHangUnderEachOther();
        await TextIsTypedInTheBoxes();
        await TheSearchMakesWhatGoesHere();
        await WiresAreDetoursAndChecksAreDashed();
        await OptionsAndCasesAreRows();
        await ModesAreSwitchedInTheBox();
        await DeletingClosesStacksAndLeavesWiresLoose();
        await DuplicatesKeepTheirOwnWires();
        await SelectingGoesToTheInspector();
        await UndoRestoresEverything();
        await AnOlderDialogueOpensAsSteps();
        await SavingAndRevertingFollowTheFile();
        await TheGraphShowsWhereARunningDialogueIs();

        foreach (var failure in _failures) GD.PrintErr($"FAIL  {failure}");
        GD.Print($"misspeak editor self test: {_checks - _failures.Count}/{_checks} checks passed");
        System.GC.Collect();
        System.GC.WaitForPendingFinalizers();
        GetTree().Quit(_failures.Count == 0 ? 0 : 1);
    }

    void BuildDialogue() {
        _dialogue = new Dialogue();
        _gold = new DialogueCondition { Condition = new SpeakProbeCondition { AtLeast = 1 }, GraphPosition = new Vector2(-220, 200) };
        _dialogue.Checks.Add(_gold);

        _blade = new DialogueLine { SpokenBy = _smith, Text = "A fine blade, forged in the old way, and worth every single coin of its price.", GraphPosition = new Vector2(520, 40) };
        _buy = new DialogueOption { Text = "A sword.", Wire = _blade.Id, ConditionIds = [_gold.Id] };
        _nothing = new DialogueOption { Text = "Nothing." };
        _choice = new DialogueChoice { Options = [_buy, _nothing] };
        _question = new DialogueLine { SpokenBy = _smith, Text = "What do you need?", Below = _choice.Id };
        _welcome = new DialogueLine { SpokenBy = _smith, Text = "Welcome.", Below = _question.Id };
        _entry = new DialogueEntry { Name = "Smith", Below = _welcome.Id, GraphPosition = new Vector2(40, 40) };
        foreach (var step in new DialogueStep[] { _entry, _welcome, _question, _choice, _blade }) _dialogue.Steps.Add(step);
    }

    // ---- structure ---------------------------------------------------------------------------

    void BoxesRowsAndWiresExist() {
        Check("every step and check has a box", _dialogue.Steps.All(s => _graph.BoxFor(s.Id) != null) && _graph.CheckBoxFor(_gold.Id) != null);
        Check("a choice has a header saying what it is", Header(_choice) == "Choice");
        Check("a line, an entry or an action is one row, without a header",
            _graph.BoxFor(_welcome.Id).GetNodeOrNull("Header") == null && _graph.BoxFor(_welcome.Id).GetChildren().OfType<GraphRow>().Count() == 1);
        Check("an entry shows its name, marked as the start; a line who speaks it", Row(_entry, StepBox.PartWire).Text == "▶ Smith" && Speaker(_welcome) == "Smith");
        Check("a line shows what it says", Row(_welcome, StepBox.PartText).Text == "Welcome.");
        Check("a long line is cut short", Row(_blade, StepBox.PartText).Text.EndsWith("…"));
        Check("an option shows its text and its conditions", Row(_choice, StepBox.PartOption, _buy.Id).Text.StartsWith("“A sword.”") && Row(_choice, StepBox.PartOption, _buy.Id).Text.Contains("if SpeakProbeCondition"));
        Check("an option's wire is a connection from its row to the step it leads to",
            Wires().Contains($"{_choice.Id}:{_graph.BoxFor(_choice.Id).OutputPortOf($"option:{_buy.Id}")}>{_blade.Id}"));
        Check("an entry has no input, a step has one", _graph.BoxFor(_entry.Id).ArrivalPort == -1 && _graph.BoxFor(_blade.Id).ArrivalPort == 0);
        Check("a check is a dashed wire into the option's input, not a connection",
            _graph.Dashed.Wires.Contains(new DashedWire(_gold.Id, 0, _choice.Id, _graph.BoxFor(_choice.Id).CheckPortOf($"option:{_buy.Id}")))
            && !_graph.GetConnectionList().Any(c => c["from_node"].AsStringName() == _gold.Id));
        Check("the stack is no wire", !Wires().Any(w => w.StartsWith($"{_entry.Id}:") || w.StartsWith($"{_welcome.Id}:")));
    }

    async System.Threading.Tasks.Task StacksHangUnderEachOther() {
        var entry = _graph.BoxFor(_entry.Id);
        var welcome = _graph.BoxFor(_welcome.Id);
        var question = _graph.BoxFor(_question.Id);
        Check("a step hangs right under the one above it",
            welcome.PositionOffset.X == entry.PositionOffset.X && Mathf.Abs(welcome.PositionOffset.Y - (entry.PositionOffset.Y + entry.Size.Y - 2)) < 1
            && question.PositionOffset.Y > welcome.PositionOffset.Y);

        // Dragged by its top, a stack moves as one.
        await Drag([entry], new Vector2(80, 20));
        Check("dragging the top of a stack takes the rest along",
            welcome.PositionOffset.X == entry.PositionOffset.X && _entry.Below == _welcome.Id && _entry.GraphPosition == entry.PositionOffset);

        // Dragged out of the middle, a step takes what hangs under it, and the stack above closes.
        await Drag([_graph.BoxFor(_question.Id)], new Vector2(400, 300));
        Check("dragging a step out of a stack takes it and what hangs below it", _welcome.Below == "" && _question.Below == _choice.Id);

        // Dropped close under another step, it snaps in there, with what hung there going on below it.
        var question2 = _graph.BoxFor(_question.Id);
        var welcome2 = _graph.BoxFor(_welcome.Id);
        var target = welcome2.PositionOffset + new Vector2(0, welcome2.Size.Y + 6);
        await Drag([question2], target - question2.PositionOffset);
        Check("dropped under a step, it snaps in", _welcome.Below == _question.Id && _question.Below == _choice.Id);

        var end = _graph.AddStep(new DialogueEnd(), new Vector2(900, 600));
        await Settle();
        var endBox = _graph.BoxFor(end.Id);
        var welcome3 = _graph.BoxFor(_welcome.Id);
        await Drag([endBox], welcome3.PositionOffset + new Vector2(0, welcome3.Size.Y + 4) - endBox.PositionOffset);
        Check("an end dropped in the middle takes nothing under it: what was below comes loose",
            _welcome.Below == end.Id && end.Below == "" && _dialogue.Above(_question) == null);
        await Drag([_graph.BoxFor(_question.Id)], _graph.BoxFor(_welcome.Id).PositionOffset + new Vector2(0, _graph.BoxFor(_welcome.Id).Size.Y + 4) - _graph.BoxFor(_question.Id).PositionOffset);
        Check("and snapped back in, it goes under the line again, the end under what it brought along", _welcome.Below == _question.Id && _question.Below == _choice.Id && _choice.Below == end.Id);
        _graph.DeleteBoxes([end.Id]);
        await Settle();
        Check("an entry never snaps under anything", _graph.SnapTarget(_graph.BoxFor(_entry.Id)) == null);
    }

    async System.Threading.Tasks.Task TextIsTypedInTheBoxes() {
        var box = _graph.BoxFor(_welcome.Id);
        _graph.Pick(box.Name, StepBox.PartText);
        _graph.BeginTyping(box, StepBox.PartText, "");
        Check("a line opens a field for its text", box.Typing is TextEdit { Text: "Welcome." });
        ((TextEdit) box.Typing).Text = "Welcome, stranger.";
        box.EndTyping(keep: true);
        await Settle();
        Check("what was typed is the line's text", _welcome.Text == "Welcome, stranger." && Row(_welcome, StepBox.PartText).Text == "Welcome, stranger.");
        Check("and the box is as high as its text again", Mathf.Abs(_graph.BoxFor(_welcome.Id).Size.Y - _graph.BoxFor(_welcome.Id).GetCombinedMinimumSize().Y) < 1);

        box = _graph.BoxFor(_welcome.Id);
        _graph.BeginTyping(box, StepBox.PartText, "");
        ((TextEdit) box.Typing).Text = "Welcome.";
        box.EndTyping(keep: true, onward: true);
        await Settle();
        await Settle();
        var next = _dialogue.FindStep(_welcome.Below) as DialogueLine;
        Check("Enter goes on to a new line right below, by the same speaker, open for typing",
            next != null && next != _question && next.Below == _question.Id && next.SpokenBy == _smith && _graph.BoxFor(next.Id)?.Typing != null);
        _graph.BoxFor(next.Id).EndTyping(keep: false);
        _graph.DeleteBoxes([next.Id]);
        await Settle();
        Check("deleting it closes the stack again", _welcome.Below == _question.Id);

        box = _graph.BoxFor(_welcome.Id);
        _graph.BeginTyping(box, StepBox.PartSpeaker, "");
        Check("the speaker is typed in the header", box.Typing is LineEdit { Text: "Smith" });
        ((LineEdit) box.Typing).Text = "Guard";
        box.EndTyping(keep: true);
        await Settle();
        var guard = _welcome.SpokenBy;
        Check("a new name makes a speaker of that name", guard is { Name: "Guard" } && guard != _smith && Speaker(_welcome) == "Guard");
        box = _graph.BoxFor(_welcome.Id);
        _graph.BeginTyping(box, StepBox.PartSpeaker, "");
        ((LineEdit) box.Typing).Text = "Smith";
        box.EndTyping(keep: true);
        await Settle();
        Check("a name the dialogue knows is that speaker", _welcome.SpokenBy == _smith);

        var choice = _graph.BoxFor(_choice.Id);
        _graph.BeginTyping(choice, StepBox.PartOption, _nothing.Id);
        ((LineEdit) choice.Typing).Text = "Nothing, thanks.";
        choice.EndTyping(keep: true);
        await Settle();
        Check("an option's text is typed in its row", _nothing.Text == "Nothing, thanks.");

        var entry = _graph.BoxFor(_entry.Id);
        _graph.BeginTyping(entry, StepBox.PartTitle, "");
        ((LineEdit) entry.Typing).Text = "Forge";
        entry.EndTyping(keep: true);
        await Settle();
        Check("and an entry's name in its header", _entry.Name == "Forge" && Row(_entry, StepBox.PartWire).Text == "▶ Forge");

        choice = _graph.BoxFor(_choice.Id);
        _graph.BeginTyping(choice, StepBox.PartOption, _nothing.Id);
        ((LineEdit) choice.Typing).Text = "Never mind.";
        choice.EndTyping(keep: false);
        await Settle();
        Check("Escape drops what was typed", _nothing.Text == "Nothing, thanks.");
    }

    async System.Threading.Tasks.Task TheSearchMakesWhatGoesHere() {
        _graph.OpenSearch(new Vector2(800, 400), StepSearch.Offer.Everything);
        Check("the search offers steps, actions and conditions",
            _graph.Search.Shown.Contains(StepSearch.KeyLine) && _graph.Search.Shown.Contains(StepSearch.KeyCombination)
            && _graph.Search.Shown.Any(k => k == StepSearch.PrefixAction + typeof(SpeakProbeAction).FullName)
            && _graph.Search.Shown.Any(k => k == StepSearch.PrefixCondition + typeof(SpeakProbeCondition).FullName));
        _graph.Search.Filter("speakprobeaction");
        Check("and narrows down as one types", _graph.Search.Shown.SequenceEqual([StepSearch.PrefixAction + typeof(SpeakProbeAction).FullName]));
        _graph.Search.Choose(0);
        await Settle();
        var action = _dialogue.Steps.OfType<DialogueAction>().LastOrDefault();
        Check("choosing makes it where the search was opened", action is { Action: SpeakProbeAction } && action.GraphPosition == new Vector2(800, 400));

        // A wire dropped on empty canvas offers only steps, and wires what is made.
        var blade = _graph.BoxFor(_blade.Id);
        _graph.EmitSignal(GraphEdit.SignalName.ConnectionToEmpty, blade.Name, blade.OutputPortOf(StepBox.PartWire), new Vector2(700, 500));
        Check("from a step's output, only steps are offered", !_graph.Search.Shown.Any(k => k.StartsWith(StepSearch.PrefixCondition)) && _graph.Search.Shown.Contains(StepSearch.KeyEnd));
        _graph.Search.Filter("End");
        _graph.Search.Choose(0);
        await Settle();
        var end = _dialogue.Steps.OfType<DialogueEnd>().LastOrDefault();
        Check("and the new step is where the wire leads", end != null && _blade.Wire == end.Id);

        var choice = _graph.BoxFor(_choice.Id);
        _graph.EmitSignal(GraphEdit.SignalName.ConnectionFromEmpty, choice.Name, choice.CheckPortOf($"option:{_nothing.Id}"), new Vector2(100, 600));
        Check("from a check input, only conditions are offered", _graph.Search.Shown.All(k => k == StepSearch.KeyCombination || k.StartsWith(StepSearch.PrefixCondition)));
        _graph.Search.Filter("Combination");
        _graph.Search.Choose(0);
        await Settle();
        var combination = _dialogue.Checks.OfType<DialogueCombination>().LastOrDefault();
        Check("and the new check is wired into it", combination != null && _nothing.ConditionIds.SequenceEqual([combination.Id]));

        _graph.DeleteBoxes([action.Id, end.Id, combination.Id]);
        await Settle();
        Check("deleting what was made takes its wires along", _blade.Wire == "" && _nothing.ConditionIds.Count == 0 && _graph.CheckBoxFor(combination.Id) == null);
    }

    async System.Threading.Tasks.Task WiresAreDetoursAndChecksAreDashed() {
        var question = _graph.BoxFor(_question.Id);
        _graph.EmitSignal(GraphEdit.SignalName.ConnectionRequest, question.Name, question.OutputPortOf(StepBox.PartWire), _blade.Id, 0);
        await Settle();
        Check("dragging a line's output onto a step makes it its detour", _question.Wire == _blade.Id);

        question = _graph.BoxFor(_question.Id);
        _graph.EmitSignal(GraphEdit.SignalName.DisconnectionRequest, question.Name, question.OutputPortOf(StepBox.PartWire), _blade.Id, 0);
        await Settle();
        Check("pulling it off takes the detour away", _question.Wire == "");

        var choice = _graph.BoxFor(_choice.Id);
        _graph.EmitSignal(GraphEdit.SignalName.ConnectionRequest, _gold.Id, 0, choice.Name, choice.CheckPortOf($"option:{_nothing.Id}"));
        await Settle();
        Check("dragging a check onto an option's input hands it over", _nothing.ConditionIds.SequenceEqual([_gold.Id]));
        Check("one check can feed many inputs", _buy.ConditionIds.Contains(_gold.Id));
        Check("and is drawn dashed to each", _graph.Dashed.Wires.Count(w => w.From == _gold.Id) == 2);

        var all = (DialogueCombination) _graph.AddCheck(new DialogueCombination(), new Vector2(-400, 300));
        var any = (DialogueCombination) _graph.AddCheck(new DialogueCombination { Mode = CombineMode.Any }, new Vector2(-400, 400), fedBy: all.Id);
        await Settle();
        _graph.EmitSignal(GraphEdit.SignalName.ConnectionRequest, any.Id, 0, all.Id, 0);
        await Settle();
        Check("a combination cannot take what it feeds", all.InputIds.Count == 0 && any.InputIds.SequenceEqual([all.Id]));

        var wire = _graph.Dashed.Wires.First(w => w.From == _gold.Id && w.To == _choice.Id && w.ToPort == _graph.BoxFor(_choice.Id).CheckPortOf($"option:{_nothing.Id}"));
        _graph.CutCheck(wire);
        await Settle();
        Check("a dashed wire can be deleted on its own", _nothing.ConditionIds.Count == 0 && _buy.ConditionIds.Contains(_gold.Id));

        var welcome = _graph.BoxFor(_welcome.Id);
        _graph.EmitSignal(GraphEdit.SignalName.ConnectionRequest, _gold.Id, 0, welcome.Name, welcome.ArrivalPort);
        await Settle();
        Check("a line takes checks at its one input", _welcome.ConditionIds.SequenceEqual([_gold.Id])
                                                    && _graph.Dashed.Wires.Contains(new DashedWire(_gold.Id, 0, _welcome.Id, 0)));
        _graph.EmitSignal(GraphEdit.SignalName.ConnectionRequest, _gold.Id, 0, _choice.Id, 0);
        await Settle();
        Check("a choice's header takes none", !_graph.Dashed.Wires.Any(w => w.To == _choice.Id && w.ToPort == 0));
        _graph.UnwireChecks(_welcome.Id, StepBox.PartText);
        await Settle();
        _graph.DeleteBoxes([all.Id, any.Id]);
        await Settle();
    }

    async System.Threading.Tasks.Task OptionsAndCasesAreRows() {
        _graph.AddRow(_choice.Id);
        await Settle();
        await Settle();
        var added = _choice.Options.Last();
        Check("+ option adds an option, open for typing", _choice.Options.Count == 3 && _graph.BoxFor(_choice.Id).Typing != null);
        _graph.BoxFor(_choice.Id).EndTyping(keep: false);
        _graph.MoveRow(_choice.Id, StepBox.PartOption, added.Id, -1);
        await Settle();
        Check("options move up and down", _choice.Options.IndexOf(added) == 1);

        _graph.Pick(_choice.Id, StepBox.PartOption, added.Id);
        _graph.EmitSignal(GraphEdit.SignalName.DeleteNodesRequest, new Godot.Collections.Array<StringName> { _choice.Id });
        await Settle();
        Check("Delete with an option picked deletes that option, not the choice", _choice.Options.Count == 2 && _graph.BoxFor(_choice.Id) != null);

        var branch = (DialogueBranch) _graph.AddStep(new DialogueBranch { Cases = [new DialogueCase()] }, new Vector2(900, 100));
        await Settle();
        Check("a case without conditions warns that it is never taken", Row(branch, StepBox.PartCase, branch.Cases[0].Id).Warning.Contains("never"));
        _graph.AddRow(branch.Id);
        await Settle();
        Check("+ case adds a case, above otherwise", branch.Cases.Count == 2 && _graph.BoxFor(branch.Id).OutputPortOf(StepBox.PartElse) == 2);
        _graph.DeleteBoxes([branch.Id]);
        await Settle();
    }

    async System.Threading.Tasks.Task ModesAreSwitchedInTheBox() {
        var mode = _graph.BoxFor(_choice.Id).GetNode<Button>("Header/Mode");
        Check("a choice shows its mode", mode.Text == "once");
        mode.EmitSignal(BaseButton.SignalName.Pressed);
        await Settle();
        Check("the button goes on to the next", _choice.Mode == ChoiceMode.Repeat && _graph.BoxFor(_choice.Id).GetNode<Button>("Header/Mode").Text == "⟳ repeat");
        Check("a repeating choice without a way out warns", _graph.BoxFor(_choice.Id).GetNode<Label>("Header/Warning").Text == "⚠");
        mode.EmitSignal(BaseButton.SignalName.Pressed);
        mode.EmitSignal(BaseButton.SignalName.Pressed);
        await Settle();
        Check("and round again", _choice.Mode == ChoiceMode.Once && _graph.BoxFor(_choice.Id).GetNode<Label>("Header/Warning").Text == "");
    }

    async System.Threading.Tasks.Task DeletingClosesStacksAndLeavesWiresLoose() {
        var before = _graph.TakeSnapshot();
        _graph.DeleteBoxes([_question.Id]);
        await Settle();
        Check("deleting a step out of a stack closes the stack", _welcome.Below == _choice.Id && _graph.BoxFor(_question.Id) == null);
        _graph.DeleteBoxes([_blade.Id]);
        await Settle();
        Check("wires to a deleted step are left without a detour", _buy.Wire == "" && _graph.BoxFor(_choice.Id) != null);
        _graph.DeleteBoxes([_gold.Id]);
        await Settle();
        Check("a deleted check leaves every input it fed", _buy.ConditionIds.Count == 0);
        _graph.RestoreSnapshot(before);
        await Settle();
        Check("all of it comes back with the snapshot from before",
            _welcome.Below == _question.Id && _buy.Wire == _blade.Id && _buy.ConditionIds.SequenceEqual([_gold.Id]) && _graph.BoxFor(_question.Id) != null);
    }

    async System.Threading.Tasks.Task DuplicatesKeepTheirOwnWires() {
        var steps = _dialogue.Steps.Count;
        _graph.Duplicate([_question.Id, _choice.Id, _blade.Id]);
        await Settle();
        var copies = _dialogue.Steps.Skip(steps).ToList();
        var question = copies.OfType<DialogueLine>().FirstOrDefault(l => l.Text == _question.Text);
        var choice = copies.OfType<DialogueChoice>().FirstOrDefault();
        var blade = copies.OfType<DialogueLine>().FirstOrDefault(l => l.Text == _blade.Text);
        Check("duplicating copies the steps", copies.Count == 3 && question != null && choice != null && blade != null);
        Check("a stack among the copies stays among them", question?.Below == choice?.Id);
        Check("a wire among them too", choice?.Options[0].Wire == blade?.Id && choice?.Options[0].Id != _buy.Id);
        Check("the checks they use are the same", choice?.Options[0].ConditionIds.SequenceEqual([_gold.Id]) == true);
        Check("speakers are not copied", question?.SpokenBy == _smith);
        _graph.DeleteBoxes(copies.Select(c => (StringName) c.Id));
        await Settle();
    }

    async System.Threading.Tasks.Task SelectingGoesToTheInspector() {
        _graph.Pick(_choice.Id, StepBox.PartOption, _buy.Id);
        await Settle();
        Check("picking an option shows the option", _lastEdited == _buy);
        await Settle();
        Check("picking does not make a box any higher than what it shows needs",
            _graph.Boxes().All(b => Mathf.Abs(b.Size.Y - b.GetCombinedMinimumSize().Y) < 1));
        Check("a stack is as wide as its widest box", _graph.BoxFor(_welcome.Id).Size.X == _graph.BoxFor(_choice.Id).Size.X);
        _graph.Pick(_gold.Id);
        await Settle();
        Check("picking a condition shows its node", _lastEdited == _gold.Condition);

        var action = (DialogueAction) _graph.AddStep(new DialogueAction { Action = new SpeakProbeAction() }, new Vector2(900, 300));
        await Settle();
        _graph.Pick(action.Id);
        await Settle();
        Check("picking an action shows its node", _lastEdited == action.Action);

        _panel.Highlight(_question);
        Check("the Inspector showing a step selects its box", _graph.BoxFor(_question.Id).Selected && !_graph.BoxFor(action.Id).Selected);
        _panel.Highlight(_nothing);
        Check("an option, its row", _graph.BoxFor(_choice.Id) is { Selected: true, PickedKind: StepBox.PartOption } box && box.PickedId == _nothing.Id);
        _graph.DeleteBoxes([action.Id]);
        await Settle();
    }

    async System.Threading.Tasks.Task UndoRestoresEverything() {
        var before = _graph.TakeSnapshot();
        _graph.MoveRow(_choice.Id, StepBox.PartOption, _nothing.Id, -1);
        _graph.UnwireChecks(_choice.Id, $"option:{_buy.Id}");
        _graph.TakeOut(_question.Id);
        await Settle();
        var after = _graph.TakeSnapshot();
        Check("edits happened", _choice.Options[0] == _nothing && _buy.ConditionIds.Count == 0 && _welcome.Below == "");
        _graph.RestoreSnapshot(before);
        await Settle();
        Check("undo puts order, checks and stacks back", _choice.Options[0] == _buy && _buy.ConditionIds.SequenceEqual([_gold.Id]) && _welcome.Below == _question.Id);
        _graph.RestoreSnapshot(after);
        await Settle();
        Check("redo takes them out again", _choice.Options[0] == _nothing && _welcome.Below == "");
        _graph.RestoreSnapshot(before);
        await Settle();
    }

    async System.Threading.Tasks.Task AnOlderDialogueOpensAsSteps() {
        var old = new Dialogue();
        var section = new LegacyDialogueSection { Name = "Old" };
        section.Lines.Add(new LegacyDialogueLine { Text = "From before." });
        old.Sections.Add(section);
        _panel.OpenDialogue(old);
        await Settle();
        Check("a dialogue of sections opens as steps, wanting to be saved",
            _graph.Boxes().Count() == 2 && old.StartEntry is { Name: "Old" } && _panel.HasUnsavedChanges(old));
        _panel.OpenDialogue(_dialogue);
        await Settle();
    }

    // ---- saving ------------------------------------------------------------------------------

    async System.Threading.Tasks.Task SavingAndRevertingFollowTheFile() {
        const string path = "user://misspeak_editor_dialogue.tres";
        ResourceSaver.Save(_dialogue, path);
        _dialogue.TakeOverPath(path);
        _panel.SaveUnsaved();
        Check("saving clears the unsaved mark", !_panel.HasUnsavedChanges(_dialogue) && !_panel.UnsavedPaths().Contains(path));

        var added = _graph.AddStep(new DialogueLine { Text = "Extra" }, new Vector2(40, 600));
        _graph.AddReroute(new Vector2(300, 60), _choice.Id, 0);
        await Settle();
        _graph.BoxFor(added.Id)?.EndTyping(keep: false);
        Check("an edit after saving marks it unsaved again", _panel.UnsavedPaths().Contains(path));

        _panel.RevertDialogue();
        await Settle();
        Check("reverting goes back to what the file holds", _dialogue.Steps.Count == 5 && _dialogue.FindStep(added.Id) == null && _dialogue.Reroutes.Count == 0
                                                            && _dialogue.Lines.Any(l => l.Text == "What do you need?"));
        Check("keeps the dialogue resource itself", ReferenceEquals(_panel.Dialogue, _dialogue) && _graph.BoxFor(added.Id) == null);
        Check("and leaves nothing unsaved", !_panel.HasUnsavedChanges(_dialogue));
    }

    // ---- live debugging ----------------------------------------------------------------------

    /// <summary>The editor half of the debug channel, fed the messages a running game sends.</summary>
    async System.Threading.Tasks.Task TheGraphShowsWhereARunningDialogueIs() {
        var router = new RunnerDebugRouter(MisspeakDebug.Prefix);
        var path = _dialogue.ResourcePath;
        var choice = _dialogue.Steps.OfType<DialogueChoice>().First();
        var buy = choice.Options[0];
        var question = _dialogue.FindStep(_dialogue.Above(choice).Id);
        var blade = _dialogue.Destination(buy.Wire);
        var overlay = _graph.WireOverlay;

        Check("a runner announcing itself is accepted", router.Handle("misspeak:register", [42L, path, "Smith"], _panel) && router.Selected == 42);

        router.Handle("misspeak:state", [42L, choice.Id, question.Id, (int) DialogueWait.Choice, 1, System.Array.Empty<string>()], _panel);
        var box = _graph.BoxFor(choice.Id);
        Check("the step the dialogue is at stands out", box.IsCurrent && box.Modulate.A == 1f && box.GetThemeStylebox("panel") is StyleBoxFlat outline && outline.BorderColor == GraphRow.Running);
        Check("the others fade", !_graph.BoxFor(blade.Id).IsCurrent && _graph.BoxFor(blade.Id).Modulate.A == StepBox.DimmedAlpha);
        Check("the options of a choice on offer are highlighted as not taken yet",
            overlay.Wires.SequenceEqual([new LiveWire(choice.Id, box.OutputPortOf($"option:{buy.Id}"), blade.Id, Taken: false)]));

        router.Handle("misspeak:state", [42L, blade.Id, blade.Id, (int) DialogueWait.Advance, 2, new[] { $"{choice.Id}|option:{buy.Id}" }], _panel);
        Check("a wire taken is highlighted as taken", overlay.Wires.SequenceEqual([new LiveWire(choice.Id, box.OutputPortOf($"option:{buy.Id}"), blade.Id, true)])
                                                     && _graph.BoxFor(blade.Id).IsCurrent && !_graph.BoxFor(choice.Id).IsCurrent);

        _graph.AddStep(new DialogueEnd(), new Vector2(40, 700));
        await Settle();
        Check("an edit that rebuilds the graph keeps the live picture", _graph.BoxFor(blade.Id).IsCurrent && overlay.Wires.Count == 1);

        router.Handle("misspeak:state", [42L, "", "", (int) DialogueWait.Nothing, 3, System.Array.Empty<string>()], _panel);
        Check("between talks nothing stands out and nothing fades", !_graph.BoxFor(blade.Id).IsCurrent && _graph.BoxFor(choice.Id).Modulate.A == 1f && overlay.Wires.Count == 0);

        router.Handle("misspeak:state", [42L, choice.Id, "", (int) DialogueWait.Choice, 4, System.Array.Empty<string>()], _panel);
        router.Reset(_panel);
        Check("when the game stops, the graph looks as it does while editing",
            _graph.Boxes().All(b => !b.IsCurrent && b.Modulate.A == 1f) && overlay.Wires.Count == 0);
    }

    // ---- sources -----------------------------------------------------------------------------

    /// <summary>
    /// A delegate-backed signal connection dies with the assembly reload that pressing play causes.
    /// The rule is held at the source level: no <c>+=</c> in the plugin classes, and no
    /// <c>Callable.From</c> anywhere under editor/.
    /// </summary>
    void EditorSourcesDoNotWireDelegates() {
        const string editor = "res://addons/misspeak/editor";
        string[] plugins = [$"{editor}/MisspeakEditorPlugin.cs", $"{editor}/DialogueInspectorPlugin.cs", $"{editor}/DialogueTranslationParser.cs"];

        var offenders = new List<string>();
        var scanned = 0;
        foreach (var path in DirAccess.GetFilesAt(editor).Where(f => f.EndsWith(".cs")).Select(f => $"{editor}/{f}")) {
            using var source = FileAccess.Open(path, FileAccess.ModeFlags.Read);
            if (source == null) continue;
            scanned++;

            var lines = source.GetAsText().Split('\n');
            for (var i = 0; i < lines.Length; i++) {
                var line = lines[i].Trim();
                if (line.StartsWith("//")) continue;
                if (line.Contains("Callable.From") || (plugins.Contains(path) && line.Contains("+="))) offenders.Add($"{path}:{i + 1}");
            }
        }
        foreach (var offender in offenders) GD.PrintErr($"      delegate wiring at {offender}");

        Check("the source check read the editor sources", scanned >= 6);
        Check("no editor source wires a signal through a delegate", offenders.Count == 0);
    }

    // ---- helpers -----------------------------------------------------------------------------

    /// <summary>Moves boxes as a drag would: selected, moved by <paramref name="by"/>, let go.</summary>
    async System.Threading.Tasks.Task Drag(IEnumerable<GraphElement> boxes, Vector2 by) {
        var list = boxes.ToList();
        foreach (var element in _graph.GetChildren().OfType<GraphElement>()) element.Selected = list.Contains(element);
        _graph.EmitSignal(GraphEdit.SignalName.BeginNodeMove);
        foreach (var box in list) box.PositionOffset += by;
        _graph.EmitSignal(GraphEdit.SignalName.EndNodeMove);
        await Settle();
        await Settle();
    }

    string Header(DialogueStep step) => _graph.BoxFor(step.Id)?.GetNodeOrNull<Label>("Header/Kind")?.Text;

    string Speaker(DialogueStep step) => _graph.BoxFor(step.Id)?.SpeakerText;

    GraphRow Row(DialogueStep step, string kind, string id = "") => _graph.BoxFor(step.Id)?.Row(kind, id);

    List<string> Wires() => [.. _graph.GetConnectionList().Select(c => $"{c["from_node"].AsStringName()}:{c["from_port"].AsInt32()}>{c["to_node"].AsStringName()}")];

    async System.Threading.Tasks.Task Settle() {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    void Check(string what, bool condition) {
        _checks++;
        if (!condition) _failures.Add(what);
    }
}
#endif
