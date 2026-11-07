# Misspeak

Resource-based dialogues for Godot 4 and C#. A dialogue is one `.tres`; what happens in it are the
same actions and conditions the other [Missfits](https://github.com/tomate-salat/missfits) addons
run, so a behavior tree or a state machine can start a dialogue, and a dialogue can do anything an
action can do.

> **State of things:** runtime, graph editor with live view, translation support and an example
> dialogue box are here.

Needs `addons/misscore`. Does not need, and does not know, any other Missfits addon.

## Enabling it

Enable **Misspeak** under *Project → Project Settings → Plugins*. That adds the *Misspeak* dock
with the graph editor and lets Godot's translation template read dialogues. The runtime works
without it.

## Quick start

1. In the FileSystem dock, *New Resource… → Dialogue*, and double-click it: it opens in the
   *Misspeak* dock.
2. Press **Space** on the graph (or *Add…*) and pick *Entry*: where the dialogue starts.
3. Drag from the entry's port onto empty canvas and pick *Line*. Type what is said; **Enter**
   starts the next line right below. Double-click the name in a line's header to say who speaks.
4. Add a *Choice* below the last line, type its options, and drag from each option's port to
   what it leads to.
5. Add a `DialogueRunner` to your scene, assign the dialogue and tick *Autostart*. Instance
   `addons/misspeak/ui/dialogue_box.tscn` once in the level: it shows every runner's dialogue.

## How a dialogue works

A `Dialogue` is made of **steps**, one box each, and **checks**, which decide what is said,
offered and taken.

- **Stacks.** Steps hang under each other; a stack runs top to bottom. A talk without branches
  is one stack and needs no wire at all.
- **Wires are detours.** A wire runs off to another step; once nothing follows there, the dialogue
  comes back and carries on below the step the wire left from. At every step: the step itself,
  then its wire, then what hangs below it.
- **The end.** The dialogue ends at an *End* step, or when there is nothing left to come back to.

| Step | What it does | Its wires |
|---|---|---|
| **Entry** | where the dialogue can be started, by name; one is marked ▶ as the start | a detour before the stack below |
| **Line** | speaker and text; shown, and the dialogue waits for the player | a detour after the line |
| **Action** | runs one `ActionNode` until it no longer returns Running; several are a stack | a detour after it |
| **Choice** | offers its options whose checks hold, and waits for a pick | each option's detour |
| **Branch** | takes the first case whose checks hold, else *otherwise*; then carries on below — an "if" in the stack | each case's detour, and *otherwise* |
| **End** | ends the whole dialogue at once | – |
| **Leave choice** | carries on below the innermost choice that repeats | – |

A line right above a choice is shown together with the choice. A choice with nothing to offer is
skipped. A choice has a **mode**:

- *once*: pick, take the detour, carry on below the choice.
- *repeat*: after the detour, the same choice again — a hub. The way out is an *End* or a
  *Leave choice*; the editor warns when a repeating choice has neither within reach.
- *until all picked*: like *repeat*, but options picked are not offered again; with none left,
  the dialogue carries on below.

**Checks** are boxes of their own, wired dashed into inputs on the left of what they decide on —
a line takes them at its one input, where the wires that lead to it arrive too. A dashed wire never
leads anywhere — it only hands a check over.

| Wired into … | means |
|---|---|
| an option | is it offered? |
| a line | is it said? A line skipped skips its detour too |
| a case of a branch | is that the way on? |

A **condition** holds when its `ConditionNode` returns Success. Several checks on one input all have
to hold. A **combination** joins checks as *all of* (a sequence), *one of* (a selector) or *none
of*; combinations nest, and one check can feed many inputs.

Texts may name blackboard entries in braces: `You have {gold} coins.`

## The editor

- **Adding.** Space on the graph, *Add…* in the toolbar, or a wire dropped on empty canvas opens
  a search of every kind of step, action and condition. A wire from a step offers steps, one from
  a check input offers checks — and what you pick is wired up.
- **Stacking.** Drop a box close below another and it snaps in there, taking its place in the
  stack. Drag a box out of a stack and it takes what hangs below it along; the stack above closes.
  An *End* or *Leave choice* takes nothing below it.
- **Typing.** Double-click a line's text, an option, an entry's name or a line's speaker — or F2 on
  what is picked. **Enter** keeps it (in a line, it also starts the next line below), Shift+Enter
  breaks the line, Escape drops it, clicking elsewhere keeps it. A speaker typed by name is the
  dialogue's speaker of that name, else the project's speaker file of that name, else a new
  speaker kept in the dialogue.
- **Wires.** Drag from a port to a step to wire it; drag a wire's end off to remove it. Drag a
  check's port onto an input to hand it over; right-click a dashed wire to delete it. *+ option*
  and *+ case* add rows; right-click a row to move or delete it.
- **Reroutes and ports** lead a wire around the boxes: double-click a wire, or right-click it. A
  port hides its wire and names its target; double-click it to go there.
- **Actions and conditions.** Pick the box: the Inspector shows its node's parameters, which link
  to the blackboard beside the graph. Double-click an action, or right-click a box, to change what
  it holds.
- **Ctrl+D** duplicates; wires and stacks among the copies stay among them. **Delete** deletes,
  closing the stack; with an option or a case picked, it deletes that row.
- **⚠** names what is wrong: a wire to a step that is gone, a case that is never taken, a
  repeating choice without a way out, a link to an entry that no longer exists.

- **Compact.** A line, an entry, an action, an end or a check is a single row; its kind shows as
  the stripe down its side (lines in purple with the speaker first, actions orange, checks amber).
  Only a choice and a branch have a header, with *+* to add an option or a case.

Every edit in the graph is one undo step. *Save* writes the dialogue; the dock title carries a `*`
while it has unsaved edits, and *Revert* goes back to the file.

**Dialogues from before steps** — made of sections of lines and options — are turned into steps
when they are loaded, and play as they did: each section a stack, its options a choice or a
branch, an option that led back a wire to where the choice was made. The editor marks such a
dialogue unsaved; saving it writes the new form.

## Live debugging

Open a dialogue, run the game, and the graph shows where the dialogue is: the step it is at gets
an amber outline and the others fade; an action that is still running is tinted. The wires taken
since the player last did something are green; while a choice waits, its options' wires are amber
with dots travelling along them. While a game runs, the wire behind a port is drawn as well.
Between talks the graph looks as it does while editing.

Only the dialogue open in the dock sends anything, and only when something changed. With nothing
open, the dock opens the dialogue the game is playing. When several runners play the same dialogue,
pick which one to watch from the toolbar dropdown.

## Translation

Speakers, lines and choices go through Godot's translation before the placeholders are filled in,
so the texts you write are the translation keys:

1. Add the dialogue's `.tres` under *Project Settings → Localization → Template Generation* and
   generate the template. The plugin puts the dialogue's texts into it.
2. Translate, and add the translations under *Localization → Translations* as usual.

Placeholders stay as they are in a translation: `Du hast {gold} Münzen.`

When the language changes mid-dialogue, the runner says what is on show again, in the new one.

`Dialogue.SpeakerAsTranslationContext` translates each line with its speaker as the context, so
the same words can be translated differently for different characters. That needs gettext (`.po`)
translations — a CSV translation carries no contexts — and is off by default.

## Showing it

A `DialogueRunner` node plays the dialogue and tells whoever shows it what to show. It draws
nothing itself.

**Everyone's dialogues in one place.** Every runner reports to `DialogueEvents`, which the plugin
adds as an autoload. Its signals carry the runner they are about: `DialogueStarted(runner)`,
`LineShown(runner, speaker, text)`, `ChoicesOffered(runner, choices)`, `DialogueFinished(runner)`.
`AnyActiveChanged(active)` and `IsAnyActive` count dialogues that run at once as one — what a HUD
wants to know.

```csharp
DialogueEvents.Of(this).AnyActiveChanged += active => Hud.Visible = !active;
```

Without code: put a **`HideDuringDialogue`** node under a HUD element. It hides the element while
any dialogue runs and puts it back as it was afterwards.

**The dialogue box:** instance `addons/misspeak/ui/dialogue_box.tscn` once in the level. It shows
the dialogue of every runner — runners spawned later included — along the bottom of the screen,
writes lines out letter by letter, offers choices as buttons, and carries on with `ui_accept` or a
click. A dialogue started while another is on show takes it over; when that one ends, the box goes
back to the other.

The box draws nothing itself: `DialogueBox` only decides what to show and when. The parts below it
in the scene show it, and are found by their interfaces — any Control can be one:

| Interface | Shows | In the scene |
|---|---|---|
| `IDialogueSpeakerView` | who speaks — the `DialogueSpeaker` and their translated name | `DialogueSpeakerLabel` |
| `IDialogueTextView` | the line, and whether it is still being written out | `DialogueTextLabel` (`CharactersPerSecond`) |
| `IDialogueChoiceView` | the choices, and which was picked | `DialogueChoiceList` (`ButtonScene` for your own button) |
| `IDialogueContinueHint` | that a press carries on | `DialogueContinueHint` |

To make it yours, create an inherited scene from `dialogue_box.tscn`: restyle it with a theme,
rearrange it, leave a part out, or replace one with a node of your own that implements the
interface. `ClickArea` is the Control a click carries on in.

**Entirely your own:** connect to `DialogueEvents` — or to one runner's signals of the same names,
which leave out the runner — and call the runner's `Advance()` and `Choose(index)`.

| Member | |
|---|---|
| `Start()` | plays the runner's dialogue from its start; one under way is cancelled first. Takes no arguments, so a signal can call it |
| `StartAt(entry)` | the same, from the entry of that name — bind the name when connecting a signal |
| `StartDialogue(dialogue, entry = "")` | plays the given dialogue, which becomes the runner's, from its start or from the named entry |
| `Advance()` | carries on after a line without choices |
| `Choose(index)` | picks one of the choices offered |
| `Cancel()` | ends the dialogue where it is |
| `IsActive`, `Waiting`, `Speaker`, `SpeakerInfo`, `Text`, `Choices` | where the dialogue is, for a box that polls instead; `SpeakerInfo` is the speaker's resource |
| `Autostart` | starts the runner's dialogue when the scene is ready |

`Stop()` and `Enabled`, which every Missfits runner has, pause the dialogue where it is.

Like the other runners, it has a blackboard filled from the dialogue's entries, and the Inspector
lets each runner override them. The blackboard lasts as long as the runner, so what one talk
changed is still so in the next.

## From a behavior tree or a state machine

Two nodes come with the addon and show up in the node pickers of Missbehave and Misstate under
*Dialogue*:

- **Start dialogue** (`StartDialogueAction`) plays a dialogue and, by default, keeps running until
  it is over — so a state lasts as long as the talk, and a sequence waits for it. Interrupted, it
  cancels the dialogue.
- **Dialogue active** (`DialogueActiveCondition`) holds while a dialogue is under way; negate it
  for "the talking is over".

Both look for the `DialogueRunner` among the actor's children first and fall back on the first one
in the scene, so one runner next to your dialogue box serves every NPC. Set their `Runner` path to
name a particular one.

## Building one in code

```csharp
var smith = GD.Load<DialogueSpeaker>("res://speakers/smith.tres");
var dialogue = new Dialogue();

// A stack: each step names the one that hangs below it.
var blade = new DialogueLine { SpokenBy = smith, Text = "A fine blade. {gold} coins." };
var choice = new DialogueChoice {
    Options = [new DialogueOption { Text = "A sword.", Wire = blade.Id }, new DialogueOption { Text = "Nothing." }],
};
var ask = new DialogueLine { SpokenBy = smith, Text = "What do you need?", Below = choice.Id };
var welcome = new DialogueLine { SpokenBy = smith, Text = "Welcome.", Below = ask.Id };
var entry = new DialogueEntry { Name = "Smith", Below = welcome.Id };

foreach (var step in new DialogueStep[] { entry, welcome, ask, choice, blade }) dialogue.Steps.Add(step);
runner.StartDialogue(dialogue);
```

Checks go into `Dialogue.Checks` and are named by id in `ConditionIds` of lines, options and cases.

## Tests

The tests are not part of the release zip; they come with the
[repository](https://github.com/tomate-salat/missfits). Both suites run headless and exit 0 when
everything passes.

```bash
godot --headless --path . res://addons/misspeak/tests/self_test.tscn
godot --headless --path . res://addons/misspeak/tests/editor_self_test.tscn
```
