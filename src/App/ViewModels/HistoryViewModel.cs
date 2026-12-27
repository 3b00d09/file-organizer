using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FileOrganizer.Storage;

namespace FileOrganizer.App.ViewModels;

public sealed partial class HistoryViewModel(MainViewModel main, IReadOnlyList<Run> runs) : ObservableObject
{
    // Runs that moved nothing have nothing to show or undo.
    public IReadOnlyList<RunRow> Runs { get; } = runs.Where(r => r.Moved > 0).Reverse().Select(r => new RunRow(main, r)).ToList();
    public bool IsEmpty => Runs.Count == 0;

    /// <summary>True while asking whether to really clear the history.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanClear))]
    public partial bool IsConfirming { get; set; }

    public bool CanClear => !IsEmpty && !IsConfirming;

    public string ClearWarning { get; } = "Your files stay where they are. " + runs.Sum(r => r.Moved - r.Undone) switch
    {
        0 => "Everything has already been put back, so there is nothing left to undo.",
        1 => "1 sorted file can no longer be put back with undo.",
        var files => $"{files:N0} sorted files can no longer be put back with undo.",
    };

    [RelayCommand]
    private void AskToClear() => IsConfirming = true;

    [RelayCommand]
    private void KeepHistory() => IsConfirming = false;

    [RelayCommand]
    private Task Clear() => main.ClearHistory();
}

public sealed partial class RunRow(MainViewModel main, Run run)
{
    public string Title => $"{Path.GetFileName(run.Root)}, {run.Started.ToLocalTime():d MMMM yyyy 'at' HH:mm}";

    public string Detail => run.Undone == 0 ? $"{Count(run.Moved)} sorted"
        : run.Undone == run.Moved ? $"{Count(run.Moved)} sorted, then all put back"
        : $"{Count(run.Moved)} sorted, {run.Undone:N0} put back";

    [RelayCommand]
    private Task Open() => main.OpenRun(run.Id);

    private static string Count(int files) => files == 1 ? "1 file" : $"{files:N0} files";
}
