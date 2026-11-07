using System.Collections.Generic;
using System.Linq;
using Godot;
using Misscore;
using Misspeak;
using Misspeak.Legacy;
using Misspeak.Tests;

/// <summary>
/// Self test of the dialogue runtime. Runs headless and exits 0 when everything passes:
/// <code>
/// godot --headless --path &lt;project&gt; res://addons/misspeak/tests/self_test.tscn
/// </code>
/// </summary>
public partial class SpeakSelfTest : Node {
    const double Step = 0.1;

    readonly List<string> _failures = [];

    /// <summary>The speakers of every test, one per name — as they would be one file each.</summary>
    static readonly Dictionary<string, DialogueSpeaker> Speakers = [];

    static DialogueSpeaker Who(string name) {
        if (!Speakers.TryGetValue(name, out var speaker)) Speakers[name] = speaker = new DialogueSpeaker { Name = name };
        return speaker;
    }
    int _checks;

    public override void _Ready() {
        // stacks
        AStackIsSpokenTopToBottom();
        RunningOutEndsTheDialogue();
        ActionsRunInTheirTurn();
        ALineIsSkippedUnlessItsChecksHold();
        TextsAreFilledFromTheBlackboard();

        // detours
        AWireIsADetourThatComesBack();
        ABranchIsAnIfInTheStack();
        AnEndEndsEverything();
        CirclesThatNeverWaitEnd();

        // choices
        ChoicesComeWithTheLineAbove();
        ChoicesAreOfferedWhileTheirChecksHold();
        ChecksCombine();
        AChoiceCanRepeat();
        AChoiceCanRepeatUntilAllArePicked();

        // control
        CancellingEndsTheDialogue();
        StoppingTheRunnerPausesIt();
        AnActionCanCancelTheDialogue();
        StartingAnotherDialogueReplacesTheOneRunning();

        // showing
        EveryRunnerIsHeardInOnePlace();
        TheHudHidesDuringADialogue();
        OneBoxShowsEveryRunner();

        // translation
        TextsAreTranslated();

        // from behavior trees and state machines
        AnActionStartsADialogueAndWaitsForIt();
        AConditionTellsWhetherADialogueIsRunning();

        // live debugging
        TheDebugStreamSendsWhereADialogueIs();

        // instance isolation, serialisation, older files
        TwoRunnersOfOneDialogueAreIndependent();
        ADialogueSurvivesSavingAndLoading();
        AnOlderDialogueGetsSpeakerResources();
        SectionsBecomeStacksThatRunAsBefore();
        TheDemoDialogueStillPlays();
        ProblemsAreReported();

        foreach (var failure in _failures) GD.PrintErr($"FAIL  {failure}");
        GD.Print($"misspeak self test: {_checks - _failures.Count}/{_checks} checks passed");

        // Godot arrays the tests left behind are finalized now, not after the engine has shut down.
        System.GC.Collect();
        System.GC.WaitForPendingFinalizers();
        GetTree().Quit(_failures.Count == 0 ? 0 : 1);
    }

    // ---- stacks ------------------------------------------------------------------------------

    void AStackIsSpokenTopToBottom() {
        var d = new Dialogue();
        var lines = new[] { Line("Guard", "Halt."), Line("Guard", "State your business."), Line("You", "Just passing.") };
        Stack(d, [Enter("Gate"), .. lines]);
        var talk = new Talk(this, d);

        Check("nothing is said before a dialogue is started", !talk.Runner.IsActive && talk.Runner.Waiting == DialogueWait.Nothing);
        Check("a dialogue starts at its entry", talk.Runner.Start() && talk.Runner.IsActive);
        Check("its first line is shown at once, with who says it",
            talk.Log.SequenceEqual(["started", "Guard: Halt."]) && talk.Runner.Speaker == "Guard" && talk.Runner.Text == "Halt.");
        Check("along with the speaker's resource, for more than the name", talk.Runner.SpeakerInfo == Who("Guard"));
        Check("and it waits for the player to carry on", talk.Runner.Waiting == DialogueWait.Advance);

        talk.Runner.Tick(Step);
        Check("ticking does not move it on", talk.Log.Count == 2 && talk.Runner.Status == MissStatus.Running);

        Check("carrying on shows the line below", talk.Runner.Advance() && talk.Log.Last() == "Guard: State your business.");
        Check("and the one below that", talk.Runner.Advance() && talk.Log.Last() == "You: Just passing." && talk.Runner.Instance.Current == lines[2]);
        Check("there is nothing to choose where no choice is offered", !talk.Runner.Choose(0));
        talk.Free();
    }

    void RunningOutEndsTheDialogue() {
        var d = new Dialogue();
        Stack(d, Enter("End"), Line("", "Bye."));
        var talk = new Talk(this, d);
        talk.Runner.Start();

        Check("after the last line, with nowhere to go back to, the dialogue is over",
            talk.Runner.Advance() && !talk.Runner.IsActive && talk.Log.Last() == "finished");
        Check("with nothing left on show", talk.Runner.Text == "" && talk.Runner.Choices.Length == 0 && talk.Runner.Waiting == DialogueWait.Nothing);
        Check("and nothing to carry on with", !talk.Runner.Advance());
        talk.Runner.Tick(Step);
        Check("a runner with nothing left to say reports success", talk.Runner.Status == MissStatus.Success);

        Check("it can be started again", talk.Runner.Start() && talk.Runner.Text == "Bye.");
        var noEntry = new Dialogue();
        Stack(noEntry, Line("", "Lost."));
        Check("a dialogue without an entry cannot be played", DialogueInstance.Create(noEntry) == null);
        talk.Free();
    }

    void ActionsRunInTheirTurn() {
        var first = new SpeakProbeAction { RunningTicks = 2 };
        var second = new SpeakProbeAction { Result = MissStatus.Failure };
        var silent = new SpeakProbeAction();
        var d = new Dialogue();
        var steps = Stack(d, Enter("Work"), Act(first), Act(second), Line("", "Done."), Act(silent), Line("", "After."));
        var talk = new Talk(this, d);

        talk.Runner.Start();
        var running = talk.Runner.Instance.ActionOf((DialogueAction) steps[1]) as SpeakProbeAction;
        var after = talk.Runner.Instance.ActionOf((DialogueAction) steps[2]) as SpeakProbeAction;
        Check("an action step runs a copy of its action", running != null && !ReferenceEquals(running, first) && first.Ticks == 0);
        Check("while an action runs, the line below waits",
            talk.Runner.Waiting == DialogueWait.Actions && talk.Log.SequenceEqual(["started"]) && running.Ticks == 1);
        Check("and the player cannot carry on", !talk.Runner.Advance());

        talk.Runner.Tick(Step);
        Check("a running action is resumed, not restarted", running.BeforeRuns == 1 && running.Ticks == 2 && after.Ticks == 0);
        talk.Runner.Tick(Step);
        Check("actions run one after the other, each to its end", running.AfterRuns == 1 && after.Ticks == 1 && after.AfterRuns == 1);
        Check("the line follows once they are through, whatever they returned", talk.Log.Last() == "Done." && talk.Runner.Waiting == DialogueWait.Advance);

        talk.Runner.Tick(Step);
        Check("and they do not run again while it is shown", running.Ticks == 3 && after.Ticks == 1);

        var quietly = talk.Runner.Instance.ActionOf((DialogueAction) steps[4]) as SpeakProbeAction;
        Check("an action further down waits for its turn", quietly.Ticks == 0);
        talk.Runner.Advance();
        Check("and runs when it comes", quietly.Ticks == 1 && talk.Runner.Text == "After.");
        talk.Free();
    }

