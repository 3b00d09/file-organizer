using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FileOrganizer.Storage;

namespace FileOrganizer.App.ViewModels;

public sealed partial class HistoryViewModel(MainViewModel main, IReadOnlyList<Run> runs, TimeProvider? clock = null, IReadOnlySet<long>? toCheck = null) : ObservableObject
{
    // Runs that moved nothing have nothing to show or undo.
    public IReadOnlyList<RunRow> Runs { get; } = runs.Where(r => r.Moved > 0).Reverse()
        .Select(r => new RunRow(main, r, clock, runs.Any(o => o.Moved > 0 && RunRow.NameOf(o.Root) == RunRow.NameOf(r.Root) && !o.Root.Equals(r.Root, StringComparison.OrdinalIgnoreCase))) { NeedsCheck = toCheck?.Contains(r.Id) == true }).ToList();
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

/// <param name="main">Opens the run.</param>
/// <param name="run">The run to show.</param>
/// <param name="clock">What time it is now, for "Today" and "Yesterday".</param>
/// <param name="isShared">True if another folder in the list has the same name, so the name alone doesn't say which one it is.</param>
public sealed partial class RunRow(MainViewModel main, Run run, TimeProvider? clock, bool isShared)
{
    public string Folder => run.Root;
    public string Title => isShared && Path.GetDirectoryName(run.Root) is { } parent ? $"{NameOf(run.Root)} in {parent}" : NameOf(run.Root);
    public string Detail => $"{FriendlyTime.Of(run.Started, clock)}, {(run.Moved == 1 ? "1 file" : $"{run.Moved:N0} files")}";

    public bool IsAllBack => run.Undone == run.Moved;
    public string Status => run.Undone == 0 ? "" : IsAllBack ? "All put back" : $"{run.Undone:N0} put back";

    /// <summary>True if the app wasn't sure about a folder in it, and the files that is about are still moved.</summary>
    public bool NeedsCheck { get; init; }
    public string Label => string.Join(", ", new[] { Title, Detail, NeedsCheck ? "please check" : "", Status }.Where(t => t.Length > 0));

    [RelayCommand]
    private Task Open() => main.OpenRun(run.Id);

    // A whole drive has no name of its own.
    internal static string NameOf(string root) => Path.GetFileName(root) is { Length: > 0 } name ? name : root;
}

public static class FriendlyTime
{
    /// <summary>Such as "Today at 13:47", "Yesterday at 09:05", or "3 May at 18:30". Other years are added.</summary>
    public static string Of(DateTime time, TimeProvider? clock = null)
    {
        clock ??= TimeProvider.System;
        var now = clock.GetLocalNow();
        var then = TimeZoneInfo.ConvertTime(new DateTimeOffset(time), clock.LocalTimeZone);
        var day = (now.Date - then.Date).Days switch
        {
            0 => "Today",
            1 => "Yesterday",
            _ => then.ToString(then.Year == now.Year ? "d MMMM" : "d MMMM yyyy"),
        };
        return $"{day} at {then:HH:mm}";
    }
}
