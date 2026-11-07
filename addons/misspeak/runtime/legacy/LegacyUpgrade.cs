using System.Collections.Generic;
using System.Linq;
using Godot;
using Misscore;

namespace Misspeak.Legacy;

/// <summary>
/// Turns a dialogue of sections into one of steps, so that it runs as before.
/// <para>
/// Each section becomes a stack, topped by a step that takes the section's id, so wires and
/// reroutes that led to the section lead to its stack. A line's actions become action steps above
/// it, its conditions checks on it; a line with both goes into a branch of its own, since a line
/// skipped used to skip its actions too. Options with text become a choice at the bottom, options
/// without a branch; with both, a branch first asks whether any choice would be offered.
/// </para>
/// <para>
/// Nothing a converted dialogue builds hangs below a choice or a branch at the bottom of a stack,
/// and lines get no wires — so no detour ever comes back to anything, and running out is the end,
/// as it was. An option that led back gets a wire to the section where the choice that led to it
/// was made, which starts over, as it did; where that is not clear, to the start.
/// </para>
/// </summary>
public static class LegacyUpgrade {
    const float Column = 320;
    const float Row = 60;

    /// <summary>Sections were small boxes; a stack of steps, with its conditions beside it, takes much more room.</summary>
    static readonly Vector2 Spread = new(2.6f, 2.2f);

    static Vector2 Place(LegacyDialogueSection section) => section.GraphPosition * Spread;

    /// <summary>Turns speakers that were names into speakers of their own. True when there was anything to turn.</summary>
    public static bool Speakers(Dialogue dialogue) {
        var byName = new Dictionary<string, DialogueSpeaker>();
        foreach (var speaker in dialogue.Speakers) {
            if (!string.IsNullOrEmpty(speaker?.Name)) byName.TryAdd(speaker.Name, speaker);
        }

        var changed = dialogue.Speakers.Count > 0;
        foreach (var line in dialogue.Sections.Where(s => s != null).SelectMany(s => s.Lines)) {
            var name = line?.TakeOldSpeakerName();
            if (string.IsNullOrEmpty(name)) continue;

            changed = true;
            if (line.SpokenBy != null) continue;
            if (!byName.TryGetValue(name, out var speaker)) byName[name] = speaker = new DialogueSpeaker { Name = name };
            line.SpokenBy = speaker;
        }
        dialogue.Speakers.Clear();
        return changed;
    }

    public static void Sections(Dialogue dialogue) {
        var sections = dialogue.Sections.Where(s => s != null).ToList();
        if (sections.Count == 0) return;

        var start = sections.FirstOrDefault(s => s.Id == dialogue.StartSectionId) ?? sections[0];
        var builder = new Builder(dialogue, sections, start);
        foreach (var section in sections) builder.Build(section);

        var entry = new DialogueEntry {
            Name = string.IsNullOrEmpty(start.Name) ? "Start" : start.Name,
            Below = start.Id,
            GraphPosition = Place(start) - new Vector2(0, 60),
        };
        dialogue.Steps.Add(entry);
        dialogue.StartId = entry.Id;
    }

    sealed class Builder(Dialogue dialogue, List<LegacyDialogueSection> sections, LegacyDialogueSection start) {
        Vector2 _side;
        float _checks;

        public void Build(LegacyDialogueSection section) {
            _side = Place(section) + new Vector2(Column, 0);
            _checks = Place(section).Y;

            var stack = new List<DialogueStep>();
            foreach (var line in section.Lines) {
                if (line != null) AddLine(stack, line, section);
            }
            AddOptions(stack, section);

            // A section with nothing in it ended the dialogue on entering it.
            if (stack.Count == 0) stack.Add(new DialogueEnd());

            stack[0].Id = section.Id;
            stack[0].GraphPosition = Place(section);
            Hang(stack);
        }

        void AddLine(List<DialogueStep> stack, LegacyDialogueLine old, LegacyDialogueSection section) {
            var checks = Checks(old.Conditions, old.Mode, section);
            var actions = old.Actions.Where(a => a != null).Select(a => (DialogueStep) new DialogueAction { Action = a }).ToList();
            var line = string.IsNullOrEmpty(old.Text) ? null : new DialogueLine { Id = old.Id, SpokenBy = old.SpokenBy, Text = old.Text };

            if (checks.Count > 0 && actions.Count > 0) {
                // Skipped, a line used to skip its actions too: both go into a case of their own.
                var inner = actions.Concat(line == null ? [] : [line]).ToList();
                Aside(inner);
                stack.Add(new DialogueBranch { Cases = [new DialogueCase { ConditionIds = [.. checks], Wire = inner[0].Id }] });
                return;
            }
            stack.AddRange(actions);
            if (line == null) return;
            foreach (var id in checks) line.ConditionIds.Add(id);
            stack.Add(line);
        }