    void ALineIsSkippedUnlessItsChecksHold() {
        var met = Entry("met", Variant.Type.Int, 0);
        var d = new Dialogue();
        d.Blackboard.Add(met);
        var again = Line("Smith", "You again.");
        Needs(d, again.ConditionIds, met, 1);
        var hidden = Line("Smith", "Never.");
        Needs(d, hidden.ConditionIds, met, 99);
        var skipped = new SpeakProbeAction();
        var aside = Stack(d, Act(skipped));
        hidden.Wire = aside[0].Id;
        Stack(d, Enter("Hello"), again, Line("Smith", "Welcome."), hidden);
        var talk = new Talk(this, d);

        talk.Runner.Start();
        Check("a line whose checks do not hold is left out", talk.Runner.Text == "Welcome.");
        talk.Runner.Advance();
        Check("and so is its detour", !talk.Runner.IsActive && (talk.Runner.Instance.ActionOf((DialogueAction) aside[0]) as SpeakProbeAction)?.Ticks == 0);

        talk.Runner.Blackboard.Set("met", 1);
        talk.Runner.Start();
        Check("once they hold, it is spoken in its place", talk.Runner.Text == "You again." && talk.Runner.Advance() && talk.Runner.Text == "Welcome.");
        talk.Free();
    }

    void TextsAreFilledFromTheBlackboard() {
        var gold = Entry("gold", Variant.Type.Int, 5);
        var name = Entry("hero", Variant.Type.String, "Ada");
        var action = new SpeakProbeAction();
        Bind(action.Counter, gold);
        var d = new Dialogue();
        d.Blackboard.Add(gold);
        d.Blackboard.Add(name);
        Stack(d, Enter("Purse"), Act(action), Line("{hero}", "I have {gold} coins, {stranger}."), Choose(Option("Keep all {gold}.")));
        var talk = new Talk(this, d);

        talk.Runner.Start();
        Check("a runner's blackboard holds the dialogue's entries", talk.Runner.Blackboard.Get<string>("hero") == "Ada");
        Check("an action writes to it through its link", talk.Runner.Blackboard.Get<int>("gold") == 6);
        Check("placeholders in a text take the entries' values, unknown ones stay as written",
            talk.Runner.Text == "I have 6 coins, {stranger}." && talk.Runner.Speaker == "Ada");
        Check("and so do those in a choice", talk.Runner.Choices.SequenceEqual(["Keep all 6."]));
        talk.Free();
    }

    // ---- detours -----------------------------------------------------------------------------

    void AWireIsADetourThatComesBack() {
        var quest = new SpeakProbeAction();
        var d = new Dialogue();
        var side = Stack(d, Act(quest));
        var entry = Enter("Start");
        entry.Wire = side[0].Id;
        var aside = Stack(d, Line("", "Aside one."), Line("", "Aside two."));
        var hi = Line("", "Hi.");
        hi.Wire = aside[0].Id;
        Stack(d, entry, hi, Line("", "Back again."));
        var talk = new Talk(this, d);

        talk.Runner.Start();
        var ran = talk.Runner.Instance.ActionOf((DialogueAction) side[0]) as SpeakProbeAction;
        Check("an entry's wire is taken first, then the stack below it", ran?.Ticks == 1 && talk.Runner.Text == "Hi.");
        talk.Runner.Advance();
        Check("a line's wire is taken once it was said", talk.Runner.Text == "Aside one." && talk.Runner.Instance.Trail.SequenceEqual([(hi.Id, "wire")]));
        talk.Runner.Advance();
        talk.Runner.Advance();
        Check("when the detour runs out, the dialogue comes back below where it left", talk.Runner.Text == "Back again.");
        Check("then it is over", talk.Runner.Advance() && !talk.Runner.IsActive);

        // A wire to a reroute leads on to where the reroute points.
        var via = new MissReroute { TargetId = aside[0].Id };
        d.Reroutes.Add(via);
        hi.Wire = via.Id;
        talk.Runner.Rebuild();
        talk.Runner.Start();
        talk.Runner.Advance();
        Check("through reroutes too", talk.Runner.Text == "Aside one.");
        talk.Free();
    }

    void ABranchIsAnIfInTheStack() {
        var level = Entry("level", Variant.Type.Int, 4);
        var d = new Dialogue();
        d.Blackboard.Add(level);
        var high = Stack(d, Line("", "High."));
        var mid = Stack(d, Line("", "Mid."));
        var low = Stack(d, Line("", "Low."));
        var branch = new DialogueBranch();
        branch.Cases.Add(Case(d, high[0], level, 9));
        branch.Cases.Add(Case(d, mid[0], level, 5));
        var never = new DialogueCase { Wire = low[0].Id };
        branch.Cases.Add(never);
        Stack(d, Enter("If"), branch, Line("", "After."));
        var talk = new Talk(this, d);

        talk.Runner.Start();
        Check("a branch with no case that holds and nothing for otherwise just carries on below", talk.Runner.Text == "After.");
        Check("a case without checks is never taken", talk.Runner.Instance.Trail.Count == 0);

        talk.Runner.Blackboard.Set("level", 6);
        talk.Runner.Start();
        Check("the first case that holds is taken", talk.Runner.Text == "Mid." && talk.Runner.Instance.Trail.SequenceEqual([(branch.Id, $"case:{branch.Cases[1].Id}")]));
        Check("and below the branch it goes on", talk.Runner.Advance() && talk.Runner.Text == "After.");

        talk.Runner.Blackboard.Set("level", 10);
        talk.Runner.Start();
        Check("cases are asked in order", talk.Runner.Text == "High.");

        branch.ElseWire = low[0].Id;
        talk.Runner.Blackboard.Set("level", 1);
        talk.Runner.Start();
        Check("otherwise, the branch takes its other wire", talk.Runner.Text == "Low." && talk.Runner.Instance.Trail.SequenceEqual([(branch.Id, "else")]));
        talk.Free();
    }

    void AnEndEndsEverything() {
        var d = new Dialogue();
        var deep = Stack(d, Line("", "Deep."), new DialogueEnd());
        var mid = Line("", "Mid.");
        mid.Wire = deep[0].Id;
        var midStack = Stack(d, mid, Line("", "Never after mid."));
        var top = Line("", "Top.");
        top.Wire = midStack[0].Id;
        Stack(d, Enter("Start"), top, Line("", "Never after top."));
        var talk = new Talk(this, d);

        talk.Runner.Start();
        talk.Runner.Advance();
        talk.Runner.Advance();
        Check("two detours deep", talk.Runner.Text == "Deep.");
        Check("an end ends the whole dialogue, with nothing it would have come back to said",
            talk.Runner.Advance() && !talk.Runner.IsActive && !talk.Log.Any(l => l.StartsWith("Never")));
        talk.Free();
    }

    void CirclesThatNeverWaitEnd() {
        var d = new Dialogue();
        var silent = Line("", "");
        Stack(d, Enter("Spin"), silent);
        silent.Wire = silent.Id;
        var talk = new Talk(this, d);
        Check("steps that go round in a circle without waiting end the dialogue instead of hanging", talk.Runner.Start() && !talk.Runner.IsActive);
        talk.Free();

        var e = new Dialogue();
        var again = Line("", "Again.");
        Stack(e, Enter("Loop"), again);
        again.Wire = again.Id;
        talk = new Talk(this, e);
        talk.Runner.Start();
        for (var i = 0; i < 2000; i++) talk.Runner.Advance();
        Check("a circle that waits for the player can go on for ever", talk.Runner.IsActive && talk.Runner.Text == "Again.");
        talk.Free();
    }

