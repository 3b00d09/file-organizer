using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace FileOrganizer.App.ViewModels;

public sealed partial class WorkingViewModel : ObservableObject
{
    private readonly Action _stop;
    private readonly TimeProvider _clock;
    private long _started;
    private TimeSpan? _left;

    public WorkingViewModel(Action stop, TimeProvider? clock = null)
    {
        (_stop, _clock) = (stop, clock ?? TimeProvider.System);
        _started = _clock.GetTimestamp();
        Reading = new Progress<(int Done, int Total)>(p => Show(p.Done, p.Total));
        Moving = new Progress<(int Done, int Total)>(p => ShowMoving(p.Done, p.Total));
    }

    public IProgress<(int Done, int Total)> Reading { get; }
    public IProgress<(int Done, int Total)> Moving { get; }

    [ObservableProperty] public partial string Title { get; set; } = "Getting started";

    /// <summary>How many files have been read, such as "120 of 3,000".</summary>
    [ObservableProperty] public partial string Count { get; set; } = "";

    /// <summary>Such as "About 3 minutes left". Empty if it's too early to say, or nearly done.</summary>
    [ObservableProperty] public partial string TimeLeft { get; set; } = "";
    [ObservableProperty] public partial string Detail { get; set; } = "Nothing has moved yet.";
    [ObservableProperty] public partial int Done { get; set; }
    [ObservableProperty] public partial int Total { get; set; } = 1;

    /// <summary>True while it can't tell how far it is.</summary>
    [ObservableProperty] public partial bool IsUnmeasured { get; set; } = true;
    [ObservableProperty] public partial bool IsMoving { get; set; }
    [ObservableProperty] public partial bool IsStopping { get; set; }

    internal void Show(int done, int total)
    {
        if (IsMoving || IsStopping || done < Done) return; // files are read side by side, so reports can arrive out of order
        if (done == 0) _started = _clock.GetTimestamp();
        Total = Math.Max(1, total);
        Done = done;
        if (done == total)
        {
            // What comes after reading is mostly quick, but not in a folder with very many others.
            (Title, Count, TimeLeft, IsUnmeasured) = ("Choosing folders", "", "", true);
            return;
        }
        IsUnmeasured = false;
        Title = total == 1 ? "Reading 1 file" : $"Reading {total:N0} files";
        Count = $"{done:N0} of {total:N0}";
        UpdateTimeLeft();
    }

    // Some files take much longer than others, so it waits until it has seen enough of them. After that the time only goes
    // up if the guess was far too low, since a number that jumps back and forth says nothing.
    private void UpdateTimeLeft()
    {
        var spent = _clock.GetElapsedTime(_started);
        if (spent < TimeSpan.FromSeconds(5) || Done < 5 || Done < Total / 20) return;
        var left = spent * ((double)(Total - Done) / Done);
        if (_left is null && left < TimeSpan.FromSeconds(10)) return;
        if (_left is { } shown && left > shown && left < shown * 1.5) return;
        _left = left;
        TimeLeft = left.TotalMinutes switch
        {
            < 0.75 => "Less than a minute left",
            < 1.5 => "About a minute left",
            < 60 => $"About {Math.Round(left.TotalMinutes):N0} minutes left",
            _ => "More than an hour left",
        };
    }

    public void StartMoving()
    {
        (IsMoving, IsUnmeasured, Done) = (true, true, 0);
        (Title, Count, TimeLeft) = ("Moving files", "", "");
        Detail = "Each move is saved first, so you can undo it.";
    }

    internal void ShowMoving(int done, int total)
    {
        if (IsStopping) return;
        (Total, Done, IsUnmeasured) = (Math.Max(1, total), done, done == total);
        Title = total == 1 ? "Moving 1 file" : $"Moving {total:N0} files";
        Count = done == total ? "" : $"{done:N0} of {total:N0}";
    }

    [RelayCommand]
    private void Stop()
    {
        IsStopping = true;
        (Title, TimeLeft) = ("Stopping", "");
        Detail = "Finishing the current file.";
        _stop();
    }
}
