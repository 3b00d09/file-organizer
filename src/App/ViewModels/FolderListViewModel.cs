using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FileOrganizer.Engine;
using FileOrganizer.Platform;

namespace FileOrganizer.App.ViewModels;

/// <summary>
/// The folders inside the chosen one, which open to show their own. They are kept as one flat list, and a level is
/// only read when it is opened, so that large and deep folders stay fast. Ticked folders are only remembered until
/// another folder is chosen, or this one is organized.
/// </summary>
public sealed partial class FolderListViewModel(MainViewModel main) : ObservableObject
{
    private HashSet<string> _ignored = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _ticked = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _unsure = new(StringComparer.OrdinalIgnoreCase); // also ones that aren't shown at the moment
    private readonly Dictionary<string, Task<bool>> _saving = new(StringComparer.OrdinalIgnoreCase);
    private string? _root;
    private int _load, _choices;
    private CancellationTokenSource? _count;

    public ObservableCollection<FolderRow> Rows { get; } = [];

    [ObservableProperty] public partial bool HasRows { get; set; }

    /// <summary>True once it is known that there are no folders.</summary>
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial string? Error { get; set; }
    [ObservableProperty] public partial string? Note { get; set; }

    /// <summary>True if any folder is ticked, also one that isn't shown at the moment.</summary>
    [ObservableProperty] public partial bool HasTicks { get; set; }
    [ObservableProperty] public partial string TickedText { get; set; } = "";

    /// <summary>Full paths of the folders the user ticked. Everything in them counts too.</summary>
    public IReadOnlyList<string> Ticked => [.. _ticked];

    /// <summary>The ticked folders that it isn't sure about.</summary>
    public IReadOnlyList<string> DoubtfulTicks => [.. _ticked.Where(_unsure.Contains)];

    /// <summary>How many files there are in the ticked folders, once <see cref="Counting"/> is done.</summary>
    public int FilesInside { get; private set; }

    /// <summary>Done once the files in the ticked folders have been counted.</summary>
    public Task Counting { get; private set; } = Task.CompletedTask;

    /// <summary>Told when the files that would be sorted may be different ones than before.</summary>
    public event Action? Changed;

    /// <summary>Reads the folders again. Ones that were open are opened again, if it is still the same chosen folder.</summary>
    public async Task Load(string? root)
    {
        var load = ++_load;
        (Error, Note) = (null, null);
        if (root is null || _root != root)
        {
            Show([]);
            _root = root;
            ClearTicks();
        }
        if (root is null) return;
        try
        {
            // The old list can still be used while this reads, so it reads again if something was opened or ignored meanwhile.
            HashSet<string> open;
            List<FolderRow> rows;
            do
            {
                open = OpenFolders();
                rows = await Task.Run(() => Read(root, null, open));
                if (load != _load) return;
            } while (!open.SetEquals(OpenFolders()));
            IgnoredFolders ignored;
            List<string> gone;
            int choices;
            do
            {
                choices = _choices;
                var saved = (await main.Saved()).Ignored;
                var ticked = Ticked;
                (ignored, gone) = await Task.Run(() => (new IgnoredFolders(root, saved), ticked.Where(f => !CanStillTick(root, f)).ToList()));
                if (load != _load) return;
            } while (choices != _choices);
            _ignored = new(ignored.Paths, StringComparer.OrdinalIgnoreCase);
            _ticked.ExceptWith(gone);
            foreach (var folder in _ignored) Untick(folder);
            if (ignored.Above is { } above)
                Note = (above.Length < root.Length ? $"This folder is inside \"{Path.GetFileName(above)}\", which you chose to ignore." : "You chose to ignore this folder.")
                    + " Its loose files are still sorted if you organize it here.";
            if (!open.SetEquals(OpenFolders()))
            {
                await Load(root);
                return;
            }
            // Rows that are still right are kept, so that a click at this moment isn't lost and the list doesn't jump.
            if (!Rows.Select(r => r.Folder).SequenceEqual(rows.Select(r => r.Folder))) Show(rows);
            IsEmpty = rows.Count == 0;
            ChoicesChanged();
        }
        catch (Exception e) when (MainViewModel.CanShow(e))
        {
            if (load == _load) Error = e.Message;
        }
    }

    private HashSet<string> OpenFolders() => Rows.Where(r => r.IsOpen).Select(r => r.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);

    internal bool IsIgnoredItself(FolderRow row) => _ignored.Contains(row.Path);
    internal bool IsTickedItself(FolderRow row) => _ticked.Contains(row.Path);
    internal bool HasTicksBelow(FolderRow row) => _ticked.Any(f => f.Length > row.Path.Length && IsAtOrBelow(f, row.Path));

