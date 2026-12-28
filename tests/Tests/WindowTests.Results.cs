using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Styling;
using FileOrganizer.App.ViewModels;
using FileOrganizer.Storage;

namespace FileOrganizer.Tests;

public sealed partial class WindowTests
{
    private Button PutAllBack(object row) => Shown<Button>().Single(b => b.Content as string == "Put all back" && b.DataContext == row);

    [Fact]
    public Task A_whole_folder_can_be_put_back_with_one_click() => Run(async main =>
    {
        AddInside(@"Old stuff\New folder", "Birch invoice.txt", Invoice);
        AddInside("Old stuff", "pancakes.txt", "Ingredients: 2 tbsp flour, 1 tsp salt. Preheat the oven. Recipe by Robin Example.");
        main.GoHome();
        await main.Home.Loading;
        await Until(() => Shown<CheckBox>().Any(), "the folder");
        var before = Snapshot();
        Click(Box("Old stuff"));
        await Until(() => Shown<Button>().Any(b => b.Content as string == "Preview"), "the preview button");
        await Preview(main);
        Assert.DoesNotContain(Shown<Button>(), b => b.Content as string == "Put all back"); // nothing has moved yet
        Click("Organize");
        await Until(() => main.Page is ResultsViewModel { CanUndo: true }, "the results");
        var results = (ResultsViewModel)main.Page;
        await Shot("50-put-all-back");

        // Where files went. A click on the button doesn't open the group as well.
        var finance = results.Groups.Single(g => g.Name == "Finance");
        Click(PutAllBack(finance));
        await Until(() => finance.Count == "All put back", "Finance to be put back");
        Assert.False(finance.IsOpen);
        Assert.False(finance.CanPutBackAll);
        Assert.False(Directory.Exists(Path.Combine(_folder, "Finance")));
        Assert.True(File.Exists(Path.Combine(_folder, "Old stuff", "New folder", "Birch invoice.txt")));
        Assert.False(File.Exists(Path.Combine(_folder, "Old stuff", "pancakes.txt")));

        // Where files came from.
        var source = results.Parts.Single(p => p.HasSources).Sources.Single();
        Assert.Equal(("Old stuff", "1 file"), (source.Name, source.Count));
        Click(PutAllBack(source));
        await Until(() => source.Count == "All put back", "Old stuff to be put back");
        Assert.True(File.Exists(Path.Combine(_folder, "Old stuff", "pancakes.txt")));
        Assert.True(results.CanUndo); // the others are still sorted

        Click("Undo everything");
        await Until(() => results.IsAllBack, "the undo");
        Assert.Equal(before, Snapshot());
    });

