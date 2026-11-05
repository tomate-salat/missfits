# Misspell

A spreadsheet for gettext translations inside the Godot editor: one row per text, one column per
language, edited in place. Plural forms are first-class: every form gets a row of its own, and an
empty one tells you which numbers it is for.

> **State of things:** reading and writing `.po`/`.pot` files, the table with plural rows, the
> details panel, languages and plural rules, updating from the template, and undo are here.

Needs `addons/misscore`. Does not need, and does not know, any other Missfits addon.

## Enabling it

Enable **Misspell** under *Project → Project Settings → Plugins*. That adds a **Misspell** screen
next to 2D, 3D and Script.

## Opening translations

- Pick a catalog from the list at the top left: Misspell finds every `.po`/`.pot` in the project.
- Or double-click a `.po` file in the FileSystem dock, right-click it and choose *Open in Misspell*,
  or use *Open…*.

Misspell opens the file **together with the files that belong to it** — same folder, same domain:

| Layout | Opened together |
|---|---|
| `messages.pot`, `de.po`, `pl.po` | all three (files named only by their language go with the folder's single template) |
| `dialogue.pot`, `dialogue.de.po`, `dialogue.pl.po` | all three |
| `dialogue.de.po` without a template | the `dialogue.*.po` files; the rows are what they contain |

The template (`.pot`) is the source of the rows; it is not a column. Godot's FileSystem dock does
not list `.pot` files, which is why the list at the top finds them for you.

## The table

| Column | |
|---|---|
| Context | `msgctxt` — tells the same words apart, e.g. *Close* in a menu and *Close* a door. First, as it is half of what identifies a text; shown only when the files have contexts (the *Context* button switches it — without it, a context shows after its text as `‹menu›`) |
| Source (*Key* in the tree) | `msgid`. A warning icon means a problem in some language; hover for which, and for where it is fuzzy. The rows below a plural message hold `msgid_plural` and `form 2`, `form 3` … |
| one per language | the translation, titled like `de · German  75%` — a tick once complete, a dot while unsaved |

Red cells are untranslated, amber ones fuzzy (a guess Godot does not use). Click a column title to
sort by it — again to sort the other way, a third time for the order of the file. Right-click a
language's title for its language and plural rule.

**Editing works like a spreadsheet:**

- Type on a selected cell to replace it; **Enter**, **F2** or a double-click to change it.
- While editing: **Enter** keeps the text and goes down, **Tab** / **Shift+Tab** go right / left,
  **Shift+Enter** breaks the line, **Escape** cancels. Clicking elsewhere keeps what you typed.
- **Delete** empties a cell, **Ctrl+C** / **Ctrl+X** / **Ctrl+V** copy, cut and paste one. On a key or folder, Ctrl+C copies its whole path, even where the tree shows only its name.
- **Ctrl+Z** / **Ctrl+Y** undo and redo, **Ctrl+F** searches, **Ctrl+S** saves.
- Writing a translation clears its *fuzzy* flag: you have looked at it.
- Line breaks show as `↵` in the table and are real line breaks in the file.
- Sources and contexts can be edited too; the change is made in every file of the set.

Right-click a cell for more: copy the source into the translation (marked fuzzy, as a start), toggle
fuzzy, clear, make a text plural or singular, delete it.

**Keys as paths — the tree.** When the sources are keys laid out like paths rather than English
sentences (`%welcome/option/enter`), the table shows them as a tree: one row per folder, which folds
and unfolds, with per language how many of the texts inside are translated (`2/3` — green when
all are, amber while some are, red while none is). A text shows only the last part of its key; hover for the whole key, and
edit the key cell to rename it — the field holds just that last part too, and the key stays in its folder. The tree is the view to start with; the
*Tree* button switches, and the view stays as picked when another catalog is opened. In each folder the folders come first, then the texts. Enter or a
double-click folds and unfolds a folder. A catalog opens with every folder folded; what you unfold
stays so (*Reload* keeps it too), and while a search or filter is on every folder is unfolded, so
nothing found hides. *Text* starts a new key in the folder at hand.

**New folders:** *Folder* in the toolbar, right-click → *New folder inside* / *New folder here*, or right-click below the rows for one at the top (a click there lets go of the selection, so *Folder* and *Text* then work at the top as well).
Its name opens for typing. A PO file only knows keys, so a folder without a text in it cannot be
saved: it is shown with a grey icon and lasts until a text is put in it — drag one in, or start a
*Text* there — or until the editor closes.

**Renaming a folder:** F2 on it, typing on its name, or right-click → *Rename folder*. The field
holds only the folder's name (`b` for `a/b`); a slash in what you type makes folders inside. To move
a folder elsewhere, drag it. Every key inside is renamed in every file, as one undo step; a rename
that would give a key one that is already there is refused.

**Deleting a folder:** Delete on it, or right-click → *Delete folder…*. After asking — with how
many texts go — every text in it and in the folders inside is removed from every file, as one undo
step. An empty folder goes without asking. When texts in it are still used in the project, the
question says where.

**Drag and drop** moves keys in the tree: drag a text or a whole folder onto a folder to move it
in, onto a text to put it beside that one, or below the rows to move it to the top level. Every key
is renamed in every file, translations and comments included — `%welcome/option/enter` dropped on
`%quest missing/` becomes `%quest missing/enter` — and the whole move is one undo step. A move that
would give a key one that is already there is refused.

Why keys: with the English text as the key, changing the English changes the key — every
translation of the old text no longer matches, and the game quietly shows the new English instead.
With keys, the English is a translation like any other (add an `en` language), and a missing one
shows the key, which is hard to miss.

The search looks into contexts, sources and every translation. The filter shows only what is
untranslated, fuzzy, has problems, or is plural.

## Plural forms

Languages count differently. English and German have two forms, Polish three (*1 moneta, 2 monety,
5 monet*), Arabic six, Japanese one. A `.po` file says how its language counts in its
`Plural-Forms` header, and a plural text has exactly that many translations, `msgstr[0]` to
`msgstr[n-1]`.

Misspell gives each form a row of its own: a plural text has as many rows as the language with the
most forms needs. In each language's column:

- a filled form shows its text;
- **an empty form shows its name and the numbers it is for** — `few · n = 2–4, 22–24, 32–34, …` —
  so you know what to write there without knowing the rule by heart;
- a row past the language's forms is greyed out (Japanese has only the first).

The **details** beside the table show, for the selected text, every language's forms with their
numbers and texts. *Try n* picks a number and marks the form each language uses for it, with the
number filled into `{n}`, `{count}` or `%d` — what the player will read.

**Used in** lists where the selected text is used: every string in the project's `.tscn`, `.tres`,
`.gd` and `.cs` files that is exactly its source, grouped by file: the file's name with its folder,
then one row per use with the line number and the line of code, the string in it marked. A click
opens it — a script at that line, a scene, a resource in the inspector. Comments, the
`[node name="…"]` headers of scenes and folders with a `.gdignore` are left out.

Contexts count where a translation call names one: `Tr("Close", "menu")` is a use of *Close* in
the context *menu* only, and `Tr("Close")` of *Close* without a context — the same for `TrN`,
`tr`, `tr_n`, `atr`, `atr_n` and `TranslationServer`'s calls, with the context also as a named
argument (`context: "menu"`). A string anywhere else — a scene's `text`, a constant — and a call
whose context is not a plain string may mean the text in any context, so it is listed for each.
Files are read again when they change.

**Maybe used in** lists guesses: strings with holes that could make the text, as what fills the
holes is not known — `$"shop/{item}"` in C#, `"shop/%s" % item` and `"shop/{0}".format(…)` in
GDScript, `string.Format("shop/{0}", …)`. Such a string is no use of its own text. Holes with only
marks between them (`$"{a}/{b}"`) could make anything and are left out.

**Folders** in the tree have details too: how many texts are in them, where each is used (named by
the rest of its key), and the guesses that could make one of them or start inside the folder —
including a plain `"shop/"`, which is usually put before something.

**Probably unused** texts are greyed out in the table, with an unlinked icon and a tooltip saying
why: not even a part of the key is found — no use of it, no string with holes that could make it,
and none of its folders named anywhere (as `"a/b"`, `"a/"` or at the start of `$"a/b/{x}"`). Such a
text is most likely left over. A folder whose texts are all probably unused is greyed out too, and
the filter *Probably unused* shows only those.

**Renaming in the code too.** After a text, a folder or a dragged key gets a new source, and the old
one is used in the project, Misspell asks — every time — whether to change those uses as well. The
dialog lists each use under its file, ticked; untick what should stay — or *Cancel the rename* to
take the rename back altogether. Each string is written the
way it was: escapes, `@"…"` and raw strings in C#, both quotes and `r"…"` in GDScript, a scene's or
resource's own escaping — and nothing else in the file changes: line breaks (Windows, Unix or
mixed), a byte order mark and the encoding (UTF-8, UTF-16, or anything else byte for byte) stay as
they were. Only the call in the renamed context changes (`Tr("Close", "menu")`, not
`Tr("Close", "door")`), and strings with holes are never changed — they are listed below to check by
hand. Undo and redo put the code back and forth along with the texts, each file only while it is
still as the rename left it.

