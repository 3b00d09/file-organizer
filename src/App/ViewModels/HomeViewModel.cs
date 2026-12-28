using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FileOrganizer.Analysis.Windows;
using FileOrganizer.Engine;
using FileOrganizer.Platform;

namespace FileOrganizer.App.ViewModels;

/// <summary>A folder that can be chosen with one click.</summary>
public sealed record QuickPlace(string Name, string Path, IRelayCommand Choose);

public sealed partial class HomeViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private readonly IReadOnlyList<QuickPlace> _places;
    private int _loose;

    /// <summary>Finds the folders that most people want to sort. Tests replace it, so that they never see the real ones.</summary>
    public static Func<IReadOnlyList<(string Name, string Path)>> FindPlaces { get; set; } = () =>
    [
        ("Downloads", KnownFolders.Downloads()),
        ("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)),
        ("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
    ];

    public HomeViewModel(MainViewModel main, string folder)
    {
        _main = main;
        Folders = new(main);
        Folders.Changed += () =>
        {
            IsAsking = false; // the number in the question may be wrong now
            OnPropertyChanged(nameof(TickNote));
        };
        Folders.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName is nameof(Folders.HasRows) or nameof(Folders.IsEmpty)) ContentsChanged();
        };
        _places = [.. FindPlaces().Where(p => Directory.Exists(p.Path)).Select(p => new QuickPlace(p.Name, p.Path, new RelayCommand(() => Choose(p.Path))))];
        Folder = folder;
        Refresh();
    }

    public FolderListViewModel Folders { get; }

    /// <summary>Done once the list of folders is up to date.</summary>
    public Task Loading { get; private set; } = Task.CompletedTask;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FolderName), nameof(Places), nameof(HasPlaces))]
    public partial string Folder { get; set; }

    [ObservableProperty] public partial string FileCount { get; set; } = "";
    [ObservableProperty] public partial string? Note { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StopText))]
    public partial string? Error { get; set; }

    /// <summary>Why the folder that was just picked or dropped isn't used. The one before it stays chosen.</summary>
    [ObservableProperty] public partial string? ChoiceError { get; set; }

    /// <summary>True if the chosen folder can't be organized at all.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStart), nameof(StopTitle), nameof(StopText))]
    public partial bool IsRefused { get; set; }

    /// <summary>False if the folder is refused, or has nothing in it to sort.</summary>
    public bool CanStart => !IsRefused && !(_loose == 0 && Folders.IsEmpty);
    public string StopTitle => IsRefused ? "This folder can't be organized" : "Nothing to sort here";
    public string? StopText => Error ?? "It has no loose files and no folders.";

    /// <summary>What can still be done if there are no loose files.</summary>
    public string? LooseHint => _loose == 0 && Folders.HasRows ? "You can still tick a folder below, to sort the files inside it." : null;

    /// <summary>The usual folders, except the chosen one.</summary>
    public IEnumerable<QuickPlace> Places => _places.Where(p => !p.Path.Equals(Folder, StringComparison.OrdinalIgnoreCase));
    public bool HasPlaces => Places.Any();

    /// <summary>True while asking whether to really read this many files.</summary>
    [ObservableProperty] public partial bool IsAsking { get; set; }
    [ObservableProperty] public partial string Question { get; set; } = "";

    /// <summary>True while the preview waits for the files to be counted.</summary>
    [ObservableProperty] public partial bool IsWaiting { get; set; }

    /// <summary>It asks before a preview that reads more files than this.</summary>
    public int ManyFiles { get; set; } = 10_000;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConservative), nameof(IsBalanced), nameof(IsAggressive), nameof(TickNote))]
    public partial Mode Mode { get; set; } = Mode.Balanced;

    public string FolderName => NameOf(Folder);

    private static string NameOf(string path) => Path.GetFileName(Path.TrimEndingDirectorySeparator(path)) is { Length: > 0 } name ? name : path;

    public bool IsConservative { get => Mode == Mode.Conservative; set { if (value) Mode = Mode.Conservative; } }
    public bool IsBalanced { get => Mode == Mode.Balanced; set { if (value) Mode = Mode.Balanced; } }
    public bool IsAggressive { get => Mode == Mode.Aggressive; set { if (value) Mode = Mode.Aggressive; } }

    /// <summary>What to look out for with the folders that are ticked now.</summary>
    public string? TickNote
    {
        get
        {
            if (!Folders.HasTicks) return null;
            var notes = new List<string>();
            if (Folders.DoubtfulTicks is { Count: > 0 } doubtful)
                notes.Add($"An app might need the files in {(doubtful.Count == 1 ? $"\"{NameOf(doubtful[0])}\"" : $"{doubtful.Count:N0} of the ticked folders")}.");
            if (IsAggressive) notes.Add("Aggressive also takes files out of folders you named on purpose, if their topic is clear.");
            return notes.Count > 0 ? string.Join(' ', notes) : null;
        }
    }

    /// <summary>Counts the files again and checks that the folder can be organized.</summary>
    public void Refresh()
    {
        (Error, ChoiceError, Note, FileCount, IsAsking, _loose) = (null, null, null, "", false, 0);
        try
        {
            AppData.CheckSafeToOrganize(Folder);
            _loose = Plan.LooseFiles(Folder, out _).Count;
            FileCount = _loose switch { 0 => "No loose files to sort", 1 => "1 loose file", _ => $"{_loose:N0} loose files" };
            if (AppData.IsSyncedByOneDrive(Folder)) Note = "OneDrive syncs this folder, so moves will also show up on your other devices.";
        }
        catch (Exception e) when (e is UserError or IOException or UnauthorizedAccessException)
        {
            Error = e.Message;
        }
        IsRefused = Error is not null;
        ContentsChanged();
        Loading = Folders.Load(IsRefused ? null : Folder);
    }

    private void ContentsChanged()
    {
        OnPropertyChanged(nameof(CanStart));
        OnPropertyChanged(nameof(LooseHint));
    }

    [RelayCommand]
    private void CheckAgain() => Refresh();

    /// <summary>Shown only when the picture model is missing or can't start on this PC.</summary>
    public string? PictureNote { get; } = WindowsPictureReader.CanRecognize
        ? null : "Recognizing pictures isn't available on this PC, so they are only sorted by their text and type.";

    [RelayCommand]
    private async Task ChangeFolder()
    {
        if (await _main.PickFolder(Folder) is { } picked) Choose(picked);
    }

    /// <summary>Switches to a folder. If it can't be organized, it says why and keeps the one that was chosen.</summary>
    private void Choose(string picked)
    {
        var folder = Path.TrimEndingDirectorySeparator(picked);
        if (!IsRefused)
        {
            try
            {
                AppData.CheckSafeToOrganize(folder);
            }
            catch (Exception e) when (e is UserError or IOException or UnauthorizedAccessException)
            {
                ChoiceError = $"\"{NameOf(folder)}\" wasn't chosen. {e.Message}";
                return;
            }
        }
        Folder = folder;
        Refresh();
    }

    /// <summary>Handles what was dropped on the window.</summary>
    /// <param name="paths">Full paths. Empty if it was something that isn't a file or folder on this PC.</param>
    public void Drop(IReadOnlyList<string> paths)
    {
        if (paths.Count == 1 && Directory.Exists(paths[0])) Choose(paths[0]);
        else ChoiceError = paths.Count switch
        {
            0 => "That can't be used here. Drop a folder from this PC.",
            1 => $"\"{NameOf(paths[0])}\" is a file. Drop the folder it is in.",
            _ => "That was more than one thing. Drop one folder.",
        };
    }

    [RelayCommand]
    private async Task Organize()
    {
        // Files only leave the folders they are in after the user has seen the preview.
        if (Folders.HasTicks) await Preview();
        else if (await Folders.ChoicesAreSaved()) await _main.Organize(Folder, Mode);
    }

    // It can run twice at once, because its button would otherwise be off while it waits, and the keyboard would lose its place.
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task Preview()
    {
        if (Folders.HasTicks)
        {
            IsWaiting = true;
            await FilesAreCounted();
            IsWaiting = false;
            if (_main.Page != this || !Folders.HasTicks) return; // the user did something else meanwhile
            if (Folders.Ticked.FirstOrDefault(f => !Directory.Exists(f)) is { } gone)
            {
                Refresh(); // also unticks it
                Error ??= $"\"{Path.GetFileName(gone)}\" is no longer there, so nothing was read. Check the folders, then try again.";
                return;
            }
            var files = _loose + Folders.FilesInside;
            if (files > ManyFiles)
            {
                (Question, IsAsking) = ($"Read {files:N0} files?", true);
                return;
            }
        }
        await StartPreview();
    }

    [RelayCommand]
    private Task Continue()
    {
        IsAsking = false;
        return StartPreview();
    }

    [RelayCommand]
    private void Cancel() => IsAsking = false;

    private async Task StartPreview()
    {
        if (await Folders.ChoicesAreSaved()) await _main.Preview(Folder, Mode, Folders.Ticked);
    }

    // Another tick, or a list that was still loading, starts a new count.
    private async Task FilesAreCounted()
    {
        Task loading, counting;
        do
        {
            (loading, counting) = (Loading, Folders.Counting);
            await loading;
            await counting;
        } while (loading != Loading || counting != Folders.Counting);
    }
}