    // ---- choices -----------------------------------------------------------------------------

    void ChoicesComeWithTheLineAbove() {
        var d = new Dialogue();
        var sword = Stack(d, Line("Smith", "A fine blade."));
        var choice = Choose(Option("A sword.", sword[0]), Option("Nothing."));
        Stack(d, Enter("Ask"), Line("Smith", "Welcome."), Line("Smith", "What do you need?"), choice, Line("Smith", "Come again."));
        var talk = new Talk(this, d);

        talk.Runner.Start();
        Check("no choice is offered with a line that has another line below it", talk.Runner.Waiting == DialogueWait.Advance && talk.Runner.Choices.Length == 0);
        talk.Runner.Advance();
        Check("a choice right below a line comes with it",
            talk.Runner.Text == "What do you need?" && talk.Runner.Waiting == DialogueWait.Choice && talk.Runner.Choices.SequenceEqual(["A sword.", "Nothing."]));
        Check("after that line, not before it",
            talk.Log.SequenceEqual(["started", "Smith: Welcome.", "Smith: What do you need?", "choices: A sword.|Nothing."]));
        Check("the player cannot just carry on past a choice", !talk.Runner.Advance());
        Check("nor pick what is not on offer", !talk.Runner.Choose(2) && !talk.Runner.Choose(-1));

        Check("picking an option takes its detour", talk.Runner.Choose(0) && talk.Runner.Text == "A fine blade." && talk.Runner.Choices.Length == 0);
        Check("which comes back below the choice", talk.Runner.Advance() && talk.Runner.Text == "Come again.");

        talk.Runner.Start();
        talk.Runner.Advance();
        Check("an option without a wire goes straight on below the choice", talk.Runner.Choose(1) && talk.Runner.Text == "Come again.");
        talk.Free();

        var lone = new Dialogue();
        var act = new SpeakProbeAction();
        Stack(lone, Enter("Menu"), Act(act), Choose(Option("Leave.")));
        talk = new Talk(this, lone);
        talk.Runner.Start();
        Check("a choice with no line above is offered by itself",
            talk.Runner.Waiting == DialogueWait.Choice && talk.Runner.Text == "" && talk.Log.SequenceEqual(["started", "choices: Leave."]));
        talk.Free();
    }

    void ChoicesAreOfferedWhileTheirChecksHold() {
        var level = Entry("level", Variant.Type.Int, 3);
        var d = new Dialogue();
        d.Blackboard.Add(level);
        var armour = Stack(d, Line("Smith", "Sturdy plate."));
        var dragon = Option("Dragon armour.", armour[0]);
        Needs(d, dragon.ConditionIds, level, 10);
        var plain = Option("Armour.", armour[0]);
        Needs(d, plain.ConditionIds, level, 2);
        Stack(d, Enter("Ask"), Line("Smith", "What do you need?"), Choose(dragon, plain), Line("Smith", "Bye."));
        var talk = new Talk(this, d);

        talk.Runner.Start();
        Check("only the options whose checks hold are offered", talk.Runner.Choices.SequenceEqual(["Armour."]));
        Check("and picked by their place among those offered", talk.Runner.Choose(0) && talk.Runner.Text == "Sturdy plate.");

        talk.Runner.Blackboard.Set("level", 0);
        talk.Runner.Start();
        Check("with nothing to offer, the line waits by itself and the dialogue then carries on below the choice",
            talk.Runner.Waiting == DialogueWait.Advance && talk.Runner.Advance() && talk.Runner.Text == "Bye.");
        talk.Free();
    }

    void ChecksCombine() {
        var level = Entry("level", Variant.Type.Int, 3);
        var d = new Dialogue();
        d.Blackboard.Add(level);
        var high = Check(d, level, 10);
        var some = Check(d, level, 1);
        var option = Option("Either will do.");
        option.ConditionIds.Add(high);
        option.ConditionIds.Add(some);
        Stack(d, Enter("Either"), Line("", "Pick."), Choose(option));
        var talk = new Talk(this, d);

        talk.Runner.Start();
        Check("several checks on one input all have to hold", talk.Runner.Choices.Length == 0);

        var any = new DialogueCombination { Mode = CombineMode.Any, InputIds = [high, some] };
        d.Checks.Add(any);
        option.ConditionIds.Clear();
        option.ConditionIds.Add(any.Id);
        talk.Runner.Rebuild();
        talk.Runner.Start();
        Check("a combination of one of them holds when one does", talk.Runner.Choices.SequenceEqual(["Either will do."]));

        any.Mode = CombineMode.All;
        talk.Runner.Start();
        Check("one of all of them when all do", talk.Runner.Choices.Length == 0);

        var none = new DialogueCombination { Mode = CombineMode.None, InputIds = [high] };
        d.Checks.Add(none);
        any.Mode = CombineMode.Any;
        any.InputIds.Clear();
        any.InputIds.Add(none.Id);
        talk.Runner.Rebuild();
        talk.Runner.Start();
        Check("combinations nest, and one of none holds when none does", talk.Runner.Choices.SequenceEqual(["Either will do."]));
        Check("a combination fed by itself is spotted before it is wired", d.WouldLoop(none, any.Id) && !d.WouldLoop(any, high));
        talk.Free();
    }

    void AChoiceCanRepeat() {
        var d = new Dialogue();
        var work = Stack(d, Line("Smith", "Ask the innkeeper."));
        var bye = Stack(d, Line("Smith", "See you."), new DialogueLeave());
        var kicked = Stack(d, Line("Smith", "Out!"), new DialogueEnd());
        var hub = Choose(Option("Work?", work[0]), Option("Bye.", bye[0]), Option("Insult.", kicked[0]));
        hub.Mode = ChoiceMode.Repeat;
        Stack(d, Enter("Inn"), Line("Smith", "Well?"), hub, Line("Smith", "*watches you go*"));
        var talk = new Talk(this, d);

        talk.Runner.Start();
        talk.Runner.Choose(0);
        Check("an option of a repeating choice takes its detour", talk.Runner.Text == "Ask the innkeeper.");
        Check("and then the choice is offered again, by itself",
            talk.Runner.Advance() && talk.Runner.Waiting == DialogueWait.Choice && talk.Runner.Text == "" && talk.Runner.Choices.Length == 3);
        talk.Runner.Choose(0);
        talk.Runner.Advance();
        Check("as often as it is picked", talk.Runner.Choices.SequenceEqual(["Work?", "Bye.", "Insult."]));

        talk.Runner.Choose(1);
        talk.Runner.Advance();
        Check("leaving the choice carries on below it", talk.Runner.Text == "*watches you go*");
        Check("and when that runs out, the dialogue is over", talk.Runner.Advance() && !talk.Runner.IsActive);

        talk.Runner.Start();
        talk.Runner.Choose(2);
        Check("an end inside a repeating choice ends the dialogue", talk.Runner.Advance() && !talk.Runner.IsActive);

        Check("a repeating choice with a way out is fine", !d.IsTrapped(hub));
        hub.Options.RemoveAt(2);
        hub.Options.RemoveAt(1);
        Check("without one, it is reported", d.IsTrapped(hub) && d.Validate().Any(p => p.Contains("repeats")));
        talk.Free();
    }

