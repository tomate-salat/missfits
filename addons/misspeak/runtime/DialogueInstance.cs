using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Godot;
using Misscore;

namespace Misspeak;

/// <summary>What a running dialogue is waiting for.</summary>
public enum DialogueWait {
    /// <summary>Nothing: no dialogue is running.</summary>
    Nothing,

    /// <summary>An action that is still running.</summary>
    Actions,

    /// <summary>The player, to carry on after the line shown.</summary>
    Advance,

    /// <summary>The player, to pick one of the choices offered.</summary>
    Choice,
}

/// <summary>
/// One runner's private copy of a <see cref="Dialogue"/>: the cloned actions and conditions, and
/// where the dialogue is.
/// <para>
/// It goes from step to step. Below a step is where it carries on; a wire is a detour, so before
/// following one it notes what hangs below, and when a detour runs out it goes back to the latest
/// note. A choice that repeats is noted as itself, with what was picked. With no note left, the
/// dialogue is over.
/// </para>
/// </summary>
public sealed partial class DialogueInstance {
    /// <summary>The most steps worked through without waiting before the dialogue is taken to be going round in circles.</summary>
    public const int StepBudget = 512;

    /// <summary>Where to go back to: a step, or a choice that repeats, with the options already picked.</summary>
    sealed class Note {
        public DialogueStep Step;
        public bool Repeats;
        public readonly HashSet<string> Picked = [];
    }

    public Dialogue Definition { get; }

    /// <summary>A dialogue began.</summary>
    public event Action Started;

    /// <summary>A line with text is to be shown; <see cref="Speaker"/> and <see cref="Text"/> hold it.</summary>
    public event Action<DialogueLine> LineShown;

    /// <summary>The player has to pick; <see cref="Choices"/> holds the texts.</summary>
    public event Action<IReadOnlyList<string>> ChoicesOffered;

    /// <summary>The dialogue is over: it ran out, reached an end, or was cancelled.</summary>
    public event Action Finished;

    /// <summary>
    /// Applied to every speaker and text before the placeholders are filled in, with the text and
    /// its translation context — a runner hooks translation in here.
    /// </summary>
    public Func<string, string, string> Translate { get; set; } = (text, _) => text;

    public bool Active { get; private set; }

    /// <summary>The step the dialogue is at, as authored — or null while none is running.</summary>
    public DialogueStep Current { get; private set; }

    /// <summary>The line being shown, as authored — or null while none is.</summary>
    public DialogueLine CurrentLine => _shown;

    /// <summary>The choice on offer — or null while none is.</summary>
    public DialogueChoice CurrentChoice => _offeredBy;

    /// <summary>
    /// The wires taken since the player last did something, in order, each as the step it left and
    /// the port it left by (see <see cref="Dialogue.WiresOf"/>). For live debugging.
    /// </summary>
    public IReadOnlyList<(string Step, string Port)> Trail => _trail;

    readonly List<(string Step, string Port)> _trail = [];

    public DialogueWait Waiting { get; private set; }

    /// <summary>Name of the speaker of the line being shown, translated; or empty.</summary>
    public string Speaker { get; private set; } = "";

    /// <summary>The speaker of the line being shown, for all there is to know about them; or null.</summary>
    public DialogueSpeaker SpeakerInfo => _shown?.SpokenBy;

    /// <summary>Text of the line being shown, or empty.</summary>
    public string Text { get; private set; } = "";

    /// <summary>The texts of the choices being offered, in order; empty unless waiting for a choice.</summary>
    public IReadOnlyList<string> Choices { get; private set; } = [];

    /// <summary>This instance's copy of the action of <paramref name="step"/>, or null.</summary>
    public MissNode ActionOf(DialogueAction step) => step != null && _actions.TryGetValue(step.Id, out var action) ? action : null;

    /// <summary>Whether a check holds right now, for live debugging. Runs the conditions it takes.</summary>
    public bool Holds(string checkId, MissContext ctx) => Check(checkId, ctx, 0);

    readonly Dictionary<string, MissNode> _actions = [];
    readonly Dictionary<string, MissNode> _conditions = [];
    readonly List<Note> _notes = [];

    bool _actionRunning;
    DialogueLine _shown;
    DialogueChoice _offeredBy;
    Note _offeredNote;
    List<DialogueOption> _offered = [];

