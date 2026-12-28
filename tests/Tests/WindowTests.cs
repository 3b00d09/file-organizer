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
    internal static void Use()
    {
        Environment.SetEnvironmentVariable("FILE_ORGANIZER_DATA", Folder);
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { Directory.Delete(Folder, recursive: true); }
            catch (IOException) { } // still in use
        };
    }
}

/// <summary>Clicks through the real window, off screen, on made-up files in a temporary folder.</summary>
public sealed partial class WindowTests : IDisposable, IFolderAccess
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(WindowTests));
    private readonly string _folder = Directory.CreateTempSubdirectory("Messy-").FullName;
    private readonly string? _shots = Environment.GetEnvironmentVariable("SHOTS");
    private Window _window = null!;
    private string? _picked;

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

    Task<string?> IFolderAccess.PickFolder(string start) => Task.FromResult<string?>(_picked ?? _folder);
    Task IFolderAccess.OpenFolder(string folder) => Task.CompletedTask;

    private void Add(string name, string text) => File.WriteAllText(Path.Combine(_folder, name), text);

    private void AddInside(string folder, string? name = null, string text = "Hello there")
    {
        Directory.CreateDirectory(Path.Combine(_folder, folder));
        if (name is not null) Add(Path.Combine(folder, name), text);
    }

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
        // Long enough for a busy PC. Nothing waits this long unless it is stuck.
        var timer = System.Diagnostics.Stopwatch.StartNew();
        while (!ready() && timer.Elapsed < TimeSpan.FromSeconds(20)) await Task.Delay(10);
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

    private CheckBox Box(string folder) => Shown<CheckBox>().Single(c => c.DataContext is FolderRow r && r.Name == folder);

    // Rows only exist while they are in view.
    private void ScrollTo(MainViewModel main, FolderRow row)
    {
        _window.UpdateLayout();
        var list = Shown<ItemsControl>().First(c => c.ItemsSource == main.Home.Folders.Rows);
        list.FindAncestorOfType<ScrollViewer>()!.BringIntoView();
        _window.UpdateLayout();
        list.ScrollIntoView(row);
        _window.UpdateLayout();
    }

    private async Task Open(MainViewModel main, string folder)
    {
        var row = main.Home.Folders.Rows.First(r => r.Name == folder);
        var shown = main.Home.Folders.Rows.Count;
        ScrollTo(main, row);
        Click(Shown<Button>().First(b => b.Command == row.ToggleCommand));
        await Until(() => main.Home.Folders.Rows.Count > shown, "the folders in " + folder);
    }

    private async Task Preview(MainViewModel main)
    {
        Click("Preview");
        await Until(() => main.Page is ResultsViewModel, "the preview");
    }

    private void Press(Key key, PhysicalKey physical)
    {
        _window.KeyPress(key, RawInputModifiers.None, physical, null);
        _window.KeyRelease(key, RawInputModifiers.None, physical, null);
    }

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
        Assert.Equal(["Finance"], ((ResultsViewModel)main.Page).Groups.Where(g => g is { IsFolder: true, IsNew: false }).Select(g => g.Name));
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
    public Task Folders_open_and_can_be_ignored() => Run(async main =>
    {
        void Make(string path, string? file = null)
        {
            Directory.CreateDirectory(Path.Combine(_folder, path));
            if (file is not null) File.WriteAllText(Path.Combine(_folder, path, file), "x");
        }
        Make(@"Finance\Shared\Older\Oldest");
        Make("Holiday");
        Make("Otter Quest", "UnityPlayer.dll");
        Make("Odds and ends", "part.qqz");
        main.GoHome();
        var list = main.Home.Folders;
        await Until(() => list.Rows.Count == 4, "the folders");
        Assert.Equal(["Finance", "Holiday", "Odds and ends", "Otter Quest"], list.Rows.Select(r => r.Name));
        Assert.True(list.Rows[2] is { IsUnsure: true, CanIgnore: true });
        Assert.True(list.Rows[3] is { IsProtected: true, CanIgnore: false, CanOpen: false });
        Assert.Contains("game", list.Rows[3].Reason);

        // Opens level by level, by clicking the folder itself.
        foreach (var name in new[] { "Finance", "Shared", "Older" })
        {
            var shown = list.Rows.Count;
            Click(Shown<Button>().First(b => b.DataContext is FolderRow r && r.Name == name && b.Command == r.ToggleCommand));
            await Until(() => list.Rows.Count == shown + 1, "the folders in " + name);
        }
        Assert.Equal(["Finance", "Shared", "Older", "Oldest", "Holiday"], list.Rows.Take(5).Select(r => r.Name));
        await Shot("13-folders");

        // Ignoring one covers everything in it, and its files stay out of it.
        Click(Shown<Button>().First(b => b.DataContext is FolderRow { Name: "Finance" } && b.Content as string == "Ignore"));
        Assert.True(list.Rows.Take(4).All(r => r.IsIgnored) && !list.Rows[4].IsIgnored);
        Assert.False(list.Rows[1].CanIgnore);
        await Shot("14-ignored");
        Click("Preview first");
        await Until(() => main.Page is ResultsViewModel, "the preview");
        var groups = ((ResultsViewModel)main.Page).Groups;
        Assert.DoesNotContain(groups, g => g.Name == "Finance");
        Assert.Equal(3, groups.Single(g => g.Name.StartsWith("Belongs in a folder you ignore")).Rows.Count);
        Click("Back");
        await Until(() => list.Rows.Count == 7 && list.Rows[0].IsIgnoredItself, "the same folders, still open and ignored");

        Click("Stop ignoring");
        Assert.DoesNotContain(list.Rows, r => r.IsIgnored);
        Click(Shown<Button>().First(b => b.DataContext is FolderRow { Name: "Finance" } r && b.Command == r.ToggleCommand));
        Assert.Equal(4, list.Rows.Count);
        Click("Preview first");
        await Until(() => main.Page is ResultsViewModel, "the second preview");
        Assert.Contains(((ResultsViewModel)main.Page).Groups, g => g is { Name: "Finance", IsFolder: true });
    });

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public Task Choices_made_while_the_list_reloads_count(bool ignore, bool changed) => Run(async main =>
    {
        var finance = Directory.CreateDirectory(Path.Combine(_folder, "Finance", "Shared")).Parent!.FullName;
        for (var i = 0; i < 800; i++) Directory.CreateDirectory(Path.Combine(_folder, $"Plot {i}"));
        main.GoHome();
        var list = main.Home.Folders;
        await main.Home.Loading;
        Assert.Equal(801, list.Rows.Count);
        if (!ignore) await list.Rows[0].ToggleIgnoredCommand.ExecuteAsync(null);
        var old = list.Rows[0];
        if (changed) Directory.CreateDirectory(Path.Combine(_folder, "Zoo"));
        main.GoHome(); // reads the folders again, while the old list can still be used
        old.ToggleIgnoredCommand.Execute(null);
        old.ToggleCommand.Execute(null);
        await main.Home.Loading;
        await main.WithHistory((_, _) => true);
        Assert.Equal((changed ? 803 : 802, !changed), (list.Rows.Count, ReferenceEquals(list.Rows[0], old))); // still open, and only replaced if needed
        Assert.Equal((ignore, ignore), (list.Rows[0].IsIgnored, (await main.Saved()).Ignored.Contains(finance)));
    });

    [Fact]
    public Task Nothing_is_sorted_if_a_choice_could_not_be_saved() => Run(async main =>
    {
        var finance = Directory.CreateDirectory(Path.Combine(_folder, "Finance")).FullName;
        main.GoHome();
        var list = main.Home.Folders;
        await Until(() => list.Rows.Count == 1, "the folder");
        await main.WithHistory((_, _) => true);
        using (new FileStream(Path.Combine(AppData.Folder, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            Click("Ignore");
            Click("Organize");
            await Until(() => list.Error is not null, "the problem");
        }
        await Task.Delay(100);
        Assert.Same(main.Home, main.Page);
        Assert.False(list.Rows[0].IsIgnored);
        Assert.Empty(Directory.GetFileSystemEntries(finance));
    });

    [Fact]
    public Task The_keyboard_keeps_its_place_and_ignored_choices_are_explained() => Run(async main =>
    {
        var shared = Directory.CreateDirectory(Path.Combine(_folder, "Finance", "Shared")).FullName;
        main.GoHome();
        var list = main.Home.Folders;
        await Until(() => list.Rows.Count == 1, "the folder");
        foreach (var command in new[] { list.Rows[0].ToggleCommand, list.Rows[0].ToggleIgnoredCommand })
        {
            var button = Shown<Button>().First(b => b.Command == command);
            button.Focus(NavigationMethod.Tab);
            _window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            _window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            await main.WithHistory((_, _) => true);
            await Until(() => list.Rows.Count == 2, "the folder inside it");
            Assert.True(button.IsFocused);
        }
        Assert.True(list.Rows[1].IsIgnored);
        main.Home.Folder = shared;
        main.GoHome();
        await Until(() => list.Note is not null, "the note");
        Assert.StartsWith("This folder is inside \"Finance\", which you chose to ignore.", list.Note);
    });

    private const string Invoice = "Invoice number, bill to, amount due, subtotal";

    [Fact]
    public Task Files_in_a_ticked_folder_are_sorted_after_a_preview_and_can_be_put_back() => Run(async main =>
    {
        AddInside(@"Old stuff\New folder", "Birch invoice.txt", Invoice);
        AddInside(@"Old stuff\New folder", "odds.txt");
        AddInside("Holiday", "Cedar invoice.txt", Invoice);
        main.GoHome();
        var list = main.Home.Folders;
        await main.Home.Loading;
        await Until(() => Shown<CheckBox>().Count() == 2, "the folders");
        var before = Snapshot();
        Assert.All(Shown<CheckBox>(), c => Assert.False(c.IsChecked));
        Assert.Contains(Shown<Button>(), b => b.Content as string == "Organize");

        Click(Box("Old stuff"));
        Assert.True(Box("Old stuff").IsChecked);
        await list.Counting;
        Assert.Equal("1 folder ticked, with 2 files inside", list.TickedText);
        await Until(() => Shown<Button>().Any(b => b.Content as string == "Preview"), "the preview button");
        Assert.DoesNotContain(Shown<Button>(), b => b.Content as string is "Organize" or "Preview first");
        await Shot("15-ticked");

        await Preview(main);
        Assert.Equal(before, Snapshot());
        var preview = (ResultsViewModel)main.Page;
        await Until(() => Shown<Button>().Single(b => b.Content as string == "Open folder").IsFocused, "the keyboard's place"); // not on "Organize"
        var row = preview.Groups.Single(g => g.Name == "Finance").Rows.Single(r => r.Name == "Birch invoice.txt");
        Assert.Equal("From \"Old stuff / New folder\"", row.FromText);
        Assert.False(preview.Groups.Single(g => g.Name == "Finance").Rows.Single(r => r.Name == "Acme invoice.txt").HasFrom);
        var stays = preview.Groups[^1];
        Assert.Equal(("Files that stay in your folders", "1 file"), (stays.Name, stays.Count));
        Assert.Equal(("odds.txt", "In \"Old stuff / New folder\""), (stays.Rows[0].Name, stays.Rows[0].FromText));
        Assert.Equal(("Preview", "Nothing has moved yet", "6 loose files and 1 file in folders would stay"), (preview.State, preview.StateNote, preview.Detail));
        Assert.DoesNotContain(preview.Groups.SelectMany(g => g.Rows), r => r.Name == "Cedar invoice.txt");

        // The tick is still there after going back.
        Click("Back");
        await main.Home.Loading;
        Assert.True(Box("Old stuff").IsChecked);
        await Preview(main);
        Click("Organize");
        await Until(() => main.Page is ResultsViewModel { CanUndo: true }, "the results");
        var moved = Path.Combine(_folder, "Old stuff", "New folder", "Birch invoice.txt");
        Assert.False(File.Exists(moved));
        Assert.False(list.HasTicks);
        foreach (var group in Shown<Expander>().Where(e => ((ResultGroup)e.DataContext!).Name is "Finance" or "Files that stay in your folders")) group.IsExpanded = true;
        await Until(() => Shown<TextBlock>().Any(t => t.Text == "From \"Old stuff / New folder\""), "where the file is from");
        await Shot("16-moved-from");

        // A past run says it too, and puts the file back where it was.
        Click("History");
        await Until(() => main.Page is HistoryViewModel, "the history");
        Click(Shown<Button>().First(b => b.DataContext is RunRow));
        await Until(() => main.Page is ResultsViewModel { CanUndo: true }, "the past run");
        var past = ((ResultsViewModel)main.Page).Groups.Single(g => g.Name == "Finance").Rows;
        Assert.Equal(["From \"Old stuff / New folder\""], past.Where(r => r.HasFrom).Select(r => r.FromText));
        Shown<Expander>().First(e => ((ResultGroup)e.DataContext!).Name == "Finance").IsExpanded = true;
        await Until(() => Shown<Button>().Any(b => b.DataContext is ResultRow { Name: "Birch invoice.txt" }), "the file");
        Click(Shown<Button>().First(b => b.DataContext is ResultRow { Name: "Birch invoice.txt" }));
        await Until(() => past.Any(r => r.IsBack), "the file to be put back");
        Assert.True(File.Exists(moved));
        Click("Back");
        await main.Home.Loading;
        Assert.All(Shown<CheckBox>(), c => Assert.False(c.IsChecked));
        Assert.Contains(Shown<Button>(), b => b.Content as string == "Organize");
    });

    [Fact]
    public Task A_tick_covers_everything_below_except_folders_it_is_not_sure_about() => Run(async main =>
    {
        AddInside(@"Old stuff\New folder\More", "a.txt");
        AddInside(@"Old stuff\Odds and ends", "part.qqz");
        AddInside(@"Old stuff\Odds and ends\Bits", "b.txt");
        AddInside(@"Old stuff\Otter Quest", "UnityPlayer.dll");
        AddInside("Holiday", "c.txt");
        main.GoHome();
        var list = main.Home.Folders;
        await Until(() => list.Rows.Count == 2, "the folders");
        foreach (var name in new[] { "Old stuff", "New folder", "Odds and ends" }) await Open(main, name);
        FolderRow Row(string name) => list.Rows.Single(r => r.Name == name);
        string[] Covered() => list.Rows.Where(r => r.IsCovered).Select(r => r.Name).ToArray();
        Assert.Equal(["Bits", "Holiday", "More", "New folder", "Odds and ends", "Old stuff"], list.Rows.Where(r => r.CanTick).Select(r => r.Name).Order());

        // What the list shows must be what the engine does.
        void SameAsEngine()
        {
            var found = InsideFolders.Find(_folder, list.Ticked, list.Rows.Where(r => r.IsIgnoredItself).Select(r => r.Path).ToList());
            Assert.Equal(list.Rows.Where(r => r.IsCovered && Directory.GetFiles(r.Path).Length > 0).Select(r => r.Path).Order(), found.Folders.Select(f => f.Path).Order());
        }

        ScrollTo(main, list.Rows[0]);
        Click(Box("Old stuff"));
        Assert.Equal(["Old stuff", "New folder", "More"], Covered());
        Assert.False(Box("New folder").IsEnabled);
        Click(Box("New folder"));
        Assert.True(Box("New folder").IsChecked);
        SameAsEngine();
        await Shot("17-not-sure-needs-its-own");

        Assert.True(Box("Odds and ends") is { IsEnabled: true, IsChecked: false });
        Click(Box("Odds and ends"));
        Assert.Equal(2, list.Ticked.Count);
        Assert.Contains("Odds and ends", Covered());
        SameAsEngine();

        // Unticking the parent leaves that tick alone, and shows a dash for it, also when the folder is closed.
        Click(Box("Old stuff"));
        Assert.Null(Box("Old stuff").IsChecked);
        Assert.DoesNotContain("New folder", Covered());
        SameAsEngine();
        Click(Shown<Button>().First(b => b.Command == Row("Old stuff").ToggleCommand));
        Assert.Equal(2, list.Rows.Count);
        Assert.Null(Box("Old stuff").IsChecked);
        await list.Counting;
        Assert.StartsWith("1 folder ticked", list.TickedText);
        await Shot("18-dash");
        Click(Box("Old stuff"));
        Assert.True(Box("Old stuff").IsChecked);

        // Ignoring takes the ticks away for good, also those of folders that aren't shown.
        Click(Shown<Button>().First(b => b.Command == Row("Old stuff").ToggleIgnoredCommand));
        Assert.False(list.HasTicks);
        Assert.False(Row("Old stuff").CanTick);
        Assert.DoesNotContain(Shown<CheckBox>(), c => c.DataContext == Row("Old stuff"));
        await main.WithHistory((_, _) => true);
        await Until(() => Shown<Button>().Any(b => b.Content as string == "Stop ignoring"), "the button to stop");
        await Task.Delay(50);
        Click("Stop ignoring");
        Assert.False(Box("Old stuff").IsChecked);

        // Ignoring one below a ticked folder leaves only that one out.
        Click(Box("Old stuff"));
        await Open(main, "Old stuff");
        ScrollTo(main, Row("New folder"));
        Click(Shown<Button>().First(b => b.Command == Row("New folder").ToggleIgnoredCommand));
        Assert.Equal(["Old stuff"], Covered());
        SameAsEngine();
        await main.WithHistory((_, _) => true);
    });

    [Fact]
    public Task A_tick_stops_at_a_folder_it_is_not_sure_about_even_if_only_its_own_files_are_in_doubt() => Run(async main =>
    {
        AddInside(@"Old stuff\Kitchen", "bake.py", "print(1)");
        AddInside(@"Old stuff\Kitchen", "oven.txt");
        AddInside(@"Old stuff\Kitchen\Recipes", "a.txt");
        main.GoHome();
        var list = main.Home.Folders;
        await main.Home.Loading;
        await Open(main, "Old stuff");
        await Open(main, "Kitchen");
        Assert.Equal([false, true, false], list.Rows.Select(r => r.IsUnsure));
        Click(Box("Old stuff"));
        Assert.Equal(["Old stuff"], list.Rows.Where(r => r.IsCovered).Select(r => r.Name));
        Assert.Empty(InsideFolders.Find(_folder, list.Ticked, []).Folders);
        Click(Box("Recipes"));
        Assert.Equal([list.Rows[2].Path], InsideFolders.Find(_folder, list.Ticked, []).Folders.Select(f => f.Path));
    });

    [Fact]
    public Task Ticks_are_cleared_for_another_folder_but_not_when_the_list_reloads() => Run(async main =>
    {
        AddInside(@"Old stuff\New folder", "a.txt");
        AddInside("Holiday");
        main.GoHome();
        var list = main.Home.Folders;
        await main.Home.Loading;
        await Until(() => Shown<CheckBox>().Count() == 2, "the folders");
        // With the keyboard, which must stay on the box.
        var box = Box("Old stuff");
        Assert.Equal("Sort inside: Old stuff", Avalonia.Automation.AutomationProperties.GetName(box));
        box.Focus(NavigationMethod.Tab);
        Press(Key.Space, PhysicalKey.Space);
        Assert.True(box is { IsChecked: true, IsFocused: true });
        AddInside("Zoo");
        main.GoHome();
        await main.Home.Loading;
        await Until(() => Shown<CheckBox>().Count() == 3, "the new folder");
        Assert.True(Box("Old stuff").IsChecked);

        // A folder that is gone doesn't count any more.
        Click(Box("Holiday"));
        Directory.Delete(Path.Combine(_folder, "Holiday"));
        main.GoHome();
        await main.Home.Loading;
        Assert.Equal([Path.Combine(_folder, "Old stuff")], list.Ticked);

        _picked = Path.Combine(_folder, "Old stuff");
        Click("Change folder");
        await Until(() => main.Home.Folder == _picked, "the other folder");
        Assert.False(list.HasTicks);
        _picked = null;
        Click("Change folder");
        await Until(() => main.Home.Folder == _folder, "the first folder");
        await main.Home.Loading;
        Assert.False(list.HasTicks);
        Assert.All(list.Rows, r => Assert.False(r.IsCovered));
    });

    [Fact]
    public Task A_ticked_folder_that_is_gone_is_explained() => Run(async main =>
    {
        AddInside("Old stuff", "Birch invoice.txt", Invoice);
        main.GoHome();
        await main.Home.Loading;
        await Until(() => Shown<CheckBox>().Any(), "the folder");
        Click(Box("Old stuff"));
        await main.Home.Folders.Counting;
        await Until(() => Shown<Button>().Any(b => b.Content as string == "Preview"), "the preview button");
        Directory.Delete(Path.Combine(_folder, "Old stuff"), recursive: true);
        Click("Preview");
        await Until(() => main.Home.Error is not null, "the explanation");
        Assert.StartsWith("\"Old stuff\" is no longer there", main.Home.Error);
        Assert.Same(main.Home, main.Page);
        await main.Home.Loading;
        Assert.False(main.Home.Folders.HasTicks);
    });

    [Fact]
    public Task It_asks_before_reading_very_many_files() => Run(async main =>
    {
        for (var i = 0; i < 5; i++) AddInside("Old stuff", $"note {i}.txt");
        main.GoHome();
        await main.Home.Loading;
        await Until(() => Shown<CheckBox>().Any(), "the folder");
        main.Home.ManyFiles = 15; // there are 11 loose files

        void PressPreview()
        {
            Shown<Button>().Single(b => b.Content as string == "Preview").Focus(NavigationMethod.Tab);
            Press(Key.Enter, PhysicalKey.Enter);
        }

        Click(Box("Old stuff"));
        await Until(() => Shown<Button>().Any(b => b.Content as string == "Preview"), "the preview button");
        PressPreview();
        await Until(() => main.Home.IsAsking, "the question");
        Assert.Same(main.Home, main.Page);
        Assert.Contains(Shown<TextBlock>(), t => t.Text == "Read 16 files?");
        Assert.True(Shown<Button>().Single(b => b.Content as string == "Cancel").IsFocused);
        await Shot("19-many-files");
        Press(Key.Enter, PhysicalKey.Enter);
        await Until(() => Shown<Button>().Any(b => b.Content as string == "Preview"), "the preview button again");
        Assert.True(Shown<Button>().Single(b => b.Content as string == "Preview").IsFocused);

        // Changing a tick takes the question away, since its number is wrong then.
        PressPreview();
        await Until(() => main.Home.IsAsking, "the question again");
        Click(Box("Old stuff"));
        Assert.False(main.Home.IsAsking);
        Click(Box("Old stuff"));
        await Until(() => Shown<Button>().Any(b => b.Content as string == "Preview"), "the preview button once more");
        PressPreview();
        await Until(() => Shown<Button>().Any(b => b.Content as string == "Continue"), "the last question");
        Click("Continue");
        await Until(() => main.Page is ResultsViewModel, "the preview");
        Click("Back");

        // At the limit it doesn't ask.
        await main.Home.Loading;
        main.Home.ManyFiles = 16;
        await Preview(main);
    });

    [Fact]
    public Task Files_taken_out_of_a_doubtful_folder_are_highlighted_and_folders_left_alone_are_listed() => Run(async main =>
    {
        // A program among documents, which might use them.
        AddInside("Tools", "Acorn.exe", "MZ");
        AddInside("Tools", "Birch invoice.txt", Invoice);
        for (var i = 0; i < 6; i++) AddInside("Tools", $"note {i}.txt");
        AddInside(@"Old stuff\Otter Quest", "UnityPlayer.dll");
        AddInside(@"Old stuff\Odds and ends", "part.qqz");
        AddInside("Old stuff", "Cedar invoice.txt", Invoice);
        main.GoHome();
        await main.Home.Loading;
        await Until(() => Shown<CheckBox>().Count() == 2, "the folders");
        Assert.True(main.Home.Folders.Rows.Single(r => r.Name == "Tools").IsUnsure);
        Click(Box("Tools"));
        Click(Box("Old stuff"));
        await Preview(main);
        var groups = ((ResultsViewModel)main.Page).Groups;
        Assert.True(groups[0] is { Name: "Finance", NeedsCheck: true });
        Assert.Equal("Files come from \"Tools\", which might need them: it has a program that might use the other files.", groups[0].Warning);
        Assert.DoesNotContain(groups.Skip(1), g => g.NeedsCheck);
        var left = groups.Single(g => g.Name == "Folders left alone");
        Assert.Equal("2 folders", left.Count);
        Assert.Equal(["Old stuff / Odds and ends", "Old stuff / Otter Quest"], left.Rows.Select(r => r.Name));
        Assert.Equal("It looks like a game", left.Rows[1].Reason);
        foreach (var group in Shown<Expander>().Where(e => ((ResultGroup)e.DataContext!).Name is "Finance" or "Folders left alone")) group.IsExpanded = true;
        await Until(() => Shown<TextBlock>().Any(t => t.Text == groups[0].Warning), "the warning");
        await Shot("20-from-doubtful");
        Click("Organize");
        await Until(() => main.Page is ResultsViewModel { CanUndo: true }, "the results");
        Assert.True(((ResultsViewModel)main.Page).Groups[0] is { Name: "Finance", NeedsCheck: true });
    });

    [Fact]
    public Task Thousands_of_rows_stay_fast() => Run(async main =>
    {
        for (var i = 0; i < 2000; i++) AddInside(@"Old stuff\New folder", $"note {i}.txt", "");
        for (var i = 0; i < 2000; i++) AddInside($"Plot {i}");
        main.GoHome();
        await main.Home.Loading;
        await Until(() => Shown<CheckBox>().Any(), "the folders");
        Click(Box("Old stuff"));
        await Preview(main);
        Shown<Expander>().Last().IsExpanded = true;
        await Until(() => Shown<TextBlock>().Any(t => t.DataContext is ResultRow), "the files");
        Assert.InRange(Shown<TextBlock>().Count(t => t.DataContext is ResultRow), 1, 300); // only what fits in the window is made
        await Shot("21-many-rows");
    });

    [Fact]
    public Task A_folder_whose_files_need_each_other_has_no_tick() => Run(async main =>
    {
        AddInside("Saved page", "page.html", "<img src=\"boat.png\"><img src=\"tree.png\">");
        AddInside("Saved page", "boat.png");
        AddInside("Saved page", "tree.png");
        main.GoHome();
        await main.Home.Loading;
        var row = main.Home.Folders.Rows.Single(r => r.Name == "Saved page");
        Assert.Equal((true, false, true), (row.IsUnsure, row.CanTick, row.CanIgnore));
    });

    [Fact]
    public Task Sorting_inside_fits_a_small_dark_window() => Run(async main =>
    {
        AddInside(@"Old stuff\New folder\More of it\Even deeper\Deepest\Bottom of the well", "a.txt");
        AddInside(@"Old stuff\Odds and ends", "part.qqz");
        AddInside("A folder with a very long name that goes on and on", "b.txt");
        AddInside("Otter Quest", "UnityPlayer.dll");
        _window.RequestedThemeVariant = ThemeVariant.Dark;
        (_window.Width, _window.Height) = (520, 460);
        await Until(() => _window.ClientSize.Height == 460 && _window.Bounds.Height == 460, "the new size");
        main.GoHome();
        await main.Home.Loading;
        foreach (var name in new[] { "Old stuff", "New folder", "More of it", "Even deeper", "Deepest" }) await Open(main, name);
        var list = main.Home.Folders;

        await Shot("26-small-deep");

        // Nothing may move under the mouse when a box is ticked.
        ScrollTo(main, list.Rows.Single(r => r.Name == "Old stuff"));
        var box = Box("Old stuff");
        // Adds up the places by itself, since a button that was just pressed is drawn a little smaller for a moment.
        static Rect Place(Visual button) => new(button.GetSelfAndVisualAncestors().Aggregate(default(Point), (sum, v) => sum + v.Bounds.Position), button.Bounds.Size);
        List<Rect> Places() => Shown<Button>().Where(b => b.DataContext is FolderRow).Select(Place).ToList();
        await Shot("22-small-before");
        var before = Places();
        Click(box);
        await list.Counting;
        _window.UpdateLayout();
        Assert.Equal(before, Places());
        await Shot("23-small-ticked");
        foreach (var each in Shown<CheckBox>().Where(c => c.DataContext is FolderRow))
            Assert.True(each.TranslatePoint(new(each.Bounds.Width, 0), _window)!.Value.X <= 520);
        main.Home.ManyFiles = 3;
        Click("Preview");
        await Until(() => main.Home.IsAsking, "the question");
        await Shot("24-small-question");
        Click("Continue");
        await Until(() => main.Page is ResultsViewModel, "the preview");
        foreach (var group in Shown<Expander>().TakeLast(2)) group.IsExpanded = true;
        await Task.Delay(300);
        Shown<TextBlock>().Last(t => t.DataContext is ResultRow).BringIntoView();
        await Shot("25-small-results");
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
        await Until(() => _window.ClientSize.Height == 460 && _window.Bounds.Height == 460, "the new size");
        _window.UpdateLayout();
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
