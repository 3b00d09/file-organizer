using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace FileOrganizer.App.ViewModels;

public sealed partial class WorkingViewModel : ObservableObject
{
    private readonly Action _stop;

    public WorkingViewModel(Action stop)
    {
        _stop = stop;
        Reading = new Progress<(int Done, int Total)>(p =>
        {
            if (IsMoving || IsStopping) return;
            Total = Math.Max(1, p.Total);
            if (p.Done < Done) return; // files are read side by side, so reports can arrive out of order
            Done = p.Done;
            Title = $"Reading {p.Total:N0} files";
            Detail = $"{p.Done:N0} of {p.Total:N0}. Nothing has moved yet.";
        });
    }

    public IProgress<(int Done, int Total)> Reading { get; }

    [ObservableProperty] public partial string Title { get; set; } = "Getting started";
    [ObservableProperty] public partial string Detail { get; set; } = "Nothing has moved yet.";
    [ObservableProperty] public partial int Done { get; set; }
    [ObservableProperty] public partial int Total { get; set; } = 1;
    [ObservableProperty] public partial bool IsMoving { get; set; }
    [ObservableProperty] public partial bool IsStopping { get; set; }

    public void StartMoving()
    {
        IsMoving = true;
        Title = "Moving files";
        Detail = "Each move is saved first, so you can undo it.";
    }

    [RelayCommand]
    private void Stop()
    {
        IsStopping = true;
        Title = "Stopping";
        Detail = "Finishing the current file.";
        _stop();
    }
}