    void AChoiceCanRepeatUntilAllArePicked() {
        var d = new Dialogue();
        var a = Stack(d, Line("", "About the forge."));
        var b = Stack(d, Line("", "About the town."));
        var questions = Choose(Option("The forge?", a[0]), Option("The town?", b[0]));
        questions.Mode = ChoiceMode.UntilAllPicked;
        Stack(d, Enter("Questions"), Line("", "Ask away."), questions, Line("", "That is all."));
        var talk = new Talk(this, d);

        talk.Runner.Start();
        talk.Runner.Choose(1);
        talk.Runner.Advance();
        Check("an option picked is not offered again", talk.Runner.Choices.SequenceEqual(["The forge?"]));
        talk.Runner.Choose(0);
        Check("once all are picked, the dialogue carries on below", talk.Runner.Advance() && talk.Runner.Text == "That is all.");
        Check("such a choice is never trapped", !d.IsTrapped(questions));

        talk.Runner.Start();
        Check("started anew, all are offered again", talk.Runner.Choices.Length == 2);
        talk.Free();
    }

    // ---- control -----------------------------------------------------------------------------

    void CancellingEndsTheDialogue() {
        var action = new SpeakProbeAction { RunningTicks = 5 };
        var d = new Dialogue();
        var steps = Stack(d, Enter("Busy"), Act(action), Line("", "Never shown."));
        var talk = new Talk(this, d);

        talk.Runner.Start();
        var running = talk.Runner.Instance.ActionOf((DialogueAction) steps[1]) as SpeakProbeAction;
        talk.Runner.Cancel();
        Check("cancelling ends the dialogue", !talk.Runner.IsActive && talk.Log.SequenceEqual(["started", "finished"]));
        Check("and interrupts the action it left running", running.Interrupts == 1 && running.AfterRuns == 0);

        talk.Runner.Cancel();
        Check("cancelling when nothing runs does nothing", talk.Log.Count == 2);
        talk.Free();
    }

    void StoppingTheRunnerPausesIt() {
        var action = new SpeakProbeAction { RunningTicks = 1 };
        var d = new Dialogue();
        var steps = Stack(d, Enter("Busy"), Act(action), Line("", "At last."));
        var talk = new Talk(this, d);

        talk.Runner.Start();
        var running = talk.Runner.Instance.ActionOf((DialogueAction) steps[1]) as SpeakProbeAction;
        talk.Runner.Stop();
        Check("stopping the runner interrupts the running action", running.Interrupts == 1);
        Check("but keeps the dialogue where it is", talk.Runner.IsActive && talk.Runner.Instance.Current == steps[1]);
        talk.Runner.Tick(Step);
        Check("a stopped runner does not carry on", running.BeforeRuns == 1 && talk.Runner.Text == "");

        talk.Runner.Enabled = true;
        talk.Runner.Tick(Step);
        talk.Runner.Tick(Step);
        Check("switched back on, it starts that action over and gets to the text", running.BeforeRuns == 2 && talk.Runner.Text == "At last.");
        talk.Free();
    }

    void AnActionCanCancelTheDialogue() {
        var quit = new SpeakProbeAction { CancelOnFirstTick = true, RunningTicks = 3 };
        var after = new SpeakProbeAction();
        var d = new Dialogue();
        var steps = Stack(d, Enter("Quit"), Act(quit), Act(after), Line("", "Never shown."));
        var talk = new Talk(this, d);

        talk.Runner.Start();
        var quitting = talk.Runner.Instance.ActionOf((DialogueAction) steps[1]) as SpeakProbeAction;
        Check("an action can cancel the dialogue it is part of", !talk.Runner.IsActive && talk.Log.SequenceEqual(["started", "finished"]));
        Check("which closes that action exactly once", quitting.Interrupts == 1 && quitting.AfterRuns == 0);
        Check("and runs nothing that came after it", (talk.Runner.Instance.ActionOf((DialogueAction) steps[2]) as SpeakProbeAction)?.Ticks == 0);
        talk.Free();
    }

    void StartingAnotherDialogueReplacesTheOneRunning() {
        var coins = Entry("coins", Variant.Type.Int, 12);
        var first = Say("One", "First.");
        var second = new Dialogue();
        second.Blackboard.Add(coins);
        Stack(second, Enter("Count"), Line("", "{coins} coins."));
        Stack(second, Enter("Aside"), Line("", "Psst."));
        var talk = new Talk(this, first);

        talk.Runner.Start();
        Check("a runner can be handed another dialogue to play", talk.Runner.StartDialogue(second) && talk.Runner.Dialogue == second);
        Check("which ends the one that was running", talk.Log.SequenceEqual(["started", "First.", "finished", "started", "12 coins."]));

        talk.Runner.Start();
        Check("starting again while a dialogue runs begins it anew", talk.Log.Skip(5).SequenceEqual(["finished", "started", "12 coins."]));

        Check("a dialogue can be started at an entry, by its name", talk.Runner.StartAt("Aside") && talk.Runner.Text == "Psst.");
        Check("but not at one it does not have", !talk.Runner.StartAt("Nowhere") && talk.Runner.Text == "Psst.");
        talk.Free();
    }

    // ---- showing -----------------------------------------------------------------------------

    void EveryRunnerIsHeardInOnePlace() {
        var events = DialogueEvents.Of(this);
        var log = new List<string>();
        void Started(DialogueRunner runner) => log.Add($"started {runner.GetParent().Name}");
        void Said(DialogueRunner runner, string speaker, string text) => log.Add($"{runner.GetParent().Name}: {text}");
        void Finished(DialogueRunner runner) => log.Add($"finished {runner.GetParent().Name}");
        void Any(bool active) => log.Add(active ? "busy" : "free");
        events.DialogueStarted += Started;
        events.LineShown += Said;
        events.DialogueFinished += Finished;
        events.AnyActiveChanged += Any;

        var smith = new Talk(this, Say("Forge", "Hot in here.", "Smith")) { Actor = { Name = "Smith" } };
        var guard = new Talk(this, Say("Gate", "Halt.", "Guard")) { Actor = { Name = "Guard" } };
        smith.Runner.Start();
        guard.Runner.Start();
        Check("every runner tells the hub, which tells when the first dialogue started",
            log.SequenceEqual(["started Smith", "busy", "Smith: Hot in here.", "started Guard", "Guard: Halt."]));
        Check("and knows which run, the latest last", events.ActiveRunners.SequenceEqual([smith.Runner, guard.Runner]) && events.IsAnyActive);

        log.Clear();
        smith.Runner.Advance();
        Check("one ending while another runs leaves the hub busy", log.SequenceEqual(["finished Smith"]) && events.IsAnyActive);
        guard.Free();
        Check("a runner that leaves with its dialogue under way counts as finished", log.SequenceEqual(["finished Smith", "finished Guard", "free"]) && !events.IsAnyActive);

        events.DialogueStarted -= Started;
        events.LineShown -= Said;
        events.DialogueFinished -= Finished;
        events.AnyActiveChanged -= Any;
        smith.Free();
    }

    void TheHudHidesDuringADialogue() {
        var hud = new Control();
        var health = new Control();
        var compass = new Control { Visible = false };
        health.AddChild(new HideDuringDialogue());
        compass.AddChild(new HideDuringDialogue());
        hud.AddChild(health);
        hud.AddChild(compass);
        AddChild(hud);

        var talk = new Talk(this, Say("Gate", "Halt.", "Guard"));
        talk.Runner.Start();
        Check("what is to hide during a dialogue hides", !health.Visible && !compass.Visible);
        talk.Runner.Advance();
        Check("and comes back after it, unless it was hidden before", health.Visible && !compass.Visible);

        talk.Free();
        hud.Free();
    }