    private static bool IsAtOrBelow(string path, string folder) =>
        path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && (path.Length == folder.Length || path[folder.Length] == Path.DirectorySeparatorChar);

    // A folder that was deleted, or that turned into something to leave alone, has no box to untick any more.
    private static bool CanStillTick(string root, string folder) => Directory.Exists(folder) && FolderCheck.Within(root, folder).Care != Care.Protected;

    private void Untick(string folder) => _ticked.RemoveWhere(f => IsAtOrBelow(f, folder));

    /// <summary>Ticks a folder or unticks it. This is never saved.</summary>
    internal void ToggleTicked(FolderRow row)
    {
        if (!row.CanTick || row.IsCoveredAbove) return;
        if (!_ticked.Remove(row.Path)) _ticked.Add(row.Path);
        ChoicesChanged();
    }

    /// <summary>Unticks everything.</summary>
    public void ClearTicks()
    {
        _ticked.Clear();
        ChoicesChanged();
    }

    private void ChoicesChanged()
    {
        foreach (var row in Rows)
        {
            row.ChoicesChanged();
            if (row.IsUnsure) _unsure.Add(row.Path);
            else _unsure.Remove(row.Path);
        }
        _count?.Cancel();
        HasTicks = _ticked.Count > 0;
        FilesInside = 0;
        if (HasTicks && _root is { } root)
        {
            _count = new();
            Counting = Count(root, Ticked, [.. _ignored], _count.Token);
        }
        else (TickedText, Counting) = ("", Task.CompletedTask);
        Changed?.Invoke();
    }

    private async Task Count(string root, IReadOnlyList<string> ticked, IReadOnlyList<string> ignored, CancellationToken stop)
    {
        var folders = ticked.Count == 1 ? "1 folder ticked" : $"{ticked.Count:N0} folders ticked";
        TickedText = $"{folders}. Counting the files inside...";
        try
        {
            var files = await Task.Run(() => InsideFolders.Find(root, ticked, ignored, stop).Files, stop);
            if (stop.IsCancellationRequested) return; // something else was ticked meanwhile
            FilesInside = files;
            TickedText = files switch
            {
                0 => $"{folders}, but there is nothing to sort inside",
                1 => $"{folders}, with 1 file inside",
                _ => $"{folders}, with {files:N0} files inside",
            };
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (MainViewModel.CanShow(e))
        {
            if (!stop.IsCancellationRequested) TickedText = $"{folders}. The files inside couldn't be counted.";
        }
    }

    /// <summary>Opens or closes a folder.</summary>
    internal async Task Toggle(FolderRow row)
    {
        if (!row.CanOpen) return;
        row.IsOpen = !row.IsOpen;
        if (!row.IsOpen)
        {
            var at = Rows.IndexOf(row) + 1;
            while (at > 0 && at < Rows.Count && Rows[at].Depth > row.Depth) Rows.RemoveAt(at);
            return;
        }
        if (_root is not { } root) return;
        var load = _load;
        var rows = await Task.Run(() => Read(root, row, new HashSet<string>()));
        var index = Rows.IndexOf(row);
        // It may have been closed again, or opened twice, while its folders were being read.
        if (load != _load || !row.IsOpen || index < 0 || (index + 1 < Rows.Count && Rows[index + 1].Depth > row.Depth)) return;
        foreach (var child in rows) Rows.Insert(++index, child);
    }

    /// <summary>Ignores a folder or stops ignoring it, and remembers that.</summary>
    internal async Task ToggleIgnored(FolderRow row)
    {
        if (_saving.ContainsKey(row.Path)) return;
        Error = null;
        var saving = Save(row, !_ignored.Contains(row.Path));
        _saving[row.Path] = saving;
        await saving;
        _saving.Remove(row.Path);
    }

    /// <summary>Waits for choices that are still being saved. False if one couldn't be, so nothing should be sorted yet.</summary>
    internal async Task<bool> ChoicesAreSaved() => (await Task.WhenAll(_saving.Values)).All(saved => saved);

    private async Task<bool> Save(FolderRow row, bool ignore)
    {
        Mark(row, ignore);
        try
        {
            await main.WithHistory((history, _) =>
            {
                history.SetIgnored(row.Path, ignore);
                return true;
            });
            return true;
        }
        catch (Exception e) when (MainViewModel.CanShow(e))
        {
            Mark(row, !ignore); // it wasn't saved, so the list must not say that it was
            Error = e.Message;
            return false;
        }
    }

    private void Mark(FolderRow row, bool ignored)
    {
        if (ignored)
        {
            _ignored.Add(row.Path);
            Untick(row.Path);
        }
        else _ignored.Remove(row.Path);
        _choices++;
        ChoicesChanged();
    }

    private List<FolderRow> Read(string root, FolderRow? parent, IReadOnlySet<string> open)
    {
        var rows = new List<FolderRow>();
        foreach (var folder in SubFolders.In(root, parent?.Path ?? root))
        {
            var row = new FolderRow(this, folder, parent);
            rows.Add(row);
            if (!row.CanOpen || !open.Contains(row.Path)) continue;
            row.IsOpen = true;
            rows.AddRange(Read(root, row, open));
        }
        return rows;
    }

    private void Show(IReadOnlyList<FolderRow> rows)
    {
        Rows.Clear();
        foreach (var row in rows) Rows.Add(row);
        HasRows = rows.Count > 0;
        IsEmpty = false;
    }
}

/// <summary>One folder in the list.</summary>
public sealed partial class FolderRow(FolderListViewModel list, SubFolder folder, FolderRow? parent) : ObservableObject
{
    private const int MaxIndent = 5; // deeper folders stay at this indent, so that their names still fit

