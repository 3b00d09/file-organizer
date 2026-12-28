using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using FileOrganizer.App.ViewModels;
using FileOrganizer.App.Views;

namespace FileOrganizer.Tests;

/// <summary>The start screen.</summary>
public sealed partial class WindowTests
{
    /// <summary>Set up before any test runs, so no test ever sees the real Downloads, Desktop or Documents.</summary>
    [ModuleInitializer]
    internal static void HideRealPlaces() => HomeViewModel.FindPlaces = () => [];

    private async Task Small(ThemeVariant theme)
    {
        _window.RequestedThemeVariant = theme;
        (_window.Width, _window.Height) = (520, 460);
        await Until(() => _window.ClientSize.Height == 460 && _window.Bounds.Height == 460, "the new size");
        _window.UpdateLayout();
    }

    [Fact]
    public async Task Usual_folders_are_one_click_away()
    {
        AddInside("Downloads", "a.txt");
        AddInside("Desktop");
        string At(string name) => Path.Combine(_folder, name);
        HomeViewModel.FindPlaces = () => [("Downloads", At("Downloads")), ("Desktop", At("Desktop")), ("Documents", At("Documents"))];
        try
        {
            await Run(async main =>
            {
                string[] Offered() => Shown<Button>().Where(b => b.DataContext is QuickPlace).Select(b => (string)b.Content!).ToArray();
                await main.Home.Loading;
                await Until(() => Offered().Length == 2, "the usual folders");
                Assert.Equal(["Downloads", "Desktop"], Offered()); // there is no Documents
                await Shot("30-places");

                Shown<Button>().First(b => b.Content as string == "Downloads").Focus(NavigationMethod.Tab);
                Press(Key.Enter, PhysicalKey.Enter);
                Assert.Equal(At("Downloads"), main.Home.Folder);
                await Until(() => Offered() is ["Desktop"], "the other folders");
                await Until(() => Shown<Button>().Single(b => b.Content as string == "Change folder").IsFocused, "the keyboard's place");
                await main.Home.Loading;
                await Until(() => main.Home.Folders.IsEmpty, "the empty list");
                Assert.True(main.Home.CanStart);
                await Shot("31-no-folders");

                // Nothing in it at all.
                Click("Desktop");
                await main.Home.Loading;
                await Until(() => Shown<TextBlock>().Any(t => t.Text == "Nothing to sort here"), "the explanation");
                Assert.DoesNotContain(Shown<Button>(), b => b.Content as string is "Organize" or "Preview first");
                await Shot("32-nothing-to-sort");
                File.WriteAllText(Path.Combine(At("Desktop"), "new.txt"), "Hello there");
                Click("Check again");
                await Until(() => Shown<Button>().Any(b => b.Content as string == "Organize"), "the normal screen");

                Directory.Delete(At("Downloads"), recursive: true);
                Click("Downloads");
                Assert.Equal(At("Desktop"), main.Home.Folder);
                Assert.StartsWith("\"Downloads\" wasn't chosen. Folder not found", main.Home.ChoiceError);
            });
        }
        finally
        {
            HideRealPlaces();
        }
    }

    [Fact]
    public Task Only_a_folder_that_can_be_organized_replaces_the_chosen_one() => Run(async main =>
    {
        AddInside("Old stuff", "a.txt");
        AddInside("Otter Quest", "UnityPlayer.dll");
        main.GoHome();
        await main.Home.Loading;
        var home = main.Home;
        foreach (var (paths, problem) in new (string[], string)[]
        {
            (["things.txt"], "\"things.txt\" is a file. Drop the folder it is in."),
            (["things.txt", "Old stuff"], "That was more than one thing. Drop one folder."),
            ([], "That can't be used here. Drop a folder from this PC."),
            (["Otter Quest"], "\"Otter Quest\" wasn't chosen. That folder can't be organized because it looks like a game."),
        })
        {
            home.Drop([.. paths.Select(p => Path.Combine(_folder, p))]);
            Assert.Equal((problem, _folder), (home.ChoiceError, home.Folder));
            Assert.Contains(Shown<TextBlock>(), t => t.Text == problem);
        }
        await Shot("33-dropped-game");

        // The same goes for the folder window.
        _picked = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        Click("Change folder");
        await Until(() => home.ChoiceError!.Contains("belongs to Windows"), "the refusal");
        Assert.Equal((_folder, 2), (home.Folder, home.Folders.Rows.Count));

        home.Drop([Path.Combine(_folder, "Old stuff") + Path.DirectorySeparatorChar]);
        Assert.Equal((null, Path.Combine(_folder, "Old stuff")), (home.ChoiceError, home.Folder));
    });