A scene open in the editor is changed and read again; a script open in the script editor gets the
new text there too. What is left alone, with the reason in the status line (and every one in the
Output panel): an open scene or script with unsaved changes (save it first), a file changed since,
and a new text a string cannot hold (a raw string without room for its quotes, say). A renamed context is not carried into the code.

**Deleting a text** that is still used asks first, saying where; an unused one goes at once.

**Language and plural rule:** *Language* in the toolbar and right-clicking a language's title open the same
dialog. Type the language (`de`, `pt_BR`, `pl` …) and its usual rule is filled in; the forms are
listed with their numbers as you type, and a rule that is broken, leaves a form unused, or differs
from the usual one for the language is pointed out. The rules of the languages games are commonly
translated into are built in (`PluralRules`), in the form gettext uses; for any other, pick a rule
from the list or type one. Changing a rule gives every plural text exactly as many forms as the rule
has; undo brings dropped ones back.

**Checks** (the `⚠` column): a placeholder (`{name}`, `%s`, `%d` …) missing from a translation or
not in the source, a line break at the end of one but not the other, more forms than the language
has. A plural form may leave the number out — *Eine Münze* for *{n} coins* is fine.
When the sources are keys (most of them hold a `/`, like `cell/inventory/stats`), a key is a name
and says nothing about placeholders — `%shop/buy` starts with no `%s`. The languages are held
against each other instead — a
placeholder no other language has, or one all the others have and this one lacks, is a problem —
and line breaks are not checked. Sources written as text are checked as before.