    /// <summary>Where to go once the line on show is carried on from.</summary>
    DialogueStep _afterLine;

    DialogueInstance(Dialogue definition) {
        Definition = definition;
        foreach (var step in definition.Steps) {
            if (step is DialogueAction { Action: { } action } && !_actions.ContainsKey(step.Id)) _actions[step.Id] = action.CloneRuntime();
        }
        foreach (var check in definition.Checks) {
            if (check is DialogueCondition { Condition: { } condition } && !_conditions.ContainsKey(check.Id)) _conditions[check.Id] = condition.CloneRuntime();
        }
    }

    public static DialogueInstance Create(Dialogue definition) {
        if (definition == null) return null;

        // A dialogue from an older file is brought up to date in memory; the editor saves it so.
        definition.Upgrade();
        return definition.StartEntry == null ? null : new DialogueInstance(definition);
    }

    /// <summary>
    /// Begins the dialogue at its start entry — or at the entry of that name — and works on it right
    /// away, so that the first line is there when this returns unless an action is still running. A
    /// dialogue already under way is cancelled first. False when there is no such entry.
    /// </summary>
    public bool Start(MissContext ctx, string entryName = null) {
        var entry = string.IsNullOrEmpty(entryName) ? Definition.StartEntry : Definition.FindEntryNamed(entryName);
        if (entry == null) return false;

        Cancel(ctx);
        Active = true;
        _trail.Clear();
        Current = entry;
        Waiting = DialogueWait.Actions;
        Started?.Invoke();
        if (Active && ReferenceEquals(Current, entry)) Work(ctx);
        return true;
    }

    /// <summary>One tick: carries on with an action that was left running.</summary>
    public void Tick(MissContext ctx) {
        if (Active && Waiting == DialogueWait.Actions) Work(ctx);
    }

    /// <summary>Goes on from <see cref="Current"/> until something waits for the player or a running action, or the dialogue ends.</summary>
    void Work(MissContext ctx) {
        for (var budget = StepBudget; budget > 0; budget--) {
            if (!Active) return;

            var step = Current;
            if (step == null) {
                if (!Back(ctx)) return;
                continue;
            }

            switch (step) {
                case DialogueEntry entry:
                    Current = Detour(entry, "wire", entry.Wire);
                    break;

                case DialogueAction action:
                    if (!Run(action, ctx)) return;
                    Current = Detour(action, "wire", action.Wire);
                    break;

                case DialogueBranch branch:
                    var taken = branch.Cases.FirstOrDefault(c => c != null && c.ConditionIds.Count > 0 && All(c.ConditionIds, ctx));
                    Current = taken != null ? Detour(branch, $"case:{taken.Id}", taken.Wire) : Detour(branch, "else", branch.ElseWire);
                    break;

                case DialogueLine line:
                    if (!All(line.ConditionIds, ctx)) {
                        Current = Below(line);
                        break;
                    }
                    if (string.IsNullOrEmpty(line.Text)) {
                        Current = Detour(line, "wire", line.Wire);
                        break;
                    }
                    Show(line, ctx);
                    return;

                case DialogueChoice choice:
                    if (Offer(choice, null, null, ctx)) return;
                    Current = Below(choice);
                    break;

                case DialogueEnd:
                    End();
                    return;

                case DialogueLeave:
                    Current = Leave();
                    break;

                default:
                    Current = Below(step);
                    break;
            }
        }

        GD.PushWarning($"misspeak: '{Definition.ResourcePath}' went through {StepBudget} steps without waiting for anything; it is taken to go round in circles and ends.");
        End();
    }

    DialogueStep Below(DialogueStep step) => step.TakesBelow ? Definition.FindStep(step.Below) : null;

    /// <summary>Notes what hangs below <paramref name="from"/>, and returns where the wire leads — null when it leads nowhere, which goes back.</summary>
    DialogueStep Detour(DialogueStep from, string port, string wire) {
        var target = Definition.Destination(wire);
        if (target == null) return Below(from);

        if (Below(from) is { } below) _notes.Add(new Note { Step = below });
        _trail.Add((from.Id, port));
        return target;
    }