    void OneBoxShowsEveryRunner() {
        var box = GD.Load<PackedScene>("res://addons/misspeak/ui/dialogue_box.tscn").Instantiate<DialogueBox>();
        // A part of one's own, anywhere below the box: found by its interface.
        var portrait = new PortraitProbe();
        box.GetNode("Panel").AddChild(portrait);
        AddChild(box);
        var text = box.GetNode<DialogueTextLabel>("Panel/Margin/Rows/Text");
        var speaker = box.GetNode<DialogueSpeakerLabel>("Panel/Margin/Rows/Speaker");
        var choices = box.GetNode<DialogueChoiceList>("Panel/Margin/Rows/Choices");
        Check("the box is a scene of parts, and hidden while nothing is said", !box.Visible && text != null && speaker != null && choices != null);

        // Runners that come after the box find it all the same.
        var ask = new Dialogue();
        Stack(ask, Enter("Ask"), Line("Smith", "Need anything?"), Choose(Option("A sword."), Option("Nothing.")));
        var smith = new Talk(this, ask);
        smith.Runner.Start();
        Check("a runner that came later is shown", box.Visible && box.Showing == smith.Runner && speaker.Text == "Smith" && text.Text == "Need anything?");
        Check("a speaker part gets the speaker's resource along with the name", portrait.Speaker == Who("Smith") && portrait.SpeakerName == "Smith");
        Check("its choices wait for the line to be written out", choices.GetChildCount() == 0 || !box.Writing);
        // Written out by itself, as frames go by — not cut short by a press.
        text._Process(10);
        Check("and then come, one button each", !box.Writing && choices.GetChildCount() == 2 && (choices.GetChild(0) as Button)?.Text == "A sword.");

        var gate = new Dialogue();
        Stack(gate, Enter("Gate"), Line("Guard", "Halt."), Line("Guard", "Who goes there?"));
        var guard = new Talk(this, gate);
        guard.Runner.Start();
        Check("a dialogue started meanwhile takes the box over", box.Showing == guard.Runner && speaker.Text == "Guard" && text.Text == "Halt." && choices.GetChildCount() == 0);
        Check("carrying on goes to that one", (box.Writing ? box.Proceed() : true) && box.Proceed() && text.Text == "Who goes there?" && smith.Runner.IsActive);
        while (box.Writing) box.Proceed();
        box.Proceed();
        Check("when it ends, the box goes back to the one before, as it stood",
            box.Showing == smith.Runner && text.Text == "Need anything?" && speaker.Text == "Smith" && box.Visible);
        while (box.Writing) box.Proceed();
        (choices.GetChild(0) as Button)?.EmitSignal(BaseButton.SignalName.Pressed);
        Check("a button picks its choice", !smith.Runner.IsActive && !box.Visible && box.Showing == null);

        smith.Free();
        guard.Free();
        box.Free();
    }

    // ---- translation -------------------------------------------------------------------------

    void TextsAreTranslated() {
        var gold = Entry("gold", Variant.Type.Int, 3);
        var d = new Dialogue();
        d.Blackboard.Add(gold);
        Stack(d, Enter("Shop"), Line("Smith", "That makes {gold} coins."), Line("Guard", "Yes."), Line("Smith", "Yes."), Choose(Option("Pay.")));

        var texts = d.TranslatableTexts().ToList();
        Check("a dialogue lists its texts for translation: speakers, lines and options, each once",
            texts.SequenceEqual([("Smith", ""), ("That makes {gold} coins.", ""), ("Guard", ""), ("Yes.", ""), ("Pay.", "")]));
        Check("the speakers it uses are the resources its lines point at, each once", d.SpeakersUsed().SequenceEqual([Who("Smith"), Who("Guard")]));

        d.SpeakerAsTranslationContext = true;
        texts = [.. d.TranslatableTexts()];
        Check("with the speaker as context where the dialogue asks for it",
            texts.Contains(("Yes.", "Guard")) && texts.Contains(("Yes.", "Smith")) && texts.Contains(("Smith", "")) && texts.Contains(("Pay.", "")));

        var german = new Translation { Locale = "de" };
        german.AddMessage("Smith", "Schmied");
        german.AddMessage("That makes {gold} coins.", "Das macht {gold} Münzen.", "Smith");
        german.AddMessage("Yes.", "Jawohl.", "Guard");
        german.AddMessage("Yes.", "Ja.", "Smith");
        german.AddMessage("Pay.", "Bezahlen.");
        // The machine the test runs on may well be set to German itself.
        var before = TranslationServer.GetLocale();
        TranslationServer.SetLocale("en");
        TranslationServer.AddTranslation(german);

        var talk = new Talk(this, d);
        talk.Runner.Start();
        Check("without a translation for the language, a text is shown as written", talk.Runner.Text == "That makes 3 coins." && talk.Runner.Speaker == "Smith");
        TranslationServer.SetLocale("de");
        Check("a change of language says the line on show again, in the new one",
            talk.Log.Last() == "Schmied: Das macht 3 Münzen." && talk.Runner.Text == "Das macht 3 Münzen." && talk.Runner.Speaker == "Schmied");
        talk.Runner.Advance();
        Check("the same words are translated by who says them", talk.Runner.Text == "Jawohl.");
        talk.Runner.Advance();
        Check("each in their own way, options included", talk.Runner.Text == "Ja." && talk.Runner.Choices.SequenceEqual(["Bezahlen."]));

        TranslationServer.SetLocale("en");
        Check("and back", talk.Runner.Text == "Yes." && talk.Runner.Choices.SequenceEqual(["Pay."]) && talk.Log.Last() == "choices: Pay.");
        TranslationServer.RemoveTranslation(german);
        TranslationServer.SetLocale(before);
        talk.Free();
    }

    // ---- from behavior trees and state machines ----------------------------------------------

    void AnActionStartsADialogueAndWaitsForIt() {
        var d = new Dialogue();
        Stack(d, Enter("Hello"), Line("", "Hello."));
        Stack(d, Enter("Aside"), Line("", "Psst."));
        var talk = new Talk(this, null);
        var ctx = new MissContext { Actor = talk.Actor, Blackboard = new Blackboard(), Delta = Step };

        var start = (StartDialogueAction) new StartDialogueAction { Dialogue = d }.CloneRuntime();
        start.Begin(ctx);
        Check("the action starts its dialogue on the actor's runner", start.Execute(ctx) == MissStatus.Running && talk.Runner.Text == "Hello.");
        Check("and keeps running while it lasts", start.Execute(ctx) == MissStatus.Running);
        talk.Runner.Advance();
        Check("until it is over", start.Execute(ctx) == MissStatus.Success);
        start.AfterRun(ctx);

        start.Begin(ctx);
        start.Execute(ctx);
        start.Interrupt(ctx);
        Check("interrupted, it cancels the dialogue it started", !talk.Runner.IsActive);

        var fire = (StartDialogueAction) new StartDialogueAction { Dialogue = d, WaitUntilFinished = false }.CloneRuntime();
        fire.Begin(ctx);
        Check("it can also just start it and be done", fire.Execute(ctx) == MissStatus.Success && talk.Runner.IsActive);
        talk.Runner.Cancel();

        var own = (StartDialogueAction) new StartDialogueAction { Entry = "Aside" }.CloneRuntime();
        own.Begin(ctx);
        Check("without a dialogue of its own it plays the runner's, at the entry it names", own.Execute(ctx) == MissStatus.Running && talk.Runner.Text == "Psst.");
        talk.Runner.Cancel();

        var byPath = (StartDialogueAction) new StartDialogueAction { Dialogue = d, Runner = new NodePath("Nowhere") }.CloneRuntime();
        byPath.Begin(ctx);
        Check("a path to no runner makes it fail", byPath.Execute(ctx) == MissStatus.Failure && !talk.Runner.IsActive);

        // An actor without a runner of its own falls back on any runner in the scene.
        var bystander = new Node { Name = "Bystander" };
        AddChild(bystander);
        var elsewhere = (StartDialogueAction) new StartDialogueAction { Dialogue = d }.CloneRuntime();
        var other = ctx with { Actor = bystander };
        elsewhere.Begin(other);
        Check("an actor without a runner of its own uses one from the scene", elsewhere.Execute(other) == MissStatus.Running && talk.Runner.IsActive);

        bystander.Free();
        talk.Free();
    }

