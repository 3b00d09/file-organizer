using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FileOrganizer.Core;
using FileOrganizer.Engine;
using FileOrganizer.Platform;
using FileOrganizer.Storage;

namespace FileOrganizer.App.ViewModels;

/// <summary>Shows where files would go, or where they went, with undo.</summary>
public sealed partial class ResultsViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private readonly string _folder;
    private readonly long _run;
    private readonly Plan? _preview;

    private ResultsViewModel(MainViewModel main, string folder, long run, Plan? preview, IReadOnlyList<ResultGroup> groups, int left, int leftInside)
    {
        (_main, _folder, _run, _preview, Groups, Left, LeftInside) = (main, folder, run, preview, groups, left, leftInside);
        Parts = new ResultPart[]
        {
            new(preview is null ? "Sorted into" : "Goes to", groups.Where(g => g.IsFolder).ToList()),
            new("Taken out of", [], preview is null ? Sources(groups) : []),
            new(preview is null ? "Removed" : "Would be removed", groups.Where(g => g.IsRemoval).ToList()),
            new(preview is null ? "Stayed where it was" : "Stays where it is", groups.Where(g => g is { IsFolder: false, IsRemoval: false }).ToList()),
        }.Where(p => p.Groups.Count + p.Sources.Count > 0).ToList();
        if (preview is null)
            foreach (var group in groups.Where(g => g.IsFolder)) group.PutBack = PutBack;
        UpdateHeadline();
    }

    public IReadOnlyList<ResultGroup> Groups { get; }

    /// <summary>The same groups, under short headings.</summary>
    public IReadOnlyList<ResultPart> Parts { get; }
    private int Left { get; }

    /// <summary>Files that stay in a folder the user ticked.</summary>
    private int LeftInside { get; }

    [ObservableProperty] public partial string Headline { get; set; } = "";
    [ObservableProperty] public partial string Detail { get; set; } = "";
    [ObservableProperty] public partial string? Message { get; set; }
    [ObservableProperty] public partial bool CanUndo { get; set; }
    [ObservableProperty] public partial bool CanOrganize { get; set; }

    /// <summary>What the user is looking at, such as "Preview" or "Done", with a few words about what that means.</summary>
    [ObservableProperty] public partial string State { get; set; } = "";
    [ObservableProperty] public partial string StateNote { get; set; } = "";
    public bool IsPreview => _preview is not null;

    /// <summary>True if files were moved, and not all of them are back.</summary>
    [ObservableProperty] public partial bool IsDone { get; set; }
    [ObservableProperty] public partial bool IsAllBack { get; set; }

    private IEnumerable<ResultRow> Moves => Groups.Where(g => g.IsFolder).SelectMany(g => g.Rows);
    private IEnumerable<ResultRow> Removed => Groups.Where(g => g.IsRemoval).SelectMany(g => g.Rows);

    public static ResultsViewModel ForPreview(MainViewModel main, Plan plan)
    {
        var rows = plan.Items.Where(i => i.Outcome == Outcome.Sorted)
            .Select(i => (Folder: i.Target, Row: new ResultRow(i.Name, Explain.Why(i.Suggestion)) { From = Shown(i.From) }));
        var folders = Folders(rows).ToList();
        foreach (var group in folders) group.IsNew = !Directory.Exists(Path.Combine(plan.Folder, group.Name));
        Warn(plan.Doubts, folders);
        var emptied = plan.EmptiedFolders.Select(f => new ResultRow(Shown(f), ""));
        return new(main, plan.Folder, 0, plan, [.. folders, .. Removal(emptied), .. LeftAlone(plan, [])], CountLeft(plan, inside: false), CountLeft(plan, inside: true));
    }

    public static ResultsViewModel ForFinishedRun(MainViewModel main, Plan plan, MoveReport report, IReadOnlyList<Operation> operations)
    {
        var why = plan.Items.ToDictionary(i => i.Path, i => Explain.Why(i.Suggestion), StringComparer.Ordinal); // Windows can keep files apart that only differ in case
        ResultsViewModel? results = null;
        var folders = Folders(MovedRows(plan.Folder, operations, why, row => results!.PutBack(row))).ToList();
        MarkNew(plan.Folder, folders, operations);
        Warn(plan.Doubts, folders, rows => results!.PutBack(rows));
        results = new(main, plan.Folder, report.RunId, null, [.. folders, .. Removal(RemovedRows(plan.Folder, operations)), .. LeftAlone(plan, report.Problems)],
            CountLeft(plan, inside: false), CountLeft(plan, inside: true)) { Stopped = report.Stopped, Failed = report.Problems.Count };
        results.UpdateHeadline();
        return results;
    }

    public static ResultsViewModel ForPastRun(MainViewModel main, Run run, IReadOnlyList<Operation> operations, IReadOnlyList<Doubt>? doubts = null, TimeProvider? clock = null)
    {
        ResultsViewModel? results = null;
        var folders = Folders(MovedRows(run.Root, operations, new Dictionary<string, string>(), row => results!.PutBack(row))).ToList();
        MarkNew(run.Root, folders, operations);
        Warn(doubts ?? [], folders, rows => results!.PutBack(rows));
        results = new(main, run.Root, run.Id, null, [.. folders, .. Removal(RemovedRows(run.Root, operations))], 0, 0) { When = FriendlyTime.Of(run.Started, clock) };
        results.UpdateHeadline();
        return results;
    }

    // A folder is new if the run itself made it.
    private static void MarkNew(string root, IEnumerable<ResultGroup> folders, IReadOnlyList<Operation> operations)
    {
        var made = operations.Where(o => o is { Kind: OperationKind.CreateFolder, Status: OperationStatus.Done or OperationStatus.Undone })
            .Select(o => o.To).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var group in folders) group.IsNew = made.Contains(Path.Combine(root, group.Name));
    }

    private static int CountLeft(Plan plan, bool inside) => plan.Items.Count(i => i.Outcome != Outcome.Sorted && i.From.Count > 0 == inside);

    private static string Shown(IEnumerable<string> folder) => string.Join(" / ", folder);
    private static string Shown(string folder) => Shown(folder.Split(Path.DirectorySeparatorChar));

    /// <summary>The folder a file is in, below the chosen one. Empty for loose files.</summary>
    private static string FolderOf(string root, string file) =>
        Path.GetRelativePath(root, Path.GetDirectoryName(file)!) is not "." and var folder ? Shown(folder) : "";

    private static IEnumerable<(IReadOnlyList<string> Folder, ResultRow Row)> MovedRows(
        string root, IReadOnlyList<Operation> operations, IReadOnlyDictionary<string, string> why, Func<ResultRow, Task> putBack) => operations
        .Where(o => o is { Kind: OperationKind.Move, Status: OperationStatus.Done or OperationStatus.Undone })
        .Select(o => (
            (IReadOnlyList<string>)Path.GetRelativePath(root, Path.GetDirectoryName(o.To)!).Split(Path.DirectorySeparatorChar),
            new ResultRow(Path.GetFileName(o.To), why.GetValueOrDefault(o.From, ""), o.Id, putBack) { From = FolderOf(root, o.From), IsBack = o.Status == OperationStatus.Undone }));

    private static IEnumerable<ResultRow> RemovedRows(string root, IReadOnlyList<Operation> operations) => operations
        .Where(o => o is { Kind: OperationKind.RemoveFolder, Status: OperationStatus.Done or OperationStatus.Undone })
        .Select(o => new ResultRow(Shown(Path.GetRelativePath(root, o.From)), "", o.Id) { IsBack = o.Status == OperationStatus.Undone })
        .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase);

    // Folders that lost their last file. None or one group.
    private static IEnumerable<ResultGroup> Removal(IEnumerable<ResultRow> rows) => rows.ToList() is { Count: > 0 } folders
        ? [new("Empty folders", false, [new("", folders)]) { HoldsFolders = true, IsRemoval = true }] : [];

    private static IEnumerable<ResultGroup> Folders(IEnumerable<(IReadOnlyList<string> Folder, ResultRow Row)> rows) => rows
        .GroupBy(r => r.Folder[0], StringComparer.OrdinalIgnoreCase)
        .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
        .Select(g => new ResultGroup(g.Key, true, g
            .GroupBy(r => string.Join(" / ", r.Folder.Skip(1))).OrderBy(s => s.Key, StringComparer.CurrentCultureIgnoreCase)
            .Select(s => new ResultSection(s.Key, s.Select(r => r.Row).ToList())).ToList()));

    // Points out folders that might belong to an app or a project, and files taken out of them, and puts those first.
    private static void Warn(IReadOnlyList<Doubt> doubts, List<ResultGroup> groups, Func<IReadOnlyList<ResultRow>, Task>? putBack = null)
    {
        static string OnDisk(string shown) => shown.Replace(" / ", Path.DirectorySeparatorChar.ToString());
        var placed = groups.SelectMany(g => g.Sections.SelectMany(s => s.Rows.Select(r => (Group: g, Row: r, To: Path.Combine(g.Name, OnDisk(s.Name)))))).ToList();
        foreach (var doubt in doubts)
        {
            var about = placed.Where(p => doubt.IsAbout(OnDisk(p.Row.From), p.To)).ToList();
            var text = doubt.IsSource ? $"Files come from \"{Shown(doubt.Folder)}\", which might need them: {doubt.Reason}."
                : $"\"{Shown(doubt.Folder)}\" might be better left alone: {doubt.Reason}.";
            // Files from one folder can be in several groups. Each of those shows the warning, and it puts back all of them.
            var warning = new GroupWarning(text, about.Select(p => p.Row).ToList(), putBack);
            foreach (var group in about.Select(p => p.Group).Distinct()) group.Warnings = [.. group.Warnings, warning];
        }
        groups.Sort((a, b) => b.NeedsCheck.CompareTo(a.NeedsCheck) is not 0 and var order ? order : b.Rows.Count.CompareTo(a.Rows.Count) is not 0 and var size ? size
            : string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
    }

    // The folders directly in the chosen one that files came from, each with everything below it.
    private List<SourceFolder> Sources(IEnumerable<ResultGroup> groups) => groups.Where(g => g.IsFolder).SelectMany(g => g.Rows).Where(r => r.HasFrom)
        .GroupBy(r => r.From.Split(" / ")[0], StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
        .Select(g => new SourceFolder(g.Key, g.ToList(), PutBack)).ToList();

    private static IEnumerable<ResultGroup> LeftAlone(Plan plan, IReadOnlyList<Problem> problems)
    {
        ResultGroup Group(string name, IEnumerable<ResultRow> rows, bool isProblem = false) => new(name, false, [new("", rows.ToList())]) { IsProblem = isProblem };
        IEnumerable<ResultRow> Staying(bool inside, params Outcome[] outcomes) => plan.Items.Where(i => i.From.Count > 0 == inside && outcomes.Contains(i.Outcome))
            .Select(i => new ResultRow(i.Name, Explain.WhyNot(i)) { From = Shown(i.From), IsStaying = true });
        ResultSection Inside(string name, params Outcome[] outcomes) => new(name, Staying(true, outcomes).ToList());
        ResultGroup[] groups =
        [
            Group("Couldn't be moved", problems.Select(p => new ResultRow(Path.GetFileName(p.Path), Sentence(p.Reason)) { From = FolderOf(plan.Folder, p.Path), IsStaying = true }), isProblem: true),
            Group("Files that need each other", Staying(false, Outcome.Linked)),
            Group("Belongs in a folder you ignore", Staying(false, Outcome.Ignored)),
            Group("Needs review", Staying(false, Outcome.Unsure, Outcome.Unreadable)),
            Group("Already in the right place", Staying(false, Outcome.Settled)),
            Group("Passwords and keys", Staying(false, Outcome.Private)),
            new("Folders left alone", false, [new("", plan.LeftFolders.Select(f => new ResultRow(Shown(f.Folder), Sentence(f.Reason))).ToList())]) { HoldsFolders = true },
            // Together in one group, because there can be many more of these than of all the others.
            new("Files that stay in your folders", false, new[]
            {
                Inside("Not sure enough to move", Outcome.Unsure, Outcome.Unreadable),
                Inside("Already in the right place", Outcome.Settled),
                Inside("Files that need each other", Outcome.Linked),
                Inside("Belongs in a folder you ignore", Outcome.Ignored),
                Inside("Passwords and keys", Outcome.Private),
            }.Where(s => s.Rows.Count > 0).ToList()),
        ];
        return groups.Where(g => g.Rows.Count > 0);
    }

    private static string Sentence(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    [RelayCommand]
    private Task OpenFolder() => _main.OpenFolder(_folder);

    [RelayCommand]
    private Task Organize() => _preview is null ? Task.CompletedTask : _main.Organize(_folder, _preview.Mode, _preview);

    [RelayCommand]
    private Task UndoAll() => Undo(null);

    private Task PutBack(ResultRow row) => Undo([row]);
    private Task PutBack(IReadOnlyList<ResultRow> rows) => Undo(rows);

    private async Task Undo(IReadOnlyList<ResultRow>? only)
    {
        Message = null;
        if (only is not { Count: 1 }) StateNote = only is null ? "Putting everything back..." : "Putting files back...";
        var chosen = (only ?? Moves).Where(r => !r.IsBack).ToList();
        try
        {
            var (report, operations) = await _main.WithHistory((history, organizer) =>
                (organizer.Undo(_run, only is null ? null : chosen.Select(r => r.Operation).ToList()), history.Operations(_run)));
            var byId = operations.ToDictionary(o => o.Id);
            foreach (var row in chosen)
            {
                row.IsBack = byId[row.Operation].Status == OperationStatus.Undone;
                if (!row.IsBack && byId[row.Operation].Note is { } note) row.Reason = $"Not put back: {note}";
            }
            foreach (var row in Removed) row.IsBack = byId[row.Operation].Status == OperationStatus.Undone;
            if (report.Problems.Count > 0)
                Message = report.Problems.Count == 1
                    ? $"{Path.GetFileName(report.Problems[0].Path)} wasn't put back: {report.Problems[0].Reason}."
                    : $"{report.Problems.Count:N0} files weren't put back. Open their folders below to see why.";
        }
        catch (Exception e) when (MainViewModel.CanShow(e))
        {
            Message = e.Message;
        }
        UpdateHeadline();
    }

    /// <summary>Files that weren't moved because the user stopped the run.</summary>
    private int Stopped { get; init; }

    /// <summary>Files that couldn't be moved.</summary>
    private int Failed { get; init; }

    /// <summary>For a past run, when it was, such as "Yesterday at 13:47".</summary>
    private string When { get; init; } = "";

    private void UpdateHeadline()
    {
        int total = Moves.Count(), back = Moves.Count(r => r.IsBack), sorted = total - back;
        CanOrganize = _preview is not null && total > 0;
        CanUndo = _preview is null && sorted > 0;
        static string Files(int n) => n == 1 ? "1 file" : $"{n:N0} files";
        Headline = _preview is not null ? total > 0 ? $"{Files(total)} would be sorted" : "Nothing to sort"
            : total == 0 ? "Nothing was moved"
            : sorted == 0 ? "Everything was put back"
            : $"{Files(sorted)} sorted";
        IsDone = _preview is null && sorted > 0;
        IsAllBack = total > 0 && sorted == 0;
        State = _preview is not null ? "Preview" : IsAllBack ? "Undone" : total > 0 && Stopped > 0 ? "Stopped early" : "Done";
        var notes = _preview is not null ? "Nothing has moved yet" : IsAllBack ? "Every file is back where it was" : total > 0 ? "You can still undo it" : "";
        StateNote = When.Length > 0 ? $"{When}. {notes}" : notes;
        var details = new List<string>();
        if (Stopped > 0) details.Add($"You stopped it, so {Stopped:N0} {(Stopped == 1 ? "file wasn't" : "files weren't")} moved yet");
        if (back > 0 && sorted > 0) details.Add($"{back:N0} put back");
        if (Removed.Count(r => !r.IsBack) is > 0 and var gone) details.Add($"{gone:N0} empty {(gone == 1 ? "folder" : "folders")} {(_preview is null ? "removed" : "would be removed")}");
        if (Failed > 0) details.Add($"{Failed:N0} couldn't be moved");
        if (LeftInside > 0) details.Add($"{(Left > 0 ? $"{Left:N0} loose {(Left == 1 ? "file" : "files")} and " : "")}{Files(LeftInside)} in folders {(_preview is null ? "stayed" : "would stay")}");
        else if (Left > 0) details.Add($"{Left:N0} {(_preview is null ? "left where they were" : "would stay where they are")}");
        Detail = string.Join(". ", details);
        foreach (var group in Groups) group.UpdateCount();
        foreach (var source in Parts.SelectMany(p => p.Sources)) source.UpdateCount();
        UpdateFound();
    }

    /// <summary>With fewer files than this, they are easy enough to find by looking.</summary>
    private const int ManyRows = 12;

    public bool CanSearch => Groups.Sum(g => g.Rows.Count) >= ManyRows;

    /// <summary>Shows only files with these words in their name or in a folder they are in, go to, or come from.</summary>
    [ObservableProperty] public partial string? Search { get; set; }

    /// <summary>How many were found, and a reminder that the buttons are about all files.</summary>
    [ObservableProperty] public partial string Found { get; set; } = "";

    partial void OnSearchChanged(string? value)
    {
        var words = (value ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var group in Groups) group.Filter(words);
        foreach (var part in Parts) part.IsShown = part.Groups.Any(g => g.IsShown) || (words.Length == 0 && part.Sources.Count > 0);
        UpdateFound();
    }

    private void UpdateFound()
    {
        if (!Groups.Any(g => g.IsFiltered))
        {
            Found = "";
            return;
        }
        var found = Groups.Sum(g => g.Found);
        Found = (found == 0 ? "Nothing found" : $"{found:N0} found")
            + (CanOrganize ? ". \"Organize\" is still for all files." : CanUndo ? ". \"Undo everything\" is still for all files." : ".");
    }
}

/// <summary>Groups under one heading. The heading is hidden if there are none to show.</summary>
public sealed partial class ResultPart(string title, IReadOnlyList<ResultGroup> groups, IReadOnlyList<SourceFolder>? sources = null) : ObservableObject
{
    public string Title => title;
    public IReadOnlyList<ResultGroup> Groups => groups;

    /// <summary>Folders that files were taken out of. Their files are already listed where they went.</summary>
    public IReadOnlyList<SourceFolder> Sources { get; } = sources ?? [];
    public bool HasSources => Sources.Count > 0;

    [ObservableProperty] public partial bool IsShown { get; set; } = true;
}

/// <summary>A folder that files were taken out of, to put all of them back at once.</summary>
public sealed partial class SourceFolder(string name, IReadOnlyList<ResultRow> rows, Func<IReadOnlyList<ResultRow>, Task> putBack) : ObservableObject
{
    public string Name => name;
    public string PutBackLabel => $"Put all files back in {name}";

    [ObservableProperty] public partial string Count { get; set; } = "";
    [ObservableProperty] public partial bool CanPutBack { get; set; }

    public void UpdateCount()
    {
        var away = rows.Count(r => !r.IsBack);
        CanPutBack = away > 0;
        Count = away == 0 ? "All put back" : away == 1 ? "1 file" : $"{away:N0} files";
    }

    [RelayCommand]
    private Task PutBack() => putBack(rows);
}

/// <summary>Why the user should check some files, with a way to put just those back.</summary>
public sealed partial class GroupWarning(string text, IReadOnlyList<ResultRow> rows, Func<IReadOnlyList<ResultRow>, Task>? putBack) : ObservableObject
{
    public string Text => text;

    /// <summary>False once all its files are back, since there is nothing to check any more.</summary>
    [ObservableProperty] public partial bool IsOpen { get; set; } = true;
    [ObservableProperty] public partial string PutBackText { get; set; } = "";
    public bool CanPutBack => putBack is not null;

    public void Update()
    {
        var away = rows.Count(r => !r.IsBack);
        IsOpen = away > 0;
        PutBackText = away == 1 ? "Put this 1 file back" : $"Put these {away:N0} files back";
    }

    [RelayCommand]
    private Task PutBack() => putBack?.Invoke(rows) ?? Task.CompletedTask;
}

public sealed partial class ResultGroup(string name, bool isFolder, IReadOnlyList<ResultSection> sections) : ObservableObject
{
    private readonly IReadOnlyList<ResultSection> _all = sections;
    private bool _wasOpen;

    public string Name => name;
    public bool IsFolder => isFolder;

    /// <summary>True if its rows are folders instead of files.</summary>
    public bool HoldsFolders { get; init; }

    /// <summary>True for folders that are removed because nothing is left in them.</summary>
    public bool IsRemoval { get; init; }

    public bool HoldsStayingFiles => !IsFolder && !HoldsFolders;

    /// <summary>True for a folder that isn't there yet, or that this run made.</summary>
    public bool IsNew { get; set; }

    /// <summary>True for files that should have been moved.</summary>
    public bool IsProblem { get; init; }

    /// <summary>Why the user should check what was put in this folder. Usually none.</summary>
    public IReadOnlyList<GroupWarning> Warnings { get; set; } = [];
    public string Warning => string.Join("\n", Warnings.Where(w => w.IsOpen).Select(w => w.Text));
    public bool NeedsCheck => Warnings.Any(w => w.IsOpen);
    public bool IsMarked => NeedsCheck || IsProblem;

    /// <summary>Puts back all its files. Null in a preview, and for files that stayed.</summary>
    public Func<IReadOnlyList<ResultRow>, Task>? PutBack { get; set; }
    [ObservableProperty] public partial bool CanPutBackAll { get; set; }
    public string PutBackAllLabel => $"Put back all files from {Name}";

    [RelayCommand]
    private Task PutBackAll() => PutBack?.Invoke(Rows) ?? Task.CompletedTask;

    public IReadOnlyList<ResultRow> Rows { get; } = sections.SelectMany(s => s.Rows).ToList();

    /// <summary>The sections to show, which are fewer while searching.</summary>
    [ObservableProperty] public partial IReadOnlyList<ResultSection> Sections { get; set; } = sections;

    [ObservableProperty] public partial bool IsOpen { get; set; }

    [ObservableProperty] public partial bool IsShown { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label))]
    public partial string Count { get; set; } = "";

    /// <summary>What is in it, for when it is closed: its subfolders with their number of files, or the first few files.</summary>
    [ObservableProperty] public partial string Summary { get; set; } = "";

    /// <summary>Only while some of its files are still there, since undo removes a new folder.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label))]
    public partial bool ShowsNew { get; set; }

    /// <summary>Everything in the closed row, for screen readers.</summary>
    public string Label => string.Join(", ", new[] { Name, IsMarked ? "please check" : "", ShowsNew ? "new folder" : "", Count, NeedsCheck ? Warning : Summary }.Where(t => t.Length > 0));

    public void UpdateCount()
    {
        var here = Rows.Count(r => !r.IsBack);
        var kind = HoldsFolders ? "folder" : "file";
        ShowsNew = IsNew && here > 0;
        CanPutBackAll = PutBack is not null && here > 0;
        foreach (var warning in Warnings) warning.Update();
        OnPropertyChanged(nameof(NeedsCheck));
        OnPropertyChanged(nameof(IsMarked));
        OnPropertyChanged(nameof(Label));
        Summary = Summarize(here == 0);
        Count = IsFiltered && Found < Rows.Count ? $"{Found:N0} of {Rows.Count:N0} {kind}s" : here == 0 ? "All put back" : here == 1 ? $"1 {kind}" : $"{here:N0} {kind}s";
    }

    private string Summarize(bool allBack)
    {
        const int most = 4;
        var parts = _all.Where(s => s.HasName).Select(s => (s.Name, Files: s.Rows.Count(r => allBack || !r.IsBack))).Where(s => s.Files > 0)
            .OrderByDescending(s => s.Files).Select(s => $"{s.Name} ({s.Files:N0})").ToList();
        var loose = _all.Where(s => !s.HasName).SelectMany(s => s.Rows).Where(r => allBack || !r.IsBack);
        var names = parts.Concat(loose.Take(most).Select(r => r.Name)).Take(most).ToList();
        var more = parts.Count + loose.Count() - names.Count;
        return string.Join(", ", names) + (more > 0 ? $" and {more:N0} more" : "");
    }

    public bool IsFiltered { get; private set; }
    public int Found { get; private set; }

    /// <summary>Shows only rows that match every word, and opens. Without words, everything is as it was before.</summary>
    public void Filter(IReadOnlyList<string> words)
    {
        if (words.Count == 0)
        {
            if (!IsFiltered) return;
            (IsFiltered, IsOpen, Sections, IsShown) = (false, _wasOpen, _all, true);
            UpdateCount();
            return;
        }
        if (!IsFiltered) (IsFiltered, _wasOpen) = (true, IsOpen);
        var left = Without(words, Name);
        var found = _all.Select(s => Without(left, s.Name) is { Count: > 0 } rest ? s with { Rows = s.Rows.Where(r => rest.All(w => Has(r.Name, w) || Has(r.From, w))).ToList() } : s)
            .Where(s => s.Rows.Count > 0).ToList();
        Found = found.Sum(s => s.Rows.Count);
        IsShown = Found > 0;
        if (IsShown) Sections = found;
        IsOpen = IsShown;
        UpdateCount();
    }

    private static List<string> Without(IEnumerable<string> words, string text) => words.Where(w => !Has(text, w)).ToList();

    // Someone who types "resume" also means "résumé".
    private static bool Has(string text, string word) => CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, word, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
}

/// <summary>Files in one subfolder. The name is empty for files directly in the main folder.</summary>
public sealed record ResultSection(string Name, IReadOnlyList<ResultRow> Rows)
{
    public bool HasName => Name.Length > 0;
}

public sealed partial class ResultRow(string name, string reason, long operation = 0, Func<ResultRow, Task>? putBack = null) : ObservableObject
{
    public string Name => name;
    public long Operation => operation;
    public string PutBackLabel => From.Length == 0 ? $"Put back {name}" : $"Put back {name} in {From}";

    /// <summary>The folder it was in, such as "Old stuff / New folder". Empty for loose files.</summary>
    public string From { get; init; } = "";
    public bool IsStaying { get; init; }
    public bool HasFrom => From.Length > 0;
    public string FromText => IsStaying ? $"In \"{From}\"" : $"From \"{From}\"";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReason))]
    public partial string Reason { get; set; } = reason;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPutBack))]
    public partial bool IsBack { get; set; }

    public bool HasReason => Reason.Length > 0;
    public bool CanPutBack => putBack is not null && !IsBack;

    [RelayCommand]
    private Task PutBack() => putBack?.Invoke(this) ?? Task.CompletedTask;
}
