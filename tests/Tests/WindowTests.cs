using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.VisualTree;
using FileOrganizer.App;
using FileOrganizer.App.ViewModels;
using FileOrganizer.Engine;

namespace FileOrganizer.Tests;

/// <summary>Set up before any test runs, so no test can ever open the real history.</summary>
internal static class ThrowawayHistory
{
    public static readonly string Folder = Directory.CreateTempSubdirectory("organizer-data-").FullName;

    [ModuleInitializer]
    internal static void Use() => Environment.SetEnvironmentVariable("FILE_ORGANIZER_DATA", Folder);
}

/// <summary>Clicks through the real window, off screen, on made-up files in a temporary folder.</summary>
public sealed class WindowTests : IDisposable, IFolderAccess
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(WindowTests));
    private readonly string _folder = Directory.CreateTempSubdirectory("Messy-").FullName;
    private readonly string? _shots = Environment.GetEnvironmentVariable("SHOTS");
    private Window _window = null!;

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App.App>()
        .UseSkia().UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    public WindowTests()
    {
        Assert.Equal(ThrowawayHistory.Folder, AppData.Folder);
        Add("Acme invoice.txt", "Invoice number, bill to, amount due, subtotal");
        Add("Example Energy invoice with a very long name that goes on and on to see how the window copes with it.txt", "Invoice number, bill to, amount due, subtotal");
        Add("Example bank.txt", "Bank statement. Opening balance. Closing balance. Sort code 00-00-00, account number 00000000");
        Add("Identity Card.jpg", "x");
        Add("picture.jpg", "x");
        Add("clip.mp4", "x");
        Add("stuff.zip", "x");
        Add("App Setup.exe", "MZ .... Nullsoft Install System");
        Add("bread.py", "import flour\nprint(1)");
        Add("things.txt", "Hello there");
        Add("example logins.txt", "password: hunter2-example");
    }

    public void Dispose() => Directory.Delete(_folder, true);

    Task<string?> IFolderAccess.PickFolder(string start) => Task.FromResult<string?>(_folder);
    Task IFolderAccess.OpenFolder(string folder) => Task.CompletedTask;

    private void Add(string name, string text) => File.WriteAllText(Path.Combine(_folder, name), text);

    private string Snapshot() => string.Join('\n', Directory.GetFileSystemEntries(_folder, "*", SearchOption.AllDirectories)
        .Order(StringComparer.Ordinal).Select(p => File.Exists(p) ? $"{p}={File.ReadAllText(p)}" : p));

    private Task Run(Func<MainViewModel, Task> test) => Session.Dispatch(async () =>
    {
        var window = new MainWindow();
        _window = window;
        var main = new MainViewModel(this, _folder);
        window.DataContext = main;
        window.Show();
        await test(main);
        window.Close();
        return true;
    }, CancellationToken.None);

    private static async Task Until(Func<bool> ready, string what)
    {
        for (var i = 0; i < 500 && !ready(); i++) await Task.Delay(10);
        Assert.True(ready(), "Timed out waiting for " + what);
        await Task.Delay(30);
    }

    private IEnumerable<T> Shown<T>() where T : Control => _window.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);

    private void Click(Control control)
    {
        _window.UpdateLayout();
        control.BringIntoView();
        _window.UpdateLayout();
        var at = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), _window)!.Value;
        _window.MouseDown(at, MouseButton.Left);
        _window.MouseUp(at, MouseButton.Left);
    }

    private void Click(string label) => Click(Shown<ContentControl>().First(c => c is Button or RadioButton && c.Content as string == label));

    private async Task Shot(string name)
    {
        if (_shots is null) return;
        await Task.Delay(400);
        _window.CaptureRenderedFrame()!.Save(Path.Combine(_shots, name + ".png"), new PngBitmapEncoderOptions());
    }

    [Fact]
    public Task Preview_then_organize_then_put_back_one_then_undo_everything() => Run(async main =>
    {
        Directory.CreateDirectory(Path.Combine(_folder, "Finance"));
        var before = Snapshot();
        await Shot("1-start");
        Click("Preview first");
        await Until(() => main.Page is ResultsViewModel, "the preview");
        Assert.Equal(before, Snapshot());
        Assert.Equal(["Finance"], ((ResultsViewModel)main.Page).Groups.Where(g => g.IsExisting).Select(g => g.Name));
        Assert.StartsWith("5 files would be sorted", ((ResultsViewModel)main.Page).Headline);
        await Shot("2-preview");

        Click("Organize");
        await Until(() => main.Page is ResultsViewModel { CanUndo: true }, "the results");
        var results = (ResultsViewModel)main.Page;
        Assert.Equal("5 files sorted", results.Headline);
        Assert.True(File.Exists(Path.Combine(_folder, "example logins.txt")));
        Assert.False(File.Exists(Path.Combine(_folder, "Acme invoice.txt")));

        Shown<Expander>().First(e => ((ResultGroup)e.DataContext!).Name == "Finance").IsExpanded = true;
        await Until(() => Shown<Button>().Any(b => b.Content as string == "Put back"), "the files in Finance");
        await Shot("3-results");

        // Two quick clicks must both work.
        var buttons = Shown<Button>().Where(b => b.Content as string == "Put back").Take(2).ToList();
        foreach (var button in buttons) Click(button);
        await Until(() => results.Headline == "3 files sorted", "two files to be put back");
        Assert.Null(results.Message);
        await Shot("4-put-back");

        Click("History");
        await Until(() => main.Page is HistoryViewModel, "the history");
        await Shot("5-history");
        Click(Shown<Button>().First(b => b.DataContext is RunRow));
        await Until(() => main.Page is ResultsViewModel { CanUndo: true }, "the past run");
        Click("Undo everything");
        await Until(() => ((ResultsViewModel)main.Page).Headline == "Everything was put back", "the undo");
        Assert.Equal(before, Snapshot());
        await Shot("6-undone");
        Click("Back");
        Assert.Same(main.Home, main.Page);
    });

    [Fact]
    public Task Folders_it_is_not_sure_about_are_highlighted() => Run(async main =>
    {
        Directory.CreateDirectory(Path.Combine(_folder, "Finance"));
        File.WriteAllText(Path.Combine(_folder, "Finance", "helper.dll"), "x");
        for (var i = 0; i < 4; i++) File.WriteAllText(Path.Combine(_folder, "Finance", $"note {i}.txt"), "Hello there");
        Add("Pancakes.html", "<p>Hello there</p>");
        Directory.CreateDirectory(Path.Combine(_folder, "Pancakes_files"));

        Click("Organize");
        await Until(() => main.Page is ResultsViewModel { CanUndo: true }, "the results");
        var groups = ((ResultsViewModel)main.Page).Groups;
        Assert.True(groups[0] is { Name: "Finance", NeedsCheck: true });
        Assert.Equal("\"Finance\" might be better left alone: it has files that belong to an app or a game.", groups[0].Warning);
        Assert.DoesNotContain(groups.Skip(1), g => g.NeedsCheck);
        Assert.Contains(Shown<TextBlock>(), t => t.Text == "Please check");
        Shown<Expander>().First().IsExpanded = true;
        await Until(() => Shown<TextBlock>().Any(t => t.Text == groups[0].Warning), "the reason");
        await Shot("12-please-check");
    });

    [Fact]
    public Task Clearing_the_history_asks_first_and_leaves_files_alone() => Run(async main =>
    {
        Click("Organize");
        await Until(() => main.Page is ResultsViewModel { CanUndo: true }, "the results");
        var sorted = Snapshot();
        Click("History");
        await Until(() => main.Page is HistoryViewModel { IsEmpty: false }, "the history");
        Click("Clear history");
        await Until(() => Shown<Button>().Any(b => b.Content as string == "Keep it"), "the question");
        Assert.Contains("can no longer be put back", ((HistoryViewModel)main.Page).ClearWarning);
        await Shot("10-clear");
        Click("Keep it");
        await Until(() => Shown<Button>().Any(b => b.Content as string == "Clear history"), "the button to return");
        Assert.NotEmpty(((HistoryViewModel)main.Page).Runs);

        Click("Clear history");
        await Until(() => Shown<Button>().Any(b => b.Content as string == "Yes, clear it"), "the question again");
        Click("Yes, clear it");
        await Until(() => main.Page is HistoryViewModel { IsEmpty: true }, "the empty history");
        Assert.DoesNotContain(Shown<Button>(), b => b.Content as string == "Clear history");
        Assert.Equal(sorted, Snapshot());
        await Shot("11-cleared");
    });

    [Fact]
    public Task A_file_edited_after_the_move_is_kept_and_explained() => Run(async main =>
    {
        Click("Organize");
        await Until(() => main.Page is ResultsViewModel { CanUndo: true }, "the results");
        var moved = Directory.GetFiles(_folder, "Acme invoice.txt", SearchOption.AllDirectories).Single();
        File.WriteAllText(moved, "my edited invoice");
        Click("Undo everything");
        await Until(() => ((ResultsViewModel)main.Page).Message is not null, "the problem to be shown");
        Assert.Contains("Acme invoice.txt wasn't put back", ((ResultsViewModel)main.Page).Message);
        Assert.Equal("my edited invoice", File.ReadAllText(moved));
        await Shot("7-problem");
    });

    [Fact]
    public Task Modes_can_be_picked_and_unsafe_folders_are_refused() => Run(async main =>
    {
        Click("Aggressive");
        Assert.Equal(Mode.Aggressive, main.Home.Mode);
        Click("Conservative");
        Assert.Equal(Mode.Conservative, main.Home.Mode);
        _window.RequestedThemeVariant = ThemeVariant.Dark;
        (_window.Width, _window.Height) = (520, 460);
        await Shot("8-dark-small");

        main.Home.Folder = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        Click("Organize");
        await Until(() => main.Home.Error is not null && main.Page == main.Home, "the refusal");
        await Shot("9-refused");
        Click("Change folder");
        await Until(() => main.Home.Error is null, "the new folder");
        Assert.Equal(_folder, main.Home.Folder);
    });
}