    void AConditionTellsWhetherADialogueIsRunning() {
        var talk = new Talk(this, Say("Hello", "Hello."));
        var ctx = new MissContext { Actor = talk.Actor, Blackboard = new Blackboard(), Delta = Step };
        var active = (DialogueActiveCondition) new DialogueActiveCondition().CloneRuntime();
        var over = (DialogueActiveCondition) new DialogueActiveCondition { Negate = true }.CloneRuntime();

        Check("the condition fails while nothing is said", Holds(active, ctx) == false && Holds(over, ctx));
        talk.Runner.Start();
        Check("and holds while a dialogue runs", Holds(active, ctx) && !Holds(over, ctx));
        talk.Free();
    }

    static bool Holds(MissNode condition, MissContext ctx) {
        condition.Begin(ctx);
        var status = condition.Execute(ctx);
        condition.AfterRun(ctx);
        return status == MissStatus.Success;
    }

    // ---- live debugging ----------------------------------------------------------------------

    /// <summary>
    /// The game half of the debug channel, with a recorder in place of the debugger: a runner sends
    /// where its dialogue is, to an editor that watches that dialogue, and only when it changed.
    /// </summary>
    void TheDebugStreamSendsWhereADialogueIs() {
        var sent = new List<(string Message, Godot.Collections.Array Data)>();
        ulong now = 1000;
        var stream = MisspeakDebug.NewStream((message, data) => sent.Add((message, data)), () => now);

        const string path = "user://misspeak_debug_dialogue.tres";
        var d = new Dialogue();
        var answer = Stack(d, Line("", "Good."));
        var option = Option("Go on.", answer[0]);
        var first = Line("", "First.");
        var busy = new SpeakProbeAction { RunningTicks = 1 };
        var steps = Stack(d, Enter("Ask"), first, Act(busy), Line("", "Second."), Choose(option));
        d.TakeOverPath(path);
        var talk = new Talk(this, d);
        var id = (long) talk.Runner.GetInstanceId();

        stream.Register(talk.Runner);
        Check("a runner announces itself with its dialogue and its actor",
            sent.Count == 1 && sent[0].Message == "register" && sent[0].Data[0].AsInt64() == id
            && sent[0].Data[1].AsString() == path && sent[0].Data[2].AsString() == "Speaker");

        talk.Runner.Start();
        talk.Runner.Tick(Step);
        stream.SendState(talk.Runner);
        Check("nothing is streamed while the editor watches no dialogue", sent.Count == 1);

        stream.OnEditorMessage("watch_path", [path]);
        var state = sent.LastOrDefault(m => m.Message == "state").Data;
        Check("watching a dialogue brings where its runner is, right away: the step and the line on show",
            state != null && state[0].AsInt64() == id && state[1].AsString() == first.Id && state[2].AsString() == first.Id
            && state[3].AsInt32() == (int) DialogueWait.Advance);

        var before = sent.Count;
        now += 100;
        talk.Runner.Tick(Step);
        stream.SendState(talk.Runner);
        Check("an unchanged picture is not sent again", sent.Count == before);

        now += 100;
        talk.Runner.Advance();
        stream.SendState(talk.Runner);
        Check("an action still running is the step the dialogue is at, with no line on show",
            sent.Count == before + 1 && sent[^1].Data[1].AsString() == steps[2].Id && sent[^1].Data[2].AsString() == "" && sent[^1].Data[3].AsInt32() == (int) DialogueWait.Actions);

        now += 100;
        talk.Runner.Tick(Step);
        talk.Runner.Choose(0);
        stream.SendState(talk.Runner);
        Check("a wire taken is sent as the step it left and its port",
            sent[^1].Data[1].AsString() == answer[0].Id && sent[^1].Data[5].AsStringArray().SequenceEqual([$"{steps[4].Id}|option:{option.Id}"]));

        now += 100;
        talk.Runner.Advance();
        stream.SendState(talk.Runner);
        Check("the end of the talk is sent as being at no step", sent[^1].Message == "state" && sent[^1].Data[1].AsString() == "");

        stream.Unregister(talk.Runner);
        Check("a runner that goes says so", sent[^1].Message == "unregister" && sent[^1].Data[0].AsInt64() == id);
        talk.Free();
    }

    // ---- instance isolation, serialisation, older files --------------------------------------

    void TwoRunnersOfOneDialogueAreIndependent() {
        var d = new Dialogue();
        var hub = Choose(Option("A."), Option("B."));
        hub.Mode = ChoiceMode.UntilAllPicked;
        Stack(d, Enter("Count"), Line("", "One."), Line("", "Two."), hub);
        var a = new Talk(this, d);
        var b = new Talk(this, d);

        a.Runner.Start();
        b.Runner.Start();
        a.Runner.Advance();
        Check("two runners of one dialogue each keep their own place", a.Runner.Text == "Two." && b.Runner.Text == "One.");
        a.Runner.Choose(0);
        b.Runner.Advance();
        Check("and their own picks", a.Runner.Choices.SequenceEqual(["B."]) && b.Runner.Choices.SequenceEqual(["A.", "B."]));
        a.Free();
        b.Free();
    }

    /// <summary>What a portrait would do with the speaker: here, only remember them.</summary>
    sealed partial class PortraitProbe : Control, IDialogueSpeakerView {
        public DialogueSpeaker Speaker;
        public string SpeakerName = "";

        public void ShowSpeaker(DialogueSpeaker speaker, string name) {
            Speaker = speaker;
            SpeakerName = name;
        }
    }

