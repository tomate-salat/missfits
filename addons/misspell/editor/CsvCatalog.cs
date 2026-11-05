#if TOOLS
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Misspell.Editor;

/// <summary>
/// Reads a translation CSV, as Godot imports it, into a <see cref="CatalogSet"/> in memory — to
/// import its texts from. The first column holds the keys, which become the sources; every other
/// column is a language. A <c>?context</c> column gives the context; columns starting with
/// <c>_</c> are notes and left out, as Godot leaves them out. Delimiter and unescaping are taken
/// from the file's <c>.import</c>, where Godot keeps them.
/// </summary>
public static class CsvCatalog {
    public const string ContextColumn = "?context";

    public static CatalogSet Read(string path, List<string> problems = null) {
        problems ??= [];
        var (delimiter, unescapeKeys, unescapeTranslations) = ImportSettings(path);

        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (file == null) {
            problems.Add($"cannot read {path}: {FileAccess.GetOpenError()}");
            return null;
        }

        var header = file.GetCsvLine(delimiter);
        var context = -1;
        var languages = new List<(int Column, CatalogFile File)>();
        for (var i = 1; i < header.Length; i++) {
            var name = header[i].Trim();
            if (name == ContextColumn) context = i;
            else if (name.StartsWith('?')) problems.Add($"column {name} is not read");
            else if (name.Length > 0 && !name.StartsWith('_')) {
                var locale = PluralRules.Normalize(name);
                languages.Add((i, new CatalogFile { Path = $"{path}#{locale}", Catalog = PoCatalog.Create(locale) }));
            }
        }

        var template = new CatalogFile { Path = path, IsTemplate = true, Catalog = PoCatalog.Create(null) };
        var keys = new HashSet<string>();
        var line = 1;
        while (!file.EofReached()) {
            var cells = file.GetCsvLine(delimiter);
            line++;
            var id = cells.Length > 0 ? cells[0] : "";
            if (unescapeKeys) id = id.CUnescape();
            if (id.Length == 0) continue;
            var ctx = context >= 0 && context < cells.Length && cells[context].Length > 0 ? cells[context] : null;
            if (!keys.Add(PoEntry.KeyOf(ctx, id))) {
                problems.Add($"line {line}: {id} is there twice, the first is taken");
                continue;
            }

            template.Catalog.Entries.Add(new PoEntry { Context = ctx, Id = id });
            foreach (var (column, language) in languages) {
                var text = column < cells.Length ? cells[column] : "";
                if (unescapeTranslations) text = text.CUnescape();
                language.Catalog.Entries.Add(new PoEntry { Context = ctx, Id = id, Strings = [text] });
            }
        }

        return CatalogSet.FromFiles(path.GetBaseDir(), [template, .. languages.Select(l => l.File)]);
    }

    /// <summary>What Godot's import of the file uses; its defaults when it was never imported.</summary>
    static (string Delimiter, bool UnescapeKeys, bool UnescapeTranslations) ImportSettings(string path) {
        var config = new ConfigFile();
        if (config.Load($"{path}.import") != Error.Ok) return (",", false, true);
        var delimiter = config.GetValue("params", "delimiter", 0).AsInt32() switch {
            1 => ";",
            2 => "\t",
            _ => ",",
        };
        return (delimiter, config.GetValue("params", "unescape_keys", false).AsBool(), config.GetValue("params", "unescape_translations", true).AsBool());
    }

    /// <summary>Whether Godot imports the file as translations: its <c>.import</c> says so.</summary>
    public static bool IsTranslation(string path) {
        var config = new ConfigFile();
        return config.Load($"{path}.import") == Error.Ok && config.GetValue("remap", "importer", "").AsString() == "csv_translation";
    }

    /// <summary>The translation CSVs of the project, by path.</summary>
    public static List<string> FindAll(string root = "res://") {
        var found = new List<string>();
        Collect(root, found);
        found.Sort(StringComparer.OrdinalIgnoreCase);
        return found;
    }

    static void Collect(string folder, List<string> found) {
        using var dir = DirAccess.Open(folder);
        if (dir == null) return;
        foreach (var name in dir.GetFiles()) {
            var path = folder.PathJoin(name);
            if (name.GetExtension().Equals("csv", StringComparison.OrdinalIgnoreCase) && IsTranslation(path)) found.Add(path);
        }
        foreach (var sub in dir.GetDirectories()) {
            if (!sub.StartsWith('.')) Collect(folder.PathJoin(sub), found);
        }
    }

    /// <summary>The file Godot imports a column of a CSV as: <c>hud.csv</c>'s German is <c>hud.de.translation</c>.</summary>
    public static string TranslationPath(string csvPath, string locale) => $"{csvPath.GetBaseName()}.{locale}.translation";
}
#endif