    [Fact]
    public Task Past_runs_still_show_folders_to_check_until_their_files_are_back() => Run(async main =>
    {
        AddInside("Tools", "Acorn.exe", "MZ");
        AddInside("Tools", "Birch invoice.txt", Invoice);
        AddInside("Tools", "pancakes.txt", "Ingredients: 2 tbsp flour, 1 tsp salt. Preheat the oven. Recipe by Robin Example.");
        for (var i = 0; i < 6; i++) AddInside("Tools", $"note {i}.txt");
        main.GoHome();
        await main.Home.Loading;
        await Until(() => Shown<CheckBox>().Any(), "the folder");
        Click(Box("Tools"));
        await Until(() => Shown<Button>().Any(b => b.Content as string == "Preview"), "the preview button");
        await Preview(main);
        Assert.DoesNotContain(Shown<Button>(), b => b.DataContext is GroupWarning);
        Click("Organize");
        await Until(() => main.Page is ResultsViewModel { CanUndo: true }, "the results");

        Click("History");
        await Until(() => main.Page is HistoryViewModel, "the history");
        Assert.True(((HistoryViewModel)main.Page).Runs[0].NeedsCheck);
        Assert.Contains(Shown<TextBlock>(), t => t.Text == "Please check");
        await Shot("51-history-check");
        Click(Shown<Button>().First(b => b.DataContext is RunRow));
        await Until(() => main.Page is ResultsViewModel { CanUndo: true }, "the past run");
        var past = (ResultsViewModel)main.Page;
        // Files from "Tools" went to two folders, and both say so.
        Assert.Equal(["Finance", "Recipes"], past.Groups.Where(g => g.NeedsCheck).Select(g => g.Name).Order());
        Assert.StartsWith("Files come from \"Tools\", which might need them:", past.Groups[0].Warning);
        await Shot("52-past-run-check");
        var (width, height) = ((int)_window.Width, (int)_window.Height);
        await Resize(520, 460);
        await Shot("54-small-past-run");
        // Nothing is pushed out of the window.
        Assert.All(Shown<Button>().Where(b => b.Content as string is "Put all back" or "Put these 2 files back"),
            b => Assert.True(b.TranslatePoint(new(b.Bounds.Width, 0), _window)!.Value.X <= 520));
        await Resize(width, height);

        Click(Shown<Button>().First(b => b.Content as string == "Put these 2 files back"));
        await Until(() => past.Groups.All(g => !g.NeedsCheck), "the warnings to go away");
        Assert.True(File.Exists(Path.Combine(_folder, "Tools", "Birch invoice.txt")) && File.Exists(Path.Combine(_folder, "Tools", "pancakes.txt")));
        Assert.True(past.CanUndo);
        await Shot("53-checked");
        Click("History");
        await Until(() => main.Page is HistoryViewModel, "the history again");
        Assert.False(((HistoryViewModel)main.Page).Runs[0].NeedsCheck);
    });