    void ADialogueSurvivesSavingAndLoading() {
        var count = Entry("count", Variant.Type.Int, 0);
        var action = new SpeakProbeAction { RunningTicks = 1 };
        Bind(action.Counter, count);
        var d = new Dialogue();
        d.Blackboard.Add(count);
        var answer = Stack(d, Line("Smith", "Good."));
        var question = Line("Smith", "Well?");
        Needs(d, question.ConditionIds, count, 0);
        var option = Option("Yes.", answer[0]);
        Needs(d, option.ConditionIds, count, 2);
        var any = new DialogueCombination { Mode = CombineMode.Any, InputIds = [option.ConditionIds[0]] };
        d.Checks.Add(any);
        var choice = Choose(option);
        choice.Mode = ChoiceMode.UntilAllPicked;
        var branch = new DialogueBranch { ElseWire = answer[0].Id };
        branch.Cases.Add(new DialogueCase { ConditionIds = [any.Id], Wire = answer[0].Id });
        var steps = Stack(d, Enter("Ask"), Act(action), question, choice, branch, new DialogueLeave(), new DialogueEnd());
        d.StartId = steps[0].Id;
        steps[0].GraphPosition = new Vector2(40, 80);

        const string path = "user://misspeak_dialogue.tres";
        Check("a dialogue saves", ResourceSaver.Save(d, path) == Error.Ok);
        var loaded = ResourceLoader.Load<Dialogue>(path, cacheMode: ResourceLoader.CacheMode.Ignore);
        Check("steps come back with their ids, kinds, stacks and places",
            loaded != null && loaded.Steps.Select(s => (s.Id, s.GetType(), s.Below)).SequenceEqual(d.Steps.Select(s => (s.Id, s.GetType(), s.Below)))
            && loaded.StartEntry?.Id == steps[0].Id && loaded.StartEntry.GraphPosition == new Vector2(40, 80));
        var line = loaded?.FindStep(question.Id) as DialogueLine;
        Check("a line comes back with its speaker, text and checks", line is { SpokenBy.Name: "Smith", Text: "Well?" } && line.ConditionIds.SequenceEqual(question.ConditionIds));
        Check("an action comes back with its link", loaded?.FindStep(steps[1].Id) is DialogueAction { Action: SpeakProbeAction { RunningTicks: 1 } node } && node.Counter.EntryId == count.Id);
        Check("a choice comes back with its mode and options",
            loaded?.FindStep(choice.Id) is DialogueChoice { Mode: ChoiceMode.UntilAllPicked } c && c.Options[0] is { Text: "Yes." } o && o.Id == option.Id && o.Wire == answer[0].Id);
        Check("a branch with its cases and other wire",
            loaded?.FindStep(branch.Id) is DialogueBranch b && b.ElseWire == answer[0].Id && b.Cases[0].ConditionIds.SequenceEqual([any.Id]));
        Check("checks come back with what they hold",
            loaded?.FindCheck(option.ConditionIds[0]) is DialogueCondition { Condition: SpeakProbeCondition { AtLeast: 2 } }
            && loaded.FindCheck(any.Id) is DialogueCombination { Mode: CombineMode.Any } comb && comb.InputIds.SequenceEqual(any.InputIds));

        var talk = new Talk(this, loaded);
        talk.Runner.Start();
        talk.Runner.Tick(Step);
        Check("a loaded dialogue plays", talk.Runner.Text == "Well?");
        talk.Free();
    }