    /// <summary>Goes back to the latest note. False when there is none, which ends the dialogue, or when a choice is offered again.</summary>
    bool Back(MissContext ctx) {
        if (_notes.Count == 0) {
            End();
            return false;
        }
        var note = _notes[^1];
        _notes.RemoveAt(_notes.Count - 1);
        if (!note.Repeats) {
            Current = note.Step;
            return true;
        }
        var choice = (DialogueChoice) note.Step;
        Current = choice;
        if (Offer(choice, note, null, ctx)) return false;
        Current = Below(choice);
        return true;
    }

    /// <summary>Drops notes up to and including the innermost choice that repeats, and returns what hangs below it.</summary>
    DialogueStep Leave() {
        while (_notes.Count > 0) {
            var note = _notes[^1];
            _notes.RemoveAt(_notes.Count - 1);
            if (note.Repeats) return Below(note.Step);
        }
        return null;
    }

    /// <summary>Runs an action as far as it goes. True once it is through.</summary>
    bool Run(DialogueAction step, MissContext ctx) {
        if (!_actions.TryGetValue(step.Id, out var action)) return true;

        var resumed = _actionRunning;
        if (!resumed) action.Begin(ctx);
        var status = action.Execute(ctx);

        // The action itself cancelled or restarted the dialogue. That interrupted it if it was being
        // resumed; one begun on this very tick is closed here.
        if (!Active || !ReferenceEquals(Current, step) || Waiting != DialogueWait.Actions) {
            if (!resumed) {
                if (status == MissStatus.Running) action.Interrupt(ctx);
                else action.AfterRun(ctx);
            }
            _actionRunning = false;
            return false;
        }
        if (status == MissStatus.Running) {
            _actionRunning = true;
            return false;
        }

        action.AfterRun(ctx);
        _actionRunning = false;
        return true;
    }

    /// <summary>
    /// Shows a line. When a choice hangs right below it and it takes no detour, the choice is offered
    /// along with it.
    /// </summary>
    void Show(DialogueLine line, MissContext ctx) {
        Hide();
        _shown = line;
        _afterLine = null;
        if (string.IsNullOrEmpty(line.Wire) && Below(line) is DialogueChoice choice && Offer(choice, null, line, ctx)) return;

        Waiting = DialogueWait.Advance;
        Fill(ctx);
        Announce(line);
    }

    /// <summary>
    /// Offers what of a choice holds — with <paramref name="line"/> on show, or by itself. False
    /// when there is nothing to offer.
    /// </summary>
    bool Offer(DialogueChoice choice, Note note, DialogueLine line, MissContext ctx) {
        var offered = choice.Options
            .Where(o => o != null && !(choice.Mode == ChoiceMode.UntilAllPicked && note != null && note.Picked.Contains(o.Id)) && All(o.ConditionIds, ctx))
            .ToList();
        if (offered.Count == 0) return false;

        if (line == null) Hide();
        _shown = line;
        _offeredBy = choice;
        _offeredNote = note;
        _offered = offered;
        Current = choice;
        Waiting = DialogueWait.Choice;
        Fill(ctx);
        Announce(line);
        return true;
    }

    void Hide() {
        _shown = null;
        _offeredBy = null;
        _offeredNote = null;
        _offered = [];
        Speaker = "";
        Text = "";
        Choices = [];
    }

    /// <summary>Puts what is on show into words: translated, and with the placeholders filled in.</summary>
    void Fill(MissContext ctx) {
        Speaker = Words(SpeakerInfo?.Name, "", ctx);
        Text = _shown == null ? "" : Words(_shown.Text, Definition.ContextOf(_shown), ctx);
        Choices = [.. _offered.Select(option => Words(option.Text, "", ctx))];
    }

    void Announce(DialogueLine line) {
        var waiting = Waiting;
        if (line != null) LineShown?.Invoke(line);
        if (Active && waiting == DialogueWait.Choice && Waiting == DialogueWait.Choice && ReferenceEquals(_shown, line)) ChoicesOffered?.Invoke(Choices);
    }

    /// <summary>
    /// Says what is on show once more, in words made afresh — after the language changed, say. Does
    /// nothing while nothing is on show.
    /// </summary>
    public void Reshow(MissContext ctx) {
        if (!Active || Waiting is not (DialogueWait.Advance or DialogueWait.Choice)) return;

        Fill(ctx);
        Announce(_shown);
    }