    [Fact]
    public Task Emptied_folders_are_shown_before_and_after_and_undo_brings_them_back() => Run(async main =>
    {
        AddInside(@"Old stuff\New folder", "Birch invoice.txt", Invoice);
        AddInside("Old stuff", "Cedar invoice.txt", Invoice);
        main.GoHome();
        await main.Home.Loading;
        await Until(() => Shown<CheckBox>().Any(), "the folder");
        var before = Snapshot();
        Click(Box("Old stuff"));
        await Until(() => Shown<Button>().Any(b => b.Content as string == "Preview"), "the preview button");
        await Preview(main);
        ResultGroup Empty() => ((ResultsViewModel)main.Page).Groups.Single(g => g.IsRemoval);
        Assert.Equal(["Old stuff", "Old stuff / New folder"], Empty().Rows.Select(r => r.Name));
        Assert.Contains("2 empty folders would be removed", ((ResultsViewModel)main.Page).Detail);
        Assert.Contains(Shown<TextBlock>(), t => t.Text == "Would be removed");
        Empty().IsOpen = true;
        await Shot("40-would-be-removed");
        Assert.Equal(before, Snapshot());

        Click("Organize");
        await Until(() => main.Page is ResultsViewModel { CanUndo: true }, "the results");
        var results = (ResultsViewModel)main.Page;
        Assert.False(Directory.Exists(Path.Combine(_folder, "Old stuff")));
        Assert.Contains("2 empty folders removed", results.Detail);
        Assert.Equal("2 folders", Empty().Count);
        await Shot("41-removed");

        Click("Undo everything");
        await Until(() => results.IsAllBack, "the undo");
        Assert.Equal("All put back", Empty().Count);
        Assert.DoesNotContain("removed", results.Detail);
        Assert.Equal(before, Snapshot());
    });

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public override long GetTimestamp() => Now.Ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    }

    private async Task Resize(int width, int height)
    {
        (_window.Width, _window.Height) = (width, height);
        await Until(() => _window.ClientSize.Height == height && _window.Bounds.Height == height, "the new size");
        _window.UpdateLayout();
    }

    private Expander Group(string name) => Shown<Expander>().Single(e => ((ResultGroup)e.DataContext!).Name == name);

    private void AddMany()
    {
        for (var i = 1; i <= 8; i++) Add($"Birch invoice {i}.txt", Invoice);
        AddInside("Finance");
    }

    [Fact]
    public Task Preview_and_result_say_clearly_which_one_they_are() => Run(async main =>
    {
        AddInside("Finance");
        Click("Preview first");
        await Until(() => main.Page is ResultsViewModel, "the preview");
        var preview = (ResultsViewModel)main.Page;
        Assert.Equal((true, false, "Preview", "Nothing has moved yet"), (preview.IsPreview, preview.IsDone, preview.State, preview.StateNote));
        Assert.Equal(["Goes to", "Stays where it is"], preview.Parts.Select(p => p.Title));
        Assert.Equal(preview.Groups, preview.Parts.SelectMany(p => p.Groups));
        // What is in a group can be seen without opening it.
        Assert.Equal("Invoices (2), Bank Statements (1)", preview.Groups.Single(g => g.Name == "Finance").Summary);
        Assert.Equal("clip.mp4, Identity Card.jpg, picture.jpg, stuff.zip and 1 more", preview.Groups.Single(g => g.Name == "Needs review").Summary);
        Assert.Equal(["Programming", "Setups"], preview.Groups.Where(g => g.ShowsNew).Select(g => g.Name));
        Assert.Contains(Shown<Avalonia.Controls.Primitives.ToggleButton>(), b => Avalonia.Automation.AutomationProperties.GetName(b) == "Finance, 3 files, Invoices (2), Bank Statements (1)");
        Assert.False(preview.CanSearch); // only 11 files

        Click("Organize");
        await Until(() => main.Page is ResultsViewModel { CanUndo: true }, "the results");
        var results = (ResultsViewModel)main.Page;
        Assert.Equal((false, true, "Done", "You can still undo it"), (results.IsPreview, results.IsDone, results.State, results.StateNote));
        Assert.Equal(["Sorted into", "Stayed where it was"], results.Parts.Select(p => p.Title));
        Assert.Equal(["Programming", "Setups"], results.Groups.Where(g => g.ShowsNew).Select(g => g.Name));
        Click("Undo everything");
        await Until(() => results.IsAllBack, "the undo");
        Assert.Equal(("Undone", "Every file is back where it was", false), (results.State, results.StateNote, results.IsDone));
        Assert.DoesNotContain(results.Groups, g => g.ShowsNew);
    });

    [Fact]
    public Task Searching_shows_only_what_matches_and_undo_still_works() => Run(async main =>
    {
        AddMany();
        var before = Snapshot();
        Click("Preview first");
        await Until(() => main.Page is ResultsViewModel { CanSearch: true }, "the preview");
        await Shot("30-preview-many");
        Click("Organize");
        await Until(() => main.Page is ResultsViewModel { CanUndo: true }, "the results");
        var results = (ResultsViewModel)main.Page;
        await Until(() => Shown<Button>().Single(b => b.Content as string == "Open folder").IsFocused, "the keyboard's place");
        Group("Setups").IsExpanded = true;

        // Ctrl+F goes to the box, and what is typed there counts.
        _window.KeyPress(Key.F, RawInputModifiers.Control, PhysicalKey.F, null);
        var box = Shown<TextBox>().Single();
        Assert.True(box.IsFocused);
        _window.KeyTextInput("birch 7");
        await Until(() => results.Search == "birch 7" && Shown<Expander>().Count() == 1, "the matching group");
        var finance = results.Groups.Single(g => g.Name == "Finance");
        Assert.Equal((true, "1 of 11 files", "1 found. \"Undo everything\" is still for all files."), (finance.IsOpen, finance.Count, results.Found));
        Assert.Equal(["Sorted into"], results.Parts.Where(p => p.IsShown).Select(p => p.Title));
        await Until(() => Shown<Button>().Any(b => b.Content as string == "Put back"), "the file");
        await Shot("31-search");
        Click("Put back");
        await Until(() => results.Headline == "12 files sorted", "the file to be put back");
        Assert.True(File.Exists(Path.Combine(_folder, "Birch invoice 7.txt")));

        // Folder names count too, together with file names.
        results.Search = "FINANCE acme";
        Assert.Equal(["Acme invoice.txt"], results.Groups.Where(g => g.IsShown).SelectMany(g => g.Sections).SelectMany(s => s.Rows).Select(r => r.Name));
        results.Search = "setups";
        Assert.Equal(["Setups"], results.Groups.Where(g => g.IsShown).Select(g => g.Name));
        results.Search = "nothing like this";
        Assert.StartsWith("Nothing found", results.Found);
        Assert.Empty(Shown<Expander>());

        box.Focus();
        Press(Key.Escape, PhysicalKey.Escape);
        await Until(() => Shown<Expander>().Count() == results.Groups.Count, "all groups");
        Assert.Equal(["Setups"], results.Groups.Where(g => g.IsOpen).Select(g => g.Name)); // as it was before
        Assert.Equal(("", "10 files"), (results.Found, finance.Count));

        // Everything means everything, not only what is shown.
        results.Search = "setups";
        Click("Undo everything");
        await Until(() => results.IsAllBack, "the undo");
        Assert.Equal(before, Snapshot());
        await Shot("32-all-back-while-searching");
    });

    private static List<Operation> MadeUpMoves(string root, int files) => Enumerable.Range(0, files).Select(i => new Operation(i + 1, 1, OperationKind.Move,
        Path.Combine(root, $"note {i}.txt"), Path.Combine(root, $"Topic {i % 5}", $"Part {i % 3}", $"note {i}.txt"), "", 0, 0, OperationStatus.Done, null)).ToList();

    [Fact]
    public Task Searching_thousands_of_files_is_fast_and_goes_back_to_the_same_place() => Run(async main =>
    {
        var results = ResultsViewModel.ForPastRun(main, new(1, _folder, "balanced", DateTime.UtcNow, 5000, 0), MadeUpMoves(_folder, 5000));
        main.Page = results;
        await Until(() => Shown<Expander>().Count() == 5, "the groups");
        results.Groups[1].IsOpen = true;
        _window.UpdateLayout();
        var list = Shown<ScrollViewer>().Single(s => s.Name == "List");
        list.Offset = new Vector(0, 900);
        _window.UpdateLayout();
        var place = list.Offset;
        Assert.Equal(900, place.Y);

        var box = Shown<TextBox>().Single();
        var timer = Stopwatch.StartNew();
        foreach (var text in new[] { "n", "no", "note 4", "note 49", "note 499", "note 4999", "note 12" })
        {
            box.Text = text;
            _window.UpdateLayout();
        }
        Assert.InRange(timer.ElapsedMilliseconds, 0, 5000); // it takes about 200 for all of them
        Assert.Equal(0, list.Offset.Y);
        Assert.Equal(Enumerable.Range(0, 5000).Count(i => $"{i}".Contains("12")), results.Groups.Sum(g => g.IsShown ? g.Found : 0));
        Assert.InRange(Shown<TextBlock>().Count(t => t.DataContext is ResultRow), 1, 300);
        box.Text = "";
        await Until(() => list.Offset == place, "the same place");
        Assert.Equal([results.Groups[1]], results.Groups.Where(g => g.IsOpen));
    });

    [Fact]
    public Task Results_fit_a_small_dark_window() => Run(async main =>
    {
        AddMany();
        AddInside("Finance", "helper.dll", "x");
        for (var i = 0; i < 4; i++) AddInside("Finance", $"note {i}.txt");
        _window.RequestedThemeVariant = ThemeVariant.Dark;
        await Resize(520, 460);
        Click("Preview first");
        await Until(() => main.Page is ResultsViewModel { CanSearch: true }, "the preview");
        Assert.Contains(Shown<TextBlock>(), t => t.Text == ((ResultsViewModel)main.Page).Groups[0].Warning); // also while it is closed
        await Shot("33-small-preview");
        Click("Organize");
        await Until(() => main.Page is ResultsViewModel { CanUndo: true }, "the results");
        ((ResultsViewModel)main.Page).Search = "birch";
        await Until(() => Shown<Button>().Any(b => b.Content as string == "Put back"), "the files");
        foreach (var button in Shown<Button>()) Assert.True(button.TranslatePoint(new(button.Bounds.Width, 0), _window)!.Value.X <= 520);
        await Shot("34-small-search");
    });

    [Fact]
    public Task History_tells_runs_apart() => Run(async main =>
    {
        var clock = new FixedClock(new(2026, 5, 3, 15, 0, 0, TimeSpan.Zero));
        DateTime At(int year, int month, int day, int hour, int minute) => new(year, month, day, hour, minute, 0, DateTimeKind.Utc);
        var history = new HistoryViewModel(main,
        [
            new(1, @"C:\Made up\Old PC\Downloads", "balanced", At(2025, 12, 31, 8, 5), 1240, 0),
            new(2, @"C:\Made up\Desktop", "balanced", At(2026, 4, 9, 18, 30), 1, 1),
            new(3, @"C:\Made up\Holiday plans", "aggressive", At(2026, 5, 2, 23, 59), 40, 3),
            new(4, @"C:\Made up\Desktop", "balanced", At(2026, 5, 3, 9, 0), 0, 0),
            new(5, @"C:\Made up\Downloads", "balanced", At(2026, 5, 3, 13, 47), 5, 0),
        ], clock);
        Assert.Equal([@"Downloads in C:\Made up", "Holiday plans", "Desktop", @"Downloads in C:\Made up\Old PC"], history.Runs.Select(r => r.Title));
        Assert.Equal(["Today at 13:47, 5 files", "Yesterday at 23:59, 40 files", "9 April at 18:30, 1 file", "31 December 2025 at 08:05, 1,240 files"], history.Runs.Select(r => r.Detail));
        Assert.Equal(["", "3 put back", "All put back", ""], history.Runs.Select(r => r.Status));
        Assert.Equal([false, false, true, false], history.Runs.Select(r => r.IsAllBack));
        main.Page = history;
        await Until(() => Shown<Button>().Count(b => b.DataContext is RunRow) == 4, "the runs");
        await Shot("35-history");
        _window.RequestedThemeVariant = ThemeVariant.Dark;
        await Resize(520, 460);
        await Shot("36-history-small-dark");

        var past = ResultsViewModel.ForPastRun(main, new(5, _folder, "balanced", At(2026, 5, 2, 9, 5), 5, 0), MadeUpMoves(_folder, 5), clock: clock);
        Assert.Equal("Yesterday at 09:05. You can still undo it", past.StateNote);
    });

    [Fact]
    public Task Progress_gives_a_calm_guess_of_the_time_left() => Run(async main =>
    {
        var clock = new FixedClock(new(2026, 5, 3, 15, 0, 0, TimeSpan.Zero));
        var working = new WorkingViewModel(() => { }, clock);
        var start = clock.Now;
        void Read(double seconds, int done)
        {
            clock.Now = start.AddSeconds(seconds);
            working.Show(done, 1000);
        }
        main.Page = working;
        Read(0, 0);
        Read(4, 100);
        Assert.Equal(("100 of 1,000", ""), (working.Count, working.TimeLeft)); // too early to say
        Read(20, 110);
        Assert.Equal("About 3 minutes left", working.TimeLeft);
        await Shot("37-progress");
        Read(30, 120); // a slow file doesn't make the number jump up
        Assert.Equal("About 3 minutes left", working.TimeLeft);
        Read(31, 115); // reported late
        Assert.Equal(120, working.Done);
        Read(60, 500);
        Assert.Equal("About a minute left", working.TimeLeft);
        Read(80, 900);
        Assert.Equal("Less than a minute left", working.TimeLeft);
        Read(90, 1000);
        Assert.Equal(("Choosing folders", "", true), (working.Title, working.TimeLeft, working.IsUnmeasured));
        working.StartMoving();
        Read(91, 1000);
        Assert.Equal("Moving files", working.Title);

        // Not worth saying for a few seconds.
        var quick = new WorkingViewModel(() => { }, clock);
        quick.Show(0, 100);
        clock.Now += TimeSpan.FromSeconds(6);
        quick.Show(50, 100);
        Assert.Equal("", quick.TimeLeft);
    });
}
