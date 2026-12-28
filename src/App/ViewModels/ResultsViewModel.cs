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

    private ResultsViewModel(MainViewModel main, string folder, long run, Plan? preview, IReadOnlyList<ResultGroup> groups, int left)
    {
        (_main, _folder, _run, _preview, Groups, Left) = (main, folder, run, preview, groups, left);
        UpdateHeadline();
    }

    public IReadOnlyList<ResultGroup> Groups { get; }
    private int Left { get; }

    [ObservableProperty] public partial string Headline { get; set; } = "";
    [ObservableProperty] public partial string Detail { get; set; } = "";
    [ObservableProperty] public partial string? Message { get; set; }
    [ObservableProperty] public partial bool CanUndo { get; set; }
    [ObservableProperty] public partial bool CanOrganize { get; set; }

    private IEnumerable<ResultRow> Moves => Groups.Where(g => g.IsFolder).SelectMany(g => g.Rows);

    public static ResultsViewModel ForPreview(MainViewModel main, Plan plan)
    {
        var rows = plan.Items.Where(i => i.Outcome == Outcome.Sorted)
            .Select(i => (Folder: i.Target, Row: new ResultRow(i.Name, Explain.Why(i.Suggestion))));
        var folders = Folders(rows).ToList();
        foreach (var group in folders) group.IsExisting = Directory.Exists(Path.Combine(plan.Folder, group.Name));
        Warn(plan, folders);
        return new(main, plan.Folder, 0, plan, [.. folders, .. LeftAlone(plan, [])], plan.Items.Count(i => i.Outcome != Outcome.Sorted));
    }

    public static ResultsViewModel ForFinishedRun(MainViewModel main, Plan plan, MoveReport report, IReadOnlyList<Operation> operations)
    {
        var why = plan.Items.ToDictionary(i => i.Path, i => Explain.Why(i.Suggestion), StringComparer.OrdinalIgnoreCase);
        ResultsViewModel? results = null;
        var folders = Folders(MovedRows(plan.Folder, operations, why, row => results!.PutBack(row))).ToList();
        Warn(plan, folders);
        var left = LeftAlone(plan, report.Problems).ToList();
        return results = new(main, plan.Folder, report.RunId, null, [.. folders, .. left], left.Sum(g => g.Rows.Count));
    }

    public static ResultsViewModel ForPastRun(MainViewModel main, Run run, IReadOnlyList<Operation> operations)
    {
        ResultsViewModel? results = null;
        var folders = Folders(MovedRows(run.Root, operations, new Dictionary<string, string>(), row => results!.PutBack(row)));
        return results = new(main, run.Root, run.Id, null, folders.ToList(), 0);
    }

    private static IEnumerable<(IReadOnlyList<string> Folder, ResultRow Row)> MovedRows(
        string root, IReadOnlyList<Operation> operations, IReadOnlyDictionary<string, string> why, Func<ResultRow, Task> putBack) => operations
        .Where(o => o is { Kind: OperationKind.Move, Status: OperationStatus.Done or OperationStatus.Undone })
        .Select(o => (
            (IReadOnlyList<string>)Path.GetRelativePath(root, Path.GetDirectoryName(o.To)!).Split(Path.DirectorySeparatorChar),
            new ResultRow(Path.GetFileName(o.To), why.GetValueOrDefault(o.From, ""), o.Id, putBack) { IsBack = o.Status == OperationStatus.Undone }));

    private static IEnumerable<ResultGroup> Folders(IEnumerable<(IReadOnlyList<string> Folder, ResultRow Row)> rows) => rows
        .GroupBy(r => r.Folder[0], StringComparer.OrdinalIgnoreCase)
        .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
        .Select(g => new ResultGroup(g.Key, true, g
            .GroupBy(r => string.Join(" / ", r.Folder.Skip(1))).OrderBy(s => s.Key, StringComparer.CurrentCultureIgnoreCase)
            .Select(s => new ResultSection(s.Key, s.Select(r => r.Row).ToList())).ToList()));

    // Points out folders that might belong to an app or a project, and puts them first.
    private static void Warn(Plan plan, List<ResultGroup> groups)
    {
        foreach (var group in groups)
        {
            var unsure = plan.UnsureFolders.Where(f => f.Key.Split(Path.DirectorySeparatorChar)[0].Equals(group.Name, StringComparison.OrdinalIgnoreCase))
                .Select(f => $"\"{f.Key.Replace(Path.DirectorySeparatorChar.ToString(), " / ")}\" might be better left alone: {f.Value}.");
            group.Warning = string.Join("\n", unsure);
        }
        groups.Sort((a, b) => b.NeedsCheck.CompareTo(a.NeedsCheck) is not 0 and var order ? order : b.Rows.Count.CompareTo(a.Rows.Count) is not 0 and var size ? size
            : string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
    }

    private static IEnumerable<ResultGroup> LeftAlone(Plan plan, IReadOnlyList<Problem> problems)
    {
        ResultGroup Group(string name, IEnumerable<ResultRow> rows) => new(name, false, [new("", rows.ToList())]);
        ResultGroup[] groups =
        [
            Group("Couldn't be moved", problems.Select(p => new ResultRow(Path.GetFileName(p.Path), Sentence(p.Reason)))),
            Group("Files that need each other, not moved", plan.Items.Where(i => i.Outcome == Outcome.Linked).Select(i => new ResultRow(i.Name, Explain.WhyNot(i)))),
            Group("Needs review", plan.Items.Where(i => i.Outcome is Outcome.Unsure or Outcome.Unreadable).Select(i => new ResultRow(i.Name, Explain.WhyNot(i)))),
            Group("Already in the right place", plan.Items.Where(i => i.Outcome == Outcome.Settled).Select(i => new ResultRow(i.Name, Explain.WhyNot(i)))),
            Group("Passwords and keys, not moved", plan.Items.Where(i => i.Outcome == Outcome.Private).Select(i => new ResultRow(i.Name, Explain.WhyNot(i)))),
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

    private Task PutBack(ResultRow row) => Undo(row);

    private async Task Undo(ResultRow? only)
    {
        Message = null;
        try
        {
            var (report, operations) = await _main.WithHistory((history, organizer) =>
                (organizer.Undo(_run, only?.Operation), history.Operations(_run)));
            var byId = operations.ToDictionary(o => o.Id);
            foreach (var row in Moves.Where(r => only is null || r == only))
            {
                row.IsBack = byId[row.Operation].Status == OperationStatus.Undone;
                if (!row.IsBack && byId[row.Operation].Note is { } note) row.Reason = $"Not put back: {note}";
            }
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
        var details = new List<string>();
        if (_preview is not null) details.Add("Nothing has moved yet");
        if (back > 0 && sorted > 0) details.Add($"{back:N0} put back");
        if (Left > 0) details.Add($"{Left:N0} {(_preview is null ? "left where they were" : "would stay where they are")}");
        Detail = string.Join(". ", details);
        foreach (var group in Groups) group.UpdateCount();
    }
}

public sealed partial class ResultGroup(string name, bool isFolder, IReadOnlyList<ResultSection> sections) : ObservableObject
{
    public string Name => name;
    public bool IsFolder => isFolder;

    /// <summary>In a preview, true for folders the user already has.</summary>
    public bool IsExisting { get; set; }

    /// <summary>Why the user should check what was put in this folder, or empty.</summary>
    public string Warning { get; set; } = "";
    public bool NeedsCheck => Warning.Length > 0;

    public IReadOnlyList<ResultSection> Sections => sections;
    public IReadOnlyList<ResultRow> Rows { get; } = sections.SelectMany(s => s.Rows).ToList();

    [ObservableProperty] public partial string Count { get; set; } = "";

    public void UpdateCount()
    {
        var here = Rows.Count(r => !r.IsBack);
        Count = here == 0 ? "All put back" : here == 1 ? "1 file" : $"{here:N0} files";
    }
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
    public string PutBackLabel => $"Put back {name}";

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
