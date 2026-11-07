#if TOOLS
using System.Collections.Generic;
using System.Linq;
using Godot;
using Misscore;

namespace Misspeak.Editor;

/// <summary>How lines, actions, options and checks read in the graph.</summary>
public static class SpeakLabels {
    /// <summary>How much of a text a row shows before it is cut short.</summary>
    const int MaxLength = 60;

    public static string Short(string text, int max = MaxLength) {
        var flat = (text ?? "").ReplaceLineEndings(" ").Trim();
        return flat.Length <= max ? flat : flat[..(max - 1)].TrimEnd() + "…";
    }

    /// <summary>
    /// A text as the project's translations have it: in the locale the editor previews, else the
    /// project's test locale, else the editor's own, else the project's fallback. As written when
    /// none of them knows it.
    /// </summary>
    public static string Translated(string text, string context = "") {
        if (string.IsNullOrEmpty(text)) return text;

        // The editor loads the project's translations, but switches their domain off unless a
        // translation is previewed — so Translate hands back the text unchanged. The translations
        // are asked directly.
        string[] locales = [
            PreviewLocale(),
            ProjectSettings.GetSetting("internationalization/locale/test", "").AsString(),
            TranslationServer.GetLocale(),
            ProjectSettings.GetSetting("internationalization/locale/fallback", "en").AsString(),
        ];
        foreach (var locale in locales.Where(l => !string.IsNullOrEmpty(l))) {
            // All that fit the locale, as a project may keep its texts in several files.
            foreach (var translation in TranslationServer.FindTranslations(locale, false)) {
                var message = translation.GetMessage(text, context ?? "").ToString();
                if (!string.IsNullOrEmpty(message)) return message;
            }
        }
        return text;
    }

    /// <summary>
    /// The locale chosen under Preview Translation in the 2D or 3D viewport, or empty while none is.
    /// The editor switches the project's translation domain on for it and sets the locale as the
    /// domain's override; while the domain is off, the override says nothing.
    /// </summary>
    public static string PreviewLocale() {
        var main = TranslationServer.GetOrAddDomain("");
        return main.Enabled ? main.GetLocaleOverride() : "";
    }

    /// <summary>What a line says, translated as the editor previews it — or that it is silent.</summary>
    public static string Says(DialogueLine line, Dialogue dialogue = null) {
        if (line == null) return "";
        return string.IsNullOrEmpty(line.Text) ? "(silent)" : Short(Translated(line.Text, dialogue?.ContextOf(line) ?? ""));
    }

    /// <summary>Who says a line, translated; "nobody" when it has no speaker.</summary>
    public static string Speaker(DialogueLine line) {
        var name = line?.SpokenBy?.Name;
        return string.IsNullOrEmpty(name) ? "nobody" : Translated(name);
    }

    /// <summary>A node by its name, and what it is set to: "Give gold — 5".</summary>
    public static string Runs(MissNode node) {
        if (node == null) return "(none)";
        var summary = node.GetSummary();
        return string.IsNullOrEmpty(summary) ? node.GetLabel() : $"{node.GetLabel()} — {summary}";
    }

    public static string Option(DialogueOption option) {
        if (option == null) return "";
        return string.IsNullOrEmpty(option.Text) ? "(no text)" : $"“{Short(Translated(option.Text), 40)}”";
    }

    /// <summary>The checks of an input as one expression: "gold ≥ 5 and (has coupon or ruf ≥ 10)". Empty for none.</summary>
    public static string Checks(IEnumerable<string> ids, Dialogue dialogue) {
        var parts = ids.Select(id => Check(id, dialogue, 0)).ToList();
        return string.Join(" and ", parts);
    }

    /// <summary>One check as it reads where it is wired to: a condition by its name, a combination in brackets.</summary>
    public static string Check(string id, Dialogue dialogue, int depth = 0) {
        if (depth > 8) return "…";
        return dialogue?.FindCheck(id) switch {
            DialogueCondition condition => Short(Runs(condition.Condition), 40),
            DialogueCombination { InputIds.Count: 0 } => "(empty)",
            DialogueCombination combination => combination.Mode switch {
                CombineMode.None => $"not ({string.Join(" or ", combination.InputIds.Select(i => Check(i, dialogue, depth + 1)))})",
                CombineMode.Any => $"({string.Join(" or ", combination.InputIds.Select(i => Check(i, dialogue, depth + 1)))})",
                _ => $"({string.Join(" and ", combination.InputIds.Select(i => Check(i, dialogue, depth + 1)))})",
            },
            _ => "?",
        };
    }

    public static string Mode(ChoiceMode mode) => mode switch {
        ChoiceMode.Repeat => "⟳ repeat",
        ChoiceMode.UntilAllPicked => "⟳ until all picked",
        _ => "once",
    };

    public static string Mode(CombineMode mode) => mode switch {
        CombineMode.Any => "one of",
        CombineMode.None => "none of",
        _ => "all of",
    };

    /// <summary>What is wrong with an action or a condition, one problem per line.</summary>
    public static string Problem(MissNode node, Dialogue dialogue) {
        if (node == null) return "nothing set — pick the box and choose one in the Inspector";
        var problems = new List<string>(node.GetConfigurationWarnings());
        if (dialogue != null) problems.AddRange(dialogue.LinkProblems(node));
        return string.Join("\n", problems);
    }

    /// <summary>Why a wire is wrong: it leads to a step or reroute that is gone.</summary>
    public static string WireProblem(string wire, Dialogue dialogue)
        => string.IsNullOrEmpty(wire) || dialogue?.Destination(wire) != null ? "" : "leads to a step that no longer exists";

    public static string ChecksProblem(IEnumerable<string> ids, Dialogue dialogue)
        => ids.Any(id => dialogue?.FindCheck(id) == null) ? "names a condition that no longer exists" : "";
}
#endif