    [Fact]
    public Task A_folder_can_be_dropped_on_the_window() => Run(async main =>
    {
        AddInside("Old stuff", "a.txt");
        var folder = await _window.StorageProvider.TryGetFolderFromPathAsync(Path.Combine(_folder, "Old stuff"));
        Assert.NotNull(folder);
        using var data = new DataTransfer();
        data.Add(DataTransferItem.CreateFile(folder));
        var hint = Shown<HomeView>().Single().FindControl<Border>("DropHint")!;
        void Drag(RawDragEventType type) => _window.DragDrop(new(300, 300), type, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);

        Drag(RawDragEventType.DragEnter);
        Assert.True(hint.IsVisible);
        await Shot("34-dragging");
        Drag(RawDragEventType.DragLeave);
        Assert.False(hint.IsVisible);
        Drag(RawDragEventType.DragEnter);
        Drag(RawDragEventType.Drop);
        Assert.False(hint.IsVisible);
        Assert.Equal(Path.Combine(_folder, "Old stuff"), main.Home.Folder);
        Assert.True(File.Exists(Path.Combine(_folder, "Old stuff", "a.txt")));
    });

    [Fact]
    public Task The_list_scrolls_with_the_page_and_keeps_its_headings() => Run(async main =>
    {
        for (var i = 0; i < 1000; i++) AddInside($"Plot {i:000}");
        main.GoHome();
        await main.Home.Loading;
        await Until(() => Shown<CheckBox>().Any(), "the folders");
        await Small(ThemeVariant.Light);
        var view = Shown<HomeView>().Single();
        Assert.Single(Shown<ScrollViewer>(), s => s.Extent.Height > s.Viewport.Height + 1);
        var pinned = view.FindControl<Border>("PinnedHeadings")!;
        Assert.False(pinned.IsVisible);
        await Shot("35-small-top");
        ScrollTo(main, main.Home.Folders.Rows[500]);
        await Until(() => pinned.IsVisible, "the headings");
        Assert.InRange(Shown<CheckBox>().Count(), 1, 60);
        var inPlace = Shown<TextBlock>().Where(t => t.Text == "Sort inside").Select(t => t.TranslatePoint(default, _window)!.Value.X).ToList();
        Assert.Equal(inPlace[0], inPlace[^1], 1.0);

        // Going up with the keyboard, no row may hide behind the headings.
        Box("Plot 500").Focus(NavigationMethod.Tab);
        for (var i = 0; i < 60; i++)
        {
            _window.KeyPress(Key.Tab, RawInputModifiers.Shift, PhysicalKey.Tab, null);
            _window.UpdateLayout();
            var focused = (Control)_window.FocusManager!.GetFocusedElement()!;
            Assert.True(focused.DataContext is FolderRow, $"the keyboard left the list after {i} rows");
            Assert.True(focused.TranslatePoint(default, pinned)!.Value.Y >= pinned.Bounds.Height, $"{focused.DataContext} is hidden");
        }
        await Shot("36-small-scrolled");
    });

    [Fact]
    public Task What_a_tick_means_is_explained_where_it_matters() => Run(async main =>
    {
        foreach (var file in Directory.GetFiles(_folder)) File.Delete(file);
        AddInside("Odds and ends", "part.qqz");
        AddInside("Old stuff", "a.txt");
        main.GoHome();
        await main.Home.Loading;
        await Until(() => Shown<TextBlock>().Any(t => t.Text == "No loose files to sort"), "the count");
        Assert.NotNull(main.Home.LooseHint);
        await Shot("37-no-loose-files");

        Click(Box("Old stuff"));
        Assert.Null(main.Home.TickNote);
        Click(Box("Odds and ends"));
        Assert.Equal("An app might need the files in \"Odds and ends\".", main.Home.TickNote);
        Click("Aggressive");
        Assert.Contains("folders you named on purpose", main.Home.TickNote);
        await main.Home.Folders.Counting;
        await Shot("38-ticked-notes");
        await Small(ThemeVariant.Dark);
        await Shot("39-small-ticked-notes");

        Click("What do these mean?");
        await Until(() => Shown<TextBlock>().Any(t => t.Text == "Leaves a folder alone, with everything inside it."), "the explanations");
        await Shot("40-meanings");
    });
}