In the game, use `TrN` (C#) or `tr_n` (GDScript); Godot picks the form by the same rule:

```csharp
label.Text = TrN("You have {n} coin.", "You have {n} coins.", n).Replace("{n}", n.ToString());
```

## Template, languages, saving

- **Update** (from the template; only shown when there is one) brings every language in line with the `.pot`, like gettext's
  `msgmerge` without guessing: new texts are added untranslated, texts gone from the template become
  obsolete (kept at the end of the file, and back with their translation if they return), and
  references, comments for translators and plural sources are taken over. Generate the template
  with Godot under *Project Settings → Localization → Template Generation* first.
- **Language** creates a file for a new language with every text of the template, named like the
  files already there (`fr.po` beside `de.po`, `dialogue.fr.po` beside `dialogue.de.po`). It can add
  the file to *Project Settings → Localization → Translations* for you.
- **Text** adds a text by hand to every file — for projects without a template.
- **Import** takes texts over from a translation CSV or another catalog of the project (or any
  `.csv`, `.pot`, `.po` picked with *Browse…*). The texts show as a tree of their keys, all ticked
  but the ones already here; ticking a folder ticks what is in it. Imported texts go into the
  template and every language, with their translations; a language the source has and this set
  has not is added (and put into the project's translations when the others are). A text already
  here keeps its translations, only empty ones are filled. An import is one undo step, unsaved
  until you save.
  - A **CSV** is read as Godot imports it: keys in the first column, a language per column,
    `?context` for the context, columns starting with `_` left out, delimiter and unescaping as
    its `.import` says. It is only read — remove it from the project's translations yourself once
    its texts are here.
  - **Move** (for catalogs) takes the ticked texts out of the source too, and saves both at once, so
    a text is never in neither. It cannot be undone.
- **New catalog** (the page next to the folder) makes an empty template and opens it. To **split** a
  catalog: make a new one, *Import* from the old one with *Move*, and tick what goes.
- **Reload** (the arrows next to the open button) reads the files from disk again. With unsaved
  changes — an import too — it asks first, naming the files: they would be gone for good.
- **Rename** (the pencil next to *Reload*) gives the catalogs a new name: `shop.pot` becomes
  `store.pot`, and the languages named after it go along (`shop.de.po` → `store.de.po`); ones named
  only by their language (`de.po`) stay. The dialog lists every file it renames. It happens on disk
  at once — unsaved edits stay unsaved, under the new names — and *Project Settings → Localization →
  Translations* follows. A name another file already goes by is refused. Code that loads a `.po`
  by its path is not changed.
- **Save** writes every changed file, nothing else. Files are written as gettext writes them;
  comments, flags, references, obsolete texts and the order of everything are kept, so a diff shows
  only what you changed. The editor reloads the translations after saving, and running the game
  saves first.
- Files changed outside the editor — a new template, a `git pull` — are read again when you come
  back to the editor; with unsaved changes, the status line asks you to choose.

Unsaved edits survive the assembly reload of pressing play or building.

## In code

The model is plain C# and works in the game too, for tools or mods that read and write PO files:

```csharp
var po = PoCatalog.Parse(FileAccess.GetFileAsString("res://locale/pl.po"));
var entry = po.Find(context: null, id: "You have {n} coin.");
var form = po.Plurals.FormFor(5);          // 2 — "many" in Polish
GD.Print(po.Plurals.SampleText(form));     // 0, 5–21, 25–31, 35–41, …
entry.SetString(form, "Masz {n} monet.");
var text = po.Write();
```

| Type | |
|---|---|
| `PoCatalog` | a file: `Header`, `HeaderFields`, `Entries`, `Language`, `Plurals`; `Parse`, `Write`, `Create(language)` |
| `PoEntry` | a text: `Context`, `Id`, `IdPlural`, `Strings`, comments, `References`, `Flags`, `Fuzzy`, `Obsolete` |
| `PluralForms` | a rule: `Count`, `FormFor(n)`, `Names`, `Samples(form)`, `SampleText(form)` |
| `PluralRules` | the built-in rules: `For("pt_BR")` |

## Tests

The tests are not part of the release zip; they come with the
[repository](https://github.com/tomate-salat/missfits). Both suites run headless and exit 0 when
everything passes.

```bash
godot --headless --path . res://addons/misspell/tests/self_test.tscn
godot --headless --path . res://addons/misspell/tests/editor_self_test.tscn
```
