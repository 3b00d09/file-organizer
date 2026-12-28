# File organizer spec

**Revision 2 · Design stage · 27 December 2026**

This is the current spec.

Items marked **(proposed)** were suggested during design and have not been explicitly confirmed.

## 1. What it does

The user picks a folder, chooses how cautious the app should be, and clicks **Organize**. The app works out what the files are about, sorts them into sensible folders, and lets the user undo any part of the result.

It is built first for a modern Windows PC. Support then widens gradually to older and weaker Windows laptops, and later to Mac. Linux is not planned.

## 2. Decisions

| Decision | What it means |
|---|---|
| Local only | Analysis, models, settings, and history stay on the machine. No cloud AI, uploads, accounts, or telemetry. Works offline. |
| CPU first | Every core feature must work without a dedicated GPU. GPU support is an optional speed boost. Models are swappable so weaker machines can use smaller ones. |
| Automatic | One click on **Organize** starts the run. No approval for each move. **Analyze only** gives an optional preview. |
| User chooses the scope | Existing folders are restructured only when the user asks for it. See section 3. |
| User chooses the caution | Conservative, Balanced, or Aggressive. See section 4. |
| Type rules as a backup | Files with little readable content are sorted by type. See section 5. |
| Selective undo | Undo one file, a destination folder, an original folder, or a whole run. History survives restarts. |
| Windows first, Mac later | Shared code stays separate from system-specific code from the start. |

## 3. Scope: what the app may touch

The user picks one before each run:

1. **Loose files only (default).** Sorts files sitting directly in the chosen folder. Existing folders can receive files, but nothing already inside them moves.
2. **Restructure folders I pick.** Also reorganizes the contents of the selected folders.
3. **Restructure everything.** Reorganizes all ordinary folders inside the chosen folder.

The app may suggest folders worth restructuring, such as ones named `New folder (3)` or `stuff`, or ones with very mixed contents. It never restructures them without being told to.

These are protected in every mode:

- Git repositories, code projects, game installations, app folders, and other folders whose files depend on each other
- Shortcuts, system folders, and anything the user has excluded
- Loose files that need each other, such as a saved web page and its `_files` folder, a film and its subtitles, or a script and the files it opens
- Files that are locked, still downloading, or still changing

An uncertain file is never moved indirectly by moving its parent folder.

Each folder gets one of three answers:

| Answer | Example | What happens |
|---|---|---|
| Protected | A game, an app, a code or video project, a saved web page | Nothing is moved in or out, at any depth |
| Unsure | One program among documents, mostly unknown file types | It is used only if nothing else fits, and it is highlighted so the user can check it and undo it |
| Ordinary | Invoices, photos, mixed files | It can be sorted |

The answer comes from file and folder names, and from which files mention each other. A folder inside a protected one is protected too. Choosing a protected folder as the one to organize is refused, unless most of its files are documents.

## 4. How cautious to be

| Choice | Starting threshold | Behavior |
|---|---:|---|
| Conservative | 90 | Only moves files it is very sure about |
| Balanced (default) | 80 | Uses a broader folder when unsure of the specific one |
| Aggressive | 65 | Moves almost everything, using its best guess |

The exact number from 0 to 100 is available in advanced settings. These thresholds are guesses until they are tested on real files.

- The choice only affects how sure the app must be about **each file**.
- It does not change the scope. Aggressive never restructures existing folders by itself.
- It does not lower the quality bar for **creating new categories**, which is fixed inside the app.
- For a nested path such as Education / Mathematics / Calculus, the app uses the deepest level that passes along with all its parents. If none passes, the file stays put.
- Changing the setting reuses the existing analysis and never moves anything by itself.

## 5. Files with little readable content

Use the subject if there is a clear one. Otherwise sort by type.

| File | Destination |
|---|---|
| Installers | `Setups`, keeping companion files together |
| Zips and other archives | Look at the file names inside without extracting. Use the subject if it is obvious, otherwise `Zips` |
| Music | `Music`, by artist if the tags are good |
| Videos | `Videos`, or a subject if the name makes it clear |
| Screenshots | A subject if the text in them makes it clear. Otherwise the app or site they show, such as `Screenshots / Twitter`, or just `Screenshots` |
| Pictures without clear text | What the picture model sees, such as `Screenshots / Games`, `Photos / Food`, or `Wallpapers` |
| Screenshots of nothing more specific | `Text` or `Short Text` if they are mostly text, `Web Pages`, or `Blank or Tiny`, all inside `Screenshots` |
| Photos | A subject if the text in them makes it clear, such as a receipt, otherwise `Photos` |
| Scanned PDFs | Sorted by the text on their first 4 pages |
| Unreadable documents and unknown types | Left alone and listed under **Needs review** |

**(proposed)** A confirmed file type counts as certain, so type rules apply at every caution setting. The app checks the file itself, not just its extension.