    void AnOlderDialogueGetsSpeakerResources() {
        // As files were before speakers were resources: lines name them, the dialogue lists them.
        const string path = "user://misspeak_old_speakers.tres";
        const string old = """
            [gd_resource type="Resource" script_class="Dialogue" format=3]

            [ext_resource type="Script" path="res://addons/misspeak/runtime/Dialogue.cs" id="1"]
            [ext_resource type="Script" path="res://addons/misspeak/runtime/legacy/LegacyDialogueSection.cs" id="2"]
            [ext_resource type="Script" path="res://addons/misspeak/runtime/legacy/LegacyDialogueLine.cs" id="3"]
            [ext_resource type="Script" path="res://addons/misspeak/runtime/DialogueSpeaker.cs" id="4"]

            [sub_resource type="Resource" id="nurse"]
            script = ExtResource("4")
            Name = "Nurse"

            [sub_resource type="Resource" id="l1"]
            script = ExtResource("3")
            Speaker = "Nurse"
            Text = "Welcome."

            [sub_resource type="Resource" id="l2"]
            script = ExtResource("3")
            Speaker = "Nurse"
            Text = "Hold still."

            [sub_resource type="Resource" id="l3"]
            script = ExtResource("3")
            Speaker = "Patient"
            Text = "Ouch."

            [sub_resource type="Resource" id="s1"]
            script = ExtResource("2")
            Name = "Ward"
            Lines = Array[ExtResource("3")]([SubResource("l1"), SubResource("l2"), SubResource("l3")])

            [resource]
            script = ExtResource("1")
            Sections = Array[ExtResource("2")]([SubResource("s1")])
            Speakers = Array[ExtResource("4")]([SubResource("nurse")])
            """;
        using (var file = FileAccess.Open(path, FileAccess.ModeFlags.Write)) file.StoreString(old);

        var dialogue = ResourceLoader.Load<Dialogue>(path, "", ResourceLoader.CacheMode.Ignore);
        Check("an older dialogue is upgraded, once", dialogue.Upgrade() && !dialogue.Upgrade());
        var lines = dialogue.Lines.ToList();
        Check("its section became an entry above a stack of its lines",
            dialogue.StartEntry is { Name: "Ward" } entry && dialogue.FindStep(entry.Below) == lines[0]
            && lines[0].Below == lines[1].Id && lines[1].Below == lines[2].Id);
        Check("a line gets the speaker the dialogue listed under its name, shared by all their lines",
            lines[0].SpokenBy is { Name: "Nurse" } && ReferenceEquals(lines[0].SpokenBy, lines[1].SpokenBy));
        Check("and one it did not list gets a new speaker of that name", lines[2].SpokenBy is { Name: "Patient" } && dialogue.SpeakersUsed().Count == 2);

        ResourceSaver.Save(dialogue, path);
        var saved = FileAccess.GetFileAsString(path);
        var again = ResourceLoader.Load<Dialogue>(path, "", ResourceLoader.CacheMode.Ignore);
        Check("saved again, sections, names and the list are gone and the speakers stay",
            !saved.Contains("Speaker = \"") && !saved.Contains("Speakers =") && !saved.Contains("Sections =") && !again.Upgrade()
            && again.Lines.Select(l => l.SpokenBy?.Name).SequenceEqual(["Nurse", "Nurse", "Patient"]));

        using (var file = FileAccess.Open(path, FileAccess.ModeFlags.Write)) file.StoreString(old);
        var talk = new Talk(this, ResourceLoader.Load<Dialogue>(path, "", ResourceLoader.CacheMode.Ignore));
        Check("a runner plays an older dialogue as it is, upgraded on the way", talk.Runner.Start() && talk.Runner.Speaker == "Nurse" && talk.Runner.SpeakerInfo != null);
        talk.Free();
        DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(path));
    }

    /// <summary>Sections built as an older file had them, upgraded, and played as they used to play.</summary>
    void SectionsBecomeStacksThatRunAsBefore() {
        var level = Entry("level", Variant.Type.Int, 1);
        var d = new Dialogue();
        d.Blackboard.Add(level);

        var hub = OldSection("Hub", OldLine("Smith", "What now?"));
        var weigh = OldSection("Weigh");
        var lore = OldSection("Lore", OldLine("Smith", "An old forge."));
        var plain = OldSection("Plain", OldLine("Smith", "That is all."));
        var gated = OldLine("Smith", "Only for the strong.");
        gated.Conditions.Add(OldNeeds(level, 5));
        var counted = new SpeakProbeAction();
        gated.Actions.Add(counted);
        var strong = OldSection("Strong", gated, OldLine("Smith", "Anyway."));
        OldOption(hub, "Tell me more.", weigh);
        OldOption(hub, "Strength?", strong);
        OldOption(hub, "Enough.", plain);
        OldOption(weigh, "", lore, OldNeeds(level, 3));
        OldOption(weigh, "", plain);
        OldOption(lore, "Go back.", null).Back = true;
        foreach (var section in new[] { hub, weigh, lore, plain, strong }) d.Sections.Add(section);
        d.StartSectionId = hub.Id;

        Check("a dialogue of sections is upgraded to steps", d.Upgrade() && d.Sections.Count == 0 && d.Steps.Count > 0);
        Check("the upgraded dialogue has no problems", d.Validate().Length == 0);
        var talk = new Talk(this, d);

        talk.Runner.Start();
        Check("it starts where it did, with the choices on the last line",
            talk.Runner.Text == "What now?" && talk.Runner.Choices.SequenceEqual(["Tell me more.", "Strength?", "Enough."]));
        talk.Runner.Choose(0);
        Check("a section of ways on by themselves picks the first that holds, else the one without conditions", talk.Runner.Text == "That is all.");
        Check("and running out still ends it", talk.Runner.Advance() && !talk.Runner.IsActive);

        talk.Runner.Blackboard.Set("level", 3);
        talk.Runner.Start();
        talk.Runner.Choose(0);
        Check("with the conditions holding, the other way", talk.Runner.Text == "An old forge.");
        Check("leading back goes to where the choice was made, which starts over",
            talk.Runner.Choose(0) && talk.Runner.Text == "What now?" && talk.Runner.Choices.Length == 3);

        talk.Runner.Choose(1);
        Check("a line skipped by its conditions skips its actions too",
            talk.Runner.Text == "Anyway." && (talk.Runner.Instance.ActionOf(d.Steps.OfType<DialogueAction>().First()) as SpeakProbeAction)?.Ticks == 0);
        talk.Runner.Blackboard.Set("level", 5);
        talk.Runner.Start();
        talk.Runner.Choose(1);
        Check("and holding, both run", talk.Runner.Text == "Only for the strong."
                                       && (talk.Runner.Instance.ActionOf(d.Steps.OfType<DialogueAction>().First()) as SpeakProbeAction)?.Ticks == 1
                                       && talk.Runner.Advance() && talk.Runner.Text == "Anyway.");
        talk.Free();
    }

    void TheDemoDialogueStillPlays() {
        const string path = "res://misspeak demo/demo_dialogue.tres";
        if (!ResourceLoader.Exists(path)) return;
        var d = ResourceLoader.Load<Dialogue>(path, "", ResourceLoader.CacheMode.Ignore);
        d.Upgrade();
        Check("the demo dialogue upgrades without problems", d.Validate().Length == 0);
        var talk = new Talk(this, d);
        Check("and plays", talk.Runner.Start() && talk.Runner.Text != "");
        talk.Free();
    }

    void ProblemsAreReported() {
        Check("a dialogue without steps says so", new Dialogue().Validate().Any(p => p.Contains("no steps")));

        var d = new Dialogue();
        var choice = new DialogueChoice();
        var line = Line("", "Hm.");
        line.Wire = "gone";
        line.ConditionIds.Add("vanished");
        var branch = new DialogueBranch();
        branch.Cases.Add(new DialogueCase());
        Stack(d, Enter("Odd"), line, new DialogueAction(), choice, branch);
        d.StartId = "gone";
        var problems = d.Validate();

        Check("a missing start entry is reported", problems.Any(p => p.Contains("start entry")));
        Check("a wire to a step that is gone is reported", problems.Any(p => p.Contains("Hm.") && p.Contains("wire")));
        Check("so is a condition that is gone", problems.Any(p => p.Contains("Hm.") && p.Contains("condition")));
        Check("an action step without an action is reported", problems.Any(p => p.Contains("no action")));
        Check("a choice without options is reported", problems.Any(p => p.Contains("no options")));
        Check("a case without conditions is reported", problems.Any(p => p.Contains("never taken")));

        Check("a sound dialogue has no problems", Say("Fine", "Fine.").Validate().Length == 0);
    }

    // ---- helpers -----------------------------------------------------------------------------

    /// <summary>An actor with a runner of its own, driven by hand, and a record of what the runner announced.</summary>
    sealed class Talk {
        public readonly Node Actor = new() { Name = "Speaker" };
        public readonly DialogueRunner Runner;
        public readonly List<string> Log = [];

        public Talk(Node parent, Dialogue dialogue) {
            Runner = new DialogueRunner { Dialogue = dialogue, Thread = MissRunner.ProcessThread.Manual };
            Runner.DialogueStarted += () => Log.Add("started");
            Runner.LineShown += (speaker, text) => Log.Add(speaker == "" ? text : $"{speaker}: {text}");
            Runner.ChoicesOffered += choices => Log.Add($"choices: {string.Join("|", choices)}");
            Runner.DialogueFinished += () => Log.Add("finished");
            Actor.AddChild(Runner);
            parent.AddChild(Actor);
        }

        /// <summary>At once, not queued: a runner left in the tree would be found by the next test's actions.</summary>
        public void Free() => Actor.Free();
    }

    /// <summary>Adds the steps to the dialogue, each hanging under the one before. Returns them.</summary>
    static DialogueStep[] Stack(Dialogue dialogue, params DialogueStep[] steps) {
        for (var i = 0; i < steps.Length - 1; i++) steps[i].Below = steps[i + 1].Id;
        foreach (var step in steps) dialogue.Steps.Add(step);
        return steps;
    }

    /// <summary>A dialogue of one entry and one line.</summary>
    static Dialogue Say(string entry, string text, string speaker = "") {
        var dialogue = new Dialogue();
        Stack(dialogue, Enter(entry), Line(speaker, text));
        return dialogue;
    }

    static DialogueEntry Enter(string name) => new() { Name = name };

    static DialogueLine Line(string speaker, string text) => new() { SpokenBy = speaker == "" ? null : Who(speaker), Text = text };

    static DialogueAction Act(MissNode action) => new() { Action = action };

    static DialogueChoice Choose(params DialogueOption[] options) {
        var choice = new DialogueChoice();
        foreach (var option in options) choice.Options.Add(option);
        return choice;
    }

    static DialogueOption Option(string text, DialogueStep to = null) => new() { Text = text, Wire = to?.Id ?? "" };

    static DialogueCase Case(Dialogue dialogue, DialogueStep to, BlackboardEntry entry, int atLeast) {
        var @case = new DialogueCase { Wire = to.Id };
        Needs(dialogue, @case.ConditionIds, entry, atLeast);
        return @case;
    }

    /// <summary>A condition box that holds while the entry is at least <paramref name="atLeast"/>; returns its id.</summary>
    static string Check(Dialogue dialogue, BlackboardEntry entry, int atLeast) {
        var check = new DialogueCondition { Condition = OldNeeds(entry, atLeast) };
        dialogue.Checks.Add(check);
        return check.Id;
    }

    static void Needs(Dialogue dialogue, Godot.Collections.Array<string> into, BlackboardEntry entry, int atLeast) => into.Add(Check(dialogue, entry, atLeast));

    static SpeakProbeCondition OldNeeds(BlackboardEntry entry, int atLeast) {
        var condition = new SpeakProbeCondition { AtLeast = atLeast };
        Bind(condition.Value, entry);
        return condition;
    }

    static LegacyDialogueSection OldSection(string name, params LegacyDialogueLine[] lines) {
        var section = new LegacyDialogueSection { Name = name };
        foreach (var line in lines) section.Lines.Add(line);
        return section;
    }

    static LegacyDialogueLine OldLine(string speaker, string text) => new() { SpokenBy = Who(speaker), Text = text };

    static LegacyDialogueOption OldOption(LegacyDialogueSection from, string text, LegacyDialogueSection to, params MissNode[] conditions) {
        var option = new LegacyDialogueOption { Text = text, TargetSectionId = to?.Id ?? "" };
        foreach (var condition in conditions) option.Conditions.Add(condition);
        from.Options.Add(option);
        return option;
    }

    static BlackboardEntry Entry(string name, Variant.Type type, Variant value)
        => new() { Name = name, VariantType = type, Default = value };

    static void Bind(IBbParam param, BlackboardEntry entry) {
        param.EntryId = entry.Id;
        param.EntryName = entry.Name;
    }

    void Check(string what, bool condition) {
        _checks++;
        if (!condition) _failures.Add(what);
    }
}