    internal SubFolder Folder => folder;
    public string Path => folder.Path;
    public string Name => folder.Name;
    public int Depth { get; } = parent is null ? 0 : parent.Depth + 1;
    public double Indent => Math.Min(Depth, MaxIndent) * 16;

    /// <summary>Games, apps, and projects, which are always left alone.</summary>
    public bool IsProtected => folder.Care == Care.Protected;
    public bool IsUnsure => folder.Care == Care.Unsure && !IsIgnored;
    public bool CanOpen => folder.HasSubfolders && !IsProtected;

    [ObservableProperty] public partial bool IsOpen { get; set; }

    public bool IsIgnoredItself => list.IsIgnoredItself(this);

    /// <summary>True if a folder that it is in is ignored, which can only be changed there.</summary>
    public bool IsIgnoredAbove => parent is not null && parent.IsIgnored;
    public bool IsIgnored => IsIgnoredItself || IsIgnoredAbove;

    public bool CanIgnore => !IsProtected && !IsIgnoredAbove;
    public string IgnoreText => IsIgnoredItself ? "Stop ignoring" : "Ignore";
    public string IgnoreLabel => $"{(IsIgnoredItself ? "Stop ignoring" : "Ignore folder")}: {Name}";
    public string? FixedText => IsProtected ? "Protected" : IsIgnoredAbove ? "Ignored too" : null;
    public string? Reason => IsProtected ? $"Left alone because {folder.Reason}" : IsUnsure ? char.ToUpperInvariant(folder.Reason[0]) + folder.Reason[1..] : null;
    public double NameOpacity => IsIgnored || IsProtected ? 0.65 : 1;

    public bool CanTick => !folder.FilesStay && !IsProtected && !IsIgnored;

    /// <summary>True if its files would be sorted, because it or a folder that it is in is ticked.</summary>
    public bool IsCovered => CanTick && (list.IsTickedItself(this) || IsCoveredAbove);

    /// <summary>True if a tick on a folder that it is in counts for this one too. If it isn't sure about a folder, that needs its own tick.</summary>
    public bool IsCoveredAbove => folder.Care != Care.Unsure && parent is { IsCovered: true };

    /// <summary>Null, which shows a dash, if only folders inside it are ticked.</summary>
    public bool? Tick => IsCovered ? true : list.HasTicksBelow(this) ? null : false;
    public string TickLabel => IsCoveredAbove ? $"Sort inside: {Name}, already ticked with the folder it is in" : $"Sort inside: {Name}";
    public string? TickHint => IsCoveredAbove ? "The folder it is in is ticked, so this one is sorted too." : null;

    private static readonly string[] DependOnChoices =
    [
        nameof(IsUnsure), nameof(IsIgnoredItself), nameof(IsIgnoredAbove), nameof(IsIgnored), nameof(CanIgnore), nameof(IgnoreText), nameof(IgnoreLabel), nameof(FixedText),
        nameof(Reason), nameof(NameOpacity), nameof(CanTick), nameof(IsCovered), nameof(IsCoveredAbove), nameof(Tick), nameof(TickLabel), nameof(TickHint),
    ];

    internal void ChoicesChanged()
    {
        foreach (var name in DependOnChoices) OnPropertyChanged(name);
    }

    // A command that can't run twice at once turns its button off meanwhile, and the keyboard would lose its place.
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task Toggle() => list.Toggle(this);

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ToggleIgnored() => list.ToggleIgnored(this);

    [RelayCommand]
    private void ToggleTicked() => list.ToggleTicked(this);
}