## 6. How sorting works

1. **Scan.** List files, detect protected folders, and take a snapshot.
2. **Reuse.** Load saved analysis for files that have not changed.
3. **Extract.** Read cheap signals first, then document text, then text in screenshots. Never run files, macros, or instructions found inside them.
4. **Compare.** Turn text into embeddings and compare them with known categories and existing folders.
5. **Plan.** Score destinations, apply the caution setting, and check for name conflicts.
6. **Apply.** Recheck each file, record the intended move, then move it.
7. **Report.** Show what moved, what didn't, and why.

### Categories

They come from three sources, in this order of preference:

1. **Existing folders** with meaningful names and contents. Reuse `University` instead of creating `Education` beside it. A folder called `Stuff` carries little weight.
2. **Built-in categories**, such as Education, Finance, Programming, Entertainment, and Gaming. Their folders are created only when needed.
3. **Invented categories**, found by grouping similar files. These come after v1. They need at least 3 distinct files and a clear, readable name.

New folders go at most 3 levels below the chosen folder by default.

### Looking at pictures

A picture's text is read first, and clear text always wins. The picture model only fills the gaps. It compares the picture with the descriptions in `picture-labels.txt`. Some of those describe things that get no folder, such as a plain web page, so that ordinary screenshots aren't forced into one that doesn't fit.

Its answer is a guess, so it needs to be at least 60% sure for Balanced and 90% for Conservative. These limits are starting points. The app works without the model, using text and type only.

Code and maths look much like any other text to the model, so the picture's text has to back up those two.

Pictures it is still unsure about are compared with the ones it is sure about. If at least 3 of the 5 most similar pictures share a folder, the unsure one goes there too. This is only enough for Balanced and Aggressive. Pictures placed this way are never used as examples, so a mistake can't spread. It only applies to folders that depend on looks, never to ones like Finance.

Screenshots that still have no group go by plain facts instead of the model: how much of the picture is text, web addresses and menus in it, its size, and whether it is one plain colour. This is also only for Balanced and Aggressive. The model is not used for web pages, file lists, or settings windows, because it was mostly wrong about them in testing.

After changing `picture-labels.txt`, run `tools/MakeLabels` to update the numbers made from it.

### Using existing folders

Existing folders come before new ones. This works by name for now, in two ways:

- **A folder for a category.** Invoices go to `Bills` if there is one, instead of a new `Finance / Invoices`. An exact name beats a similar one.
- **A folder for something specific**, such as a club. It takes files with that name in theirs. Two matching words, or one that is also in the text of the file, is enough for every setting. One shared word alone is not enough for Conservative.

A folder is not used if:

- its name says it was put away, such as `Old bills`, `Backup`, or `New folder (2)`
- it is a code project, app, or game, or might be one
- its name is too common to mean much, such as `Final` or `Work`
- two folders fit equally well
- the files already in it are clearly about something else, unless the name is an exact match or a clear one

If the chosen folder is itself the right place, such as a screenshot in a folder called `Screenshots`, the file stays where it is or goes into a subfolder there.

In a folder for something specific, `Invoices` holds only that thing's invoices, so it is not used for others.

### Scoring

Signals include the match with the category, the lead over the next best option, similar files, distinctive keywords, the filename, and existing folders. The current weights are untested starting points.

- Missing evidence is neutral. It is not evidence against a match.
- Limit confidence when there is little evidence.
- Compare a category with its real rivals. Mathematics and its own subfolder Calculus are not rivals.
- Call the result a score, not a percentage chance, until it has been checked against real results.

### Keeping sets together

Files that belong together should land in one folder. Names suggest a possible set, such as numbered slides (`1_1_...`, `1_2_...`), a shared reference number, or the same words with different numbers. The app then judges the set as a whole.

- A file that is already sorted moves with its set only to a more specific folder that fits its own contents.
- An unsure file follows its set only if at least two other files agree and nothing in it clearly points elsewhere.
- A file about something else stays out of the set, even if its name matches.
- A shared person's name is not enough to make a set.
- Private files never move with a set or influence it.

### Stable results **(proposed)**

Once the app has placed a file, moving it again needs much stronger evidence than placing it did. Running the app twice on an unchanged folder must move nothing the second time. To make that work, the app remembers the courses it has found, since the files that explained them have already moved.

### Explanations

Each file has a **Why here?** view with its old and new paths, score, evidence, and closest alternatives. It shows only evidence the app actually found and hides sensitive content.

## 7. Undo and recovery

This must work before the app is allowed to move real files.