    /// <summary>Carries on after a line that offered no choice. False unless the dialogue is waiting for exactly that.</summary>
    public bool Advance(MissContext ctx) {
        if (!Active || Waiting != DialogueWait.Advance || _shown == null) return false;

        var line = _shown;
        _trail.Clear();
        Hide();
        Waiting = DialogueWait.Actions;
        Current = Detour(line, "wire", line.Wire);
        Work(ctx);
        return true;
    }

    /// <summary>Picks one of the <see cref="Choices"/>, by its place among them. False when there is no such choice to pick.</summary>
    public bool Choose(int index, MissContext ctx) {
        if (!Active || Waiting != DialogueWait.Choice || index < 0 || index >= _offered.Count) return false;

        var choice = _offeredBy;
        var picked = _offered[index];
        var note = _offeredNote ?? new Note { Step = choice, Repeats = true };
        _trail.Clear();
        Hide();
        Waiting = DialogueWait.Actions;

        // Once picked from, a choice that repeats is where the detour comes back to; one that does
        // not is passed, and the dialogue comes back below it.
        if (choice.Mode == ChoiceMode.Once) {
            if (Below(choice) is { } below) _notes.Add(new Note { Step = below });
        }
        else {
            note.Picked.Add(picked.Id);
            _notes.Add(note);
        }

        var target = Definition.Destination(picked.Wire);
        if (target != null) _trail.Add((choice.Id, $"option:{picked.Id}"));
        Current = target;
        Work(ctx);
        return true;
    }

    void End() {
        Active = false;
        Current = null;
        _notes.Clear();
        _trail.Clear();
        _actionRunning = false;
        Waiting = DialogueWait.Nothing;
        Hide();
        Finished?.Invoke();
    }

    bool All(IEnumerable<string> checkIds, MissContext ctx) {
        foreach (var id in checkIds) {
            if (!Check(id, ctx, 0)) return false;
        }
        return true;
    }

    /// <summary>Whether a check holds. One that is missing, or nested past all reason, does not.</summary>
    bool Check(string id, MissContext ctx, int depth) {
        if (depth > 32) return false;
        switch (Definition.FindCheck(id)) {
            case DialogueCondition:
                return _conditions.TryGetValue(id, out var condition) && Holds(condition, ctx);
            case DialogueCombination combination:
                var held = combination.InputIds.Select(input => Check(input, ctx, depth + 1));
                return combination.Mode switch {
                    CombineMode.All => held.All(h => h),
                    CombineMode.Any => held.Any(h => h),
                    _ => !held.Any(h => h),
                };
            default:
                return false;
        }
    }

    /// <summary>Checked afresh every time: a condition is never resumed, so one still running is dropped.</summary>
    static bool Holds(MissNode condition, MissContext ctx) {
        condition.Begin(ctx);
        var status = condition.Execute(ctx);
        if (status == MissStatus.Running) condition.Interrupt(ctx);
        else condition.AfterRun(ctx);
        return status == MissStatus.Success;
    }

    /// <summary>
    /// Abandons an action left running. The dialogue stays where it is: ticked again, it starts that
    /// action over.
    /// </summary>
    public void Interrupt(MissContext ctx) {
        if (!Active || !_actionRunning || Current is not DialogueAction step) return;

        _actionRunning = false;
        if (_actions.TryGetValue(step.Id, out var action)) action.Interrupt(ctx);
    }

    /// <summary>Ends the dialogue where it is, interrupting what it left running.</summary>
    public void Cancel(MissContext ctx) {
        if (!Active) return;

        Interrupt(ctx);
        End();
    }

    [GeneratedRegex(@"\{(\w+)\}")]
    private static partial Regex Placeholder();

    /// <summary>Translates a text and puts blackboard values in place of its <c>{entry}</c> placeholders.</summary>
    string Words(string text, string context, MissContext ctx) {
        if (string.IsNullOrEmpty(text)) return "";

        var translated = Translate?.Invoke(text, context ?? "") ?? text;
        var board = ctx.Blackboard;
        if (board == null || !translated.Contains('{')) return translated;

        // A name the blackboard does not know is left as written, braces and all.
        return Placeholder().Replace(translated, match => {
            var name = match.Groups[1].Value;
            return board.TryGetVariant(name, out var value) ? value.ToString() : match.Value;
        });
    }
}
