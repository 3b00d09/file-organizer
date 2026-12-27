using System.Data.Common;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FileOrganizer.Analysis.Windows;
using FileOrganizer.Engine;
using FileOrganizer.Platform;
using FileOrganizer.Storage;

namespace FileOrganizer.App.ViewModels;

/// <summary>What the screens need from the real window.</summary>
public interface IFolderAccess
{
    Task<string?> PickFolder(string start);
    Task OpenFolder(string folder);
}

/// <summary>Switches between the screens and runs the slow work in the background.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly IFolderAccess _folders;
    private readonly SemaphoreSlim _historyInUse = new(1);
    private CancellationTokenSource? _work;

    public MainViewModel(IFolderAccess folders, string? folder = null)
    {
        _folders = folders;
        Home = new HomeViewModel(this, folder ?? KnownFolders.Downloads());
        Page = Home;
    }

    public HomeViewModel Home { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle), nameof(IsAway))]
    public partial object Page { get; set; }

    public bool IsIdle => Page is not WorkingViewModel;
    public bool IsAway => IsIdle && Page is not HomeViewModel;

    public Task<string?> PickFolder(string start) => _folders.PickFolder(start);
    public Task OpenFolder(string folder) => _folders.OpenFolder(folder);
    public void StopWork() => _work?.Cancel();

    /// <summary>Uses the history in the background. Only one use at a time, so quick clicks wait for each other.</summary>
    public async Task<T> WithHistory<T>(Func<History, Organizer, T> use)
    {
        await _historyInUse.WaitAsync();
        try
        {
            return await Task.Run(() =>
            {
                using var history = AppData.OpenHistory(out var organizer, out _);
                return use(history, organizer);
            });
        }
        finally
        {
            _historyInUse.Release();
        }
    }

    /// <summary>Problems to show to the user, rather than bugs.</summary>
    public static bool CanShow(Exception e) => e is UserError or IOException or UnauthorizedAccessException or DbException;

    [RelayCommand]
    public void GoHome()
    {
        Home.Refresh();
        Page = Home;
    }

    [RelayCommand]
    public async Task ShowHistory()
    {
        try
        {
            Page = new HistoryViewModel(this, AppData.HasHistory ? await WithHistory((history, _) => history.Runs()) : []);
        }
        catch (Exception e) when (CanShow(e))
        {
            ShowError(e.Message);
        }
    }

    /// <summary>Forgets all past runs, then shows the empty list.</summary>
    public async Task ClearHistory()
    {
        try
        {
            await WithHistory((history, _) =>
            {
                history.Clear();
                return true;
            });
        }
        catch (Exception e) when (CanShow(e))
        {
            ShowError(e.Message);
            return;
        }
        await ShowHistory();
    }

    public Task Preview(string folder, Mode mode) => Work(async (working, stop) =>
    {
        var plan = await Task.Run(() => Plan.Create(folder, mode, AppData.KnownCourses(), WindowsPictureReader.TryCreate(), working.Reading, stop), stop);
        return ResultsViewModel.ForPreview(this, plan);
    });

    /// <param name="folder">The folder to organize.</param>
    /// <param name="mode">How careful to be.</param>
    /// <param name="ready">A plan the user has already previewed. Files that changed since are skipped when moving.</param>
    public Task Organize(string folder, Mode mode, Plan? ready = null) => Work(async (working, stop) =>
    {
        AppData.CheckSafeToOrganize(folder);
        var plan = ready ?? await Task.Run(() => Plan.Create(folder, mode, AppData.KnownCourses(), WindowsPictureReader.TryCreate(), working.Reading, stop), stop);
        working.StartMoving();
        return await WithHistory((history, organizer) =>
        {
            var report = plan.Apply(history, organizer, stop);
            return ResultsViewModel.ForFinishedRun(this, plan, report, report.RunId > 0 ? history.Operations(report.RunId) : []);
        });
    });

    public async Task OpenRun(long run)
    {
        try
        {
            Page = await WithHistory((history, _) =>
                ResultsViewModel.ForPastRun(this, history.Runs().First(r => r.Id == run), history.Operations(run)));
        }
        catch (Exception e) when (CanShow(e))
        {
            ShowError(e.Message);
        }
    }

    private async Task Work(Func<WorkingViewModel, CancellationToken, Task<object>> work)
    {
        if (_work is not null) return;
        using var stop = _work = new CancellationTokenSource();
        var working = new WorkingViewModel(stop.Cancel);
        Page = working;
        try
        {
            Page = await work(working, stop.Token);
        }
        catch (OperationCanceledException)
        {
            GoHome();
        }
        catch (Exception e) when (CanShow(e))
        {
            ShowError(e.Message);
        }
        finally
        {
            _work = null;
        }
    }

    private void ShowError(string message)
    {
        GoHome();
        Home.Error = message;
    }
}