- Record each move in the history before making it, then confirm the result afterward.
- After a crash, compare the history with the actual files before doing anything else.
- Undo only this app's own moves. Files that were already in a folder stay there.
- Recreate missing original folders. Remove folders the app created only if they are empty.
- If a file was edited, replaced, renamed, or moved since, or its old location is taken, explain the conflict and leave it alone.
- The user can clear the history after a warning. This never moves files, but those runs can no longer be undone.
- Support redo when it is still safe.

**Example.** The app splits `Random Stuff` into Movies, Education, and Finance. Undoing Education returns only the homework. Undoing `Random Stuff` afterward returns the movie list and the receipt without duplicating the homework. An invoice that was already in Finance stays there.

Undo is not a backup. It cannot bring back deleted files or older versions of edited ones.

## 8. Safety and privacy

- Stay inside the chosen folder. Do not follow links or junctions out of it.
- Never delete user files, overwrite anything, or discard duplicates. Skip name conflicts and report them.
- Clean up empty folders only if this run emptied them, and record it so it can be undone.
- Warn when the folder is synced by OneDrive or a similar service. Do not trigger downloads of online-only files.
- Sort private files such as ID documents, payslips, and bank statements like any others. Judge each one by itself, never as part of a set.
- Leave files that appear to contain passwords, recovery codes, or keys in place, and flag them. Moving them could lock someone out.
- Never put the contents of private files in logs, names, or saved text.
- Keep the app's own data outside the folders it organizes.

## 9. Tech stack

| Part | Choice | Notes |
|---|---|---|
| Language | C# on .NET 10 | Long-term support version |
| Interface | Avalonia | Works on Windows and Mac |
| History, settings, cache | SQLite | |
| AI models | ONNX Runtime on CPU | GPU support later |
| Text understanding | all-MiniLM-L6-v2, quantized | Test on real files before committing. Mainly suited to English |
| Recognizing pictures | SigLIP 2 base, 224 pixels, quantized | Apache 2.0, 90 MB. Kept out of Git and downloaded by `tools/get-model.ps1` |
| PDF text | PdfPig | |
| Text in pictures and scans | Windows built-in OCR | Mac needs its own version |
| Tests | xUnit | |
| Installer and updates | Velopack | Not needed until the app is shared |

Check the license of every library and model before shipping it.

### Planned layout

```text
docs/          spec and decisions
src/
  Core/        planning, scoring, categories, undo rules
  Analysis/    text extraction and AI models
  Storage/     SQLite history and cache
  Analysis.Windows/  reads text in pictures and scanned PDFs, using Windows
  Platform/    file moves for each system
  Engine/      plans and runs a sort, shared by the app and the command line
  Cli/         command-line version, for testing
  App/         Avalonia interface
tests/         automated tests, using only made-up files
```

**Main rule:** `Analysis` can only suggest moves and never touches user files. Only `Platform` can move anything, and only after the move is in the history.

## 10. Build order

### Step 0: Test the sorting idea

Choose about 50 real files and write down where each should go. Then build a small read-only experiment that prints where the app would put them. This is the biggest unknown, so it comes first. The list is personal and stays in `local-data/`, which Git ignores.

### Step 1: Safe foundation

Scanning, planning, history, undo, redo, and crash recovery, tested on fake folders with made-up categories.

### Step 2: Version 1 **(proposed scope)**

- Loose files in one chosen folder, designed around Downloads first
- Text files, PDFs, and text in screenshots
- Type rules for everything else
- Built-in categories and existing folders
- Conservative, Balanced, and Aggressive
- Preview, history, full undo, and **Why here?**

### Step 3: After version 1

In this order:

1. Invented categories
2. Recognizing what is in photos
3. Restructuring existing folders
4. Testing and tuning on older Windows laptops
5. Mac version

### Later ideas

Office files, custom rules, remembered corrections, duplicate review, smarter renaming, plain-language instructions, search, scheduled runs, and video or audio analysis.

## 11. Version 1 is done when

Test only on throwaway folders, never on a real Desktop or Downloads folder first.

| Test | Pass |
|---|---|
| Offline | Works with no internet and no GPU |
| Content over names | Two files called `notes.txt`, one about calculus and one about movies, go to different places |
| Screenshots | A readable Python error screenshot is sorted by its text |
| Type rules | Installers, zips, music, and videos go where section 5 says |
| Existing folders | Nothing already inside an existing folder moves |
| Caution setting | A score equal to the threshold passes. A weak subfolder falls back to its parent |
| Secrets | A fake password note stays put and never appears in logs |
| Undo | The Random Stuff example works after restarting the app |
| Conflicts and crashes | Nothing is overwritten, lost, or duplicated, even if the app is killed mid-move |
| Repeat run | A second run on an unchanged folder moves nothing |

## 12. Open questions

- The app's name and visual design
- The oldest Windows version and weakest laptop to support
- Languages other than English
- Where to put images that are neither clear photos nor screenshots, such as memes and downloaded pictures
- Whether the built-in categories suit real files, which step 0 should show