        void AddOptions(List<DialogueStep> stack, LegacyDialogueSection section) {
            var options = section.Options.Where(o => o != null).ToList();
            var choices = options.Where(o => o.IsChoice).ToList();
            var autos = options.Where(o => !o.IsChoice).ToList();

            DialogueChoice choice = null;
            if (choices.Count > 0) {
                choice = new DialogueChoice();
                foreach (var old in choices) {
                    choice.Options.Add(new DialogueOption { Id = old.Id, Text = old.Text, ConditionIds = [.. Checks(old.Conditions, old.Mode, section)], Wire = WireOf(old, section) });
                }
            }

            // With a choice that is always offered, the ways on by themselves were never taken.
            if (choice != null && choice.Options.Any(o => o.ConditionIds.Count == 0)) autos.Clear();

            if (choice != null && autos.Count == 0) {
                stack.Add(choice);
                return;
            }
            if (choice == null) {
                AddAutos(stack, autos, section);
                return;
            }

            // Both: the choice when any of it would be offered, else the ways on by themselves.
            var any = new DialogueCombination { Mode = CombineMode.Any, GraphPosition = NextCheck(section) };
            foreach (var option in choice.Options) any.InputIds.Add(OneCheck(option.ConditionIds, section));
            dialogue.Checks.Add(any);
            Aside([choice]);

            var otherwise = new List<DialogueStep>();
            AddAutos(otherwise, autos, section);
            if (otherwise.Count > 0) Aside(otherwise);
            stack.Add(new DialogueBranch {
                Cases = [new DialogueCase { ConditionIds = [any.Id], Wire = choice.Id }],
                ElseWire = otherwise.Count > 0 ? otherwise[0].Id : "",
            });
        }

        /// <summary>The first way on whose conditions hold: as a branch, or as a wire from the last step when it needs no conditions.</summary>
        void AddAutos(List<DialogueStep> stack, List<LegacyDialogueOption> autos, LegacyDialogueSection section) {
            if (autos.Count == 0) return;

            var branch = new DialogueBranch();
            foreach (var old in autos) {
                var checks = Checks(old.Conditions, old.Mode, section);
                if (checks.Count == 0) {
                    branch.ElseWire = WireOf(old, section);
                    break;
                }
                branch.Cases.Add(new DialogueCase { Id = old.Id, ConditionIds = [.. checks], Wire = WireOf(old, section) });
            }

            if (branch.Cases.Count == 0 && stack.Count > 0 && stack[^1] is { HasWire: true, Wire: "" } last) {
                last.Wire = branch.ElseWire;
                return;
            }
            stack.Add(branch);
        }

        string WireOf(LegacyDialogueOption option, LegacyDialogueSection section) => option.Back ? BackTarget(section) : option.TargetSectionId;

        /// <summary>
        /// Where leading back from <paramref name="section"/> went: the section in which the choice
        /// that led here was made — looking back through sections passed by themselves. The start
        /// when that is not one section.
        /// </summary>
        string BackTarget(LegacyDialogueSection section) {
            var found = new HashSet<string>();
            var seen = new HashSet<string>();
            var todo = new Stack<string>([section.Id]);
            while (todo.Count > 0) {
                var id = todo.Pop();
                if (!seen.Add(id)) continue;
                foreach (var from in sections) {
                    foreach (var option in from.Options) {
                        if (option == null || option.Back || MissReroute.Resolve(dialogue.Reroutes, option.TargetSectionId) != id) continue;
                        if (option.IsChoice) found.Add(from.Id);
                        else todo.Push(from.Id);
                    }
                }
            }
            return found.Count == 1 ? found.First() : start.Id;
        }

        List<string> Checks(IEnumerable<MissNode> conditions, ListMode mode, LegacyDialogueSection section) {
            var ids = new List<string>();
            foreach (var node in conditions.Where(c => c != null)) {
                var check = new DialogueCondition { Condition = node, GraphPosition = NextCheck(section) };
                dialogue.Checks.Add(check);
                ids.Add(check.Id);
            }
            if (mode != ListMode.Selector || ids.Count < 2) return ids;

            var any = new DialogueCombination { Mode = CombineMode.Any, InputIds = [.. ids], GraphPosition = NextCheck(section) };
            dialogue.Checks.Add(any);
            return [any.Id];
        }

        /// <summary>One check that holds when all of <paramref name="ids"/> do — a combination when there is more than one.</summary>
        string OneCheck(IEnumerable<string> ids, LegacyDialogueSection section) {
            var list = ids.ToList();
            if (list.Count == 1) return list[0];
            var all = new DialogueCombination { Mode = CombineMode.All, InputIds = [.. list], GraphPosition = NextCheck(section) };
            dialogue.Checks.Add(all);
            return all.Id;
        }

        Vector2 NextCheck(LegacyDialogueSection section) {
            var at = new Vector2(Place(section).X - Column, _checks);
            _checks += 56;
            return at;
        }

        /// <summary>A stack of its own beside the section's, reached by a wire.</summary>
        void Aside(List<DialogueStep> stack) {
            stack[0].GraphPosition = _side;
            _side += new Vector2(0, Row * stack.Count + 20);
            Hang(stack);
        }

        void Hang(List<DialogueStep> stack) {
            for (var i = 0; i < stack.Count - 1; i++) stack[i].Below = stack[i + 1].Id;
            foreach (var step in stack) dialogue.Steps.Add(step);
        }
    }
}
