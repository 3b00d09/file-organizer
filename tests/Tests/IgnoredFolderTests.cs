using FileOrganizer.Core;
using FileOrganizer.Engine;
using FileOrganizer.Platform;
using FileOrganizer.Storage;
using Microsoft.Data.Sqlite;

namespace FileOrganizer.Tests;

/// <summary>Folders the user chose to ignore, on made-up files in a temporary folder.</summary>
public sealed class IgnoredFolderTests : IDisposable
{
    private const string Invoice = "Invoice number, bill to, amount due, subtotal";
    private const string Vague = "Hello there, see you soon at the club.";
    private readonly string _base = Directory.CreateTempSubdirectory("organizer-ignored-").FullName;
    private readonly string _root;

    public IgnoredFolderTests() => _root = Directory.CreateDirectory(Path.Combine(_base, "Messy")).FullName;

    public void Dispose() => Directory.Delete(_base, recursive: true);

    private string Data => Path.Combine(_base, "data");
    private string In(string relative) => Path.Combine(_root, relative);

    private void Folder(params string[] names)
    {
        foreach (var name in names) Directory.CreateDirectory(In(name));
    }

    private void Add(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(In(path))!);
        File.WriteAllText(In(path), text);
    }

    private PlanItem Find(string name, params string[] ignored) =>
        Plan.Create(_root, Mode.Balanced, [], ignored: ignored.Select(In).ToList()).Items.Single(i => i.Name == name);

    private string Place(string name, params string[] ignored)
    {
        var item = Find(name, ignored);
        return item.Outcome == Outcome.Sorted ? string.Join('/', item.Target) : item.Outcome.ToString();
    }

    private string Snapshot() => string.Join('\n', Directory.GetFileSystemEntries(_root, "*", SearchOption.AllDirectories)
        .Order(StringComparer.Ordinal).Select(p => File.Exists(p) ? $"{p}={File.ReadAllText(p)}" : p));

    [Fact]
    public void Choices_are_remembered_whatever_the_case_until_they_are_undone()
    {
        using (var history = new History(Data))
        {
            history.SetIgnored(In("Éclair Club") + Path.DirectorySeparatorChar, true);
            history.SetIgnored(In("ÉCLAIR CLUB"), true);
            history.SetIgnored(In("Zorbing"), true);
            history.SetIgnored(In("never ignored"), false);
            history.Clear(); // forgets runs, not choices
        }
        using (var history = new History(Data))
        {
            Assert.Equal([In("Zorbing"), In("ÉCLAIR CLUB")], history.IgnoredFolders());
            history.SetIgnored(In("éclair club"), false);
        }
        using (var history = new History(Data)) Assert.Equal([In("Zorbing")], history.IgnoredFolders());
    }

    [Fact]
    public void A_history_from_before_this_existed_still_opens()
    {
        new History(Data).Dispose();
        using (var db = new SqliteConnection($"Data Source={Path.Combine(Data, "history.db")};Pooling=False"))
        {
            db.Open();
            using var drop = db.CreateCommand();
            drop.CommandText = "DROP TABLE ignored";
            drop.ExecuteNonQuery();
        }
        using var history = new History(Data);
        Assert.Empty(history.IgnoredFolders());
        history.SetIgnored(In("Zorbing"), true);
        Assert.Single(history.IgnoredFolders());
    }

    [Fact]
    public void Nothing_goes_into_an_ignored_folder_or_anything_in_it()
    {
        Folder("Bills", "Sourdough Club/Rotas", "Zorbing");
        Add("Acme.txt", Invoice);
        Add("Sourdough club.txt", Vague);
        Add("Zorbing leaflet.txt", "Zorbing is fun, so come and join us.");
        Assert.Equal(("Bills", "Sourdough Club", "Zorbing"), (Place("Acme.txt"), Place("Sourdough club.txt"), Place("Zorbing leaflet.txt")));
        Assert.Equal("Finance/Invoices", Place("Acme.txt", "BILLS"));
        Assert.Equal("Unsure", Place("Sourdough club.txt", "Sourdough Club"));
        Assert.Equal("Sourdough Club", Place("Sourdough club.txt", "Sourdough Club/Rotas"));
    }

    [Theory]
    [InlineData("Finance", "Finance")]
    [InlineData("finance/invoices", "Finance / Invoices")]
    public void A_file_stays_if_the_folder_it_needs_is_ignored(string ignored, string shown)
    {
        Folder("Finance/Invoices");
        Add("Acme.txt", Invoice);
        var item = Find("Acme.txt", ignored);
        Assert.Equal((Outcome.Ignored, shown), (item.Outcome, item.IgnoredFolder));
        Assert.Empty(item.Target);
        Assert.Equal($"It fits \"{shown}\", which you chose to ignore", Explain.WhyNot(item));
    }

    [Fact]
    public void Only_that_folder_is_ignored()
    {
        Folder("Zorbing", "Zorbing 2", "Finance", "Elsewhere/Finance");
        Add("Zorbing 2 rota.txt", Vague);
        Add("Acme.txt", Invoice);
        Assert.Equal("Finance/Invoices", Place("Acme.txt", "Zorbing", "Elsewhere/Finance", "Fin", "Finance 2"));
        Assert.Equal(Place("Zorbing 2 rota.txt"), Place("Zorbing 2 rota.txt", "Zorb"));
        Assert.Equal("Finance/Invoices", Place("Acme.txt", "Finance/Gone")); // was ignored, but no longer exists
    }

    [Fact]
    public void Ignoring_the_chosen_folder_or_one_above_it_has_no_effect()
    {
        Add("Acme.txt", Invoice);
        var plan = Plan.Create(_root, Mode.Balanced, [], ignored: [_root, _base, _root + Path.DirectorySeparatorChar]);
        Assert.Equal(Outcome.Sorted, Assert.Single(plan.Items).Outcome);
    }

    [Fact]
    public void A_folder_ignored_after_the_preview_gets_nothing()
    {
        Folder("Finance");
        Add("Acme.txt", Invoice);
        var plan = Plan.Create(_root, Mode.Balanced, []);
        using var history = new History(Data);
        history.SetIgnored(In("Finance"), true);
        var report = plan.Apply(history, new(history));
        Assert.Equal((0, "you chose to ignore the folder it fits"), (report.Changed, Assert.Single(report.Problems).Reason));
        Assert.True(File.Exists(In("Acme.txt")));
    }

    [Fact]
    public void A_folder_stays_ignored_when_it_is_reached_through_a_link()
    {
        Folder("Finance");
        Add("Acme.txt", Invoice);
        var link = Path.Combine(_base, "Shortcut");
        using (var made = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{_base}\"") { CreateNoWindow = true, UseShellExecute = false })!) made.WaitForExit();
        try
        {
            var other = Path.Combine(link, "Messy");
            using var history = new History(Data);
            history.SetIgnored(In("Finance"), true);
            Assert.Equal(Outcome.Ignored, Plan.Create(other, Mode.Balanced, [], ignored: history.IgnoredFolders()).Items.Single().Outcome);
            Assert.Equal([Path.Combine(other, "Finance")], new IgnoredFolders(other, history.IgnoredFolders()).Paths);
            history.SetIgnored(Path.Combine(other, "Finance"), false);
            Assert.Empty(history.IgnoredFolders());
            history.SetIgnored(Path.Combine(other, "Finance"), true);
            Assert.Equal(Outcome.Ignored, Plan.Create(_root, Mode.Balanced, [], ignored: history.IgnoredFolders()).Items.Single().Outcome);
        }
        finally
        {
            Directory.Delete(link); // only the link
        }
    }

    [Fact]
    public void Nothing_goes_into_folders_listed_as_protected()
    {
        Folder("Programming");
        Add("Finance/page.html", "<img src=\"seal.png\">");
        Add("Finance/seal.png", "x");
        Add("Personal/UnityPlayer.dll", "x");
        Add("Acme.txt", Invoice);
        var listed = SubFolders.In(_root, _root).ToDictionary(f => f.Name, f => (f.Care, f.Reason));
        Assert.Equal((Care.Unsure, "its files need each other"), listed["Finance"]); // others may join them, so it can be ignored
        Assert.Equal(Care.Protected, listed["Personal"].Care);
        Assert.Equal("Finance/Invoices", Place("Acme.txt"));
        Assert.Equal("Ignored", Place("Acme.txt", "Finance"));
    }

    [Fact]
    public void Files_that_need_each_other_all_stay_if_one_of_them_would()
    {
        Folder("Programming/Python");
        Add("bake.py", "import knead");
        Add("knead.py", "print(1)");
        Assert.Equal("Programming/Python", Place("bake.py"));
        Assert.Equal("Ignored", Place("bake.py", "Programming"));
        Assert.Equal("Ignored", Place("knead.py", "Programming/Python"));
    }

    [Fact]
    public void A_second_run_moves_nothing_and_undo_restores_everything()
    {
        Folder("Finance", "Bills");
        Add("Acme.txt", Invoice);
        Add("film.txt", "My watchlist. Movies to see: a film directed by Robin Example, then more films.");
        var before = Snapshot();
        using var history = new History(Data);
        history.SetIgnored(In("Finance"), true);
        history.SetIgnored(In("Bills"), true);

        var run = Plan.Create(_root, Mode.Balanced, [], ignored: history.IgnoredFolders()).Apply(history, new(history));
        Assert.Equal((1, 0), (run.Changed, run.Problems.Count));
        Assert.True(File.Exists(In("Acme.txt")));
        Assert.Empty(Directory.GetFileSystemEntries(In("Finance")));
        Assert.Empty(Plan.Create(_root, Mode.Balanced, [], ignored: history.IgnoredFolders()).Moves);
        new Organizer(history).Undo(run.RunId);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void Subfolders_are_listed_with_how_careful_to_be()
    {
        Folder("apples", "Bananas/Ripe", "Pancakes_files/Inner", "Rocket/Levels/One", "Hidden", "Mixed/Inner/Deep", "Hides/Hidden");
        Add("Pancakes.html", "<p>Hello there</p>");
        Add("Rocket/UnityPlayer.dll", "x");
        Add("Mixed/helper.dll", "x");
        for (var i = 0; i < 4; i++) Add($"Mixed/note {i}.txt", Vague);
        foreach (var hidden in new[] { "Hidden", "Hides/Hidden" }) new DirectoryInfo(In(hidden)).Attributes |= FileAttributes.Hidden;

        Assert.Equal(
            [
                ("apples", Care.Ordinary, false), ("Bananas", Care.Ordinary, true), ("Hides", Care.Ordinary, false), ("Mixed", Care.Unsure, true),
                ("Pancakes_files", Care.Unsure, true), ("Rocket", Care.Protected, false),
            ],
            SubFolders.In(_root, _root).Select(f => (f.Name, f.Care, f.HasSubfolders)));
        Assert.All(SubFolders.In(_root, _root), f => Assert.Equal(f.Care == Care.Ordinary, f.Reason.Length == 0));
        Assert.Equal((In("Bananas/Ripe").Replace('/', '\\'), Care.Ordinary), SubFolders.In(_root, In("Bananas")).Select(f => (f.Path.Replace('/', '\\'), f.Care)).Single());

        // The doubt about a folder also covers what is inside it, at any depth.
        Assert.Equal((Care.Unsure, true), SubFolders.In(_root, In("Mixed")).Select(f => (f.Care, f.HasSubfolders)).Single());
        Assert.Equal(Care.Unsure, SubFolders.In(_root, In("Mixed/Inner")).Single().Care);
        Assert.Equal(Care.Protected, SubFolders.In(_root, In("Rocket/Levels")).Single().Care);
        Assert.Empty(SubFolders.In(_root, In("apples")));
        Assert.Empty(SubFolders.In(_root, In("not there")));
    }

    [Fact]
    public void Links_are_listed_but_not_opened()
    {
        using var pc = new MadeUp.MadeUpPc(15); // has a link
        var link = SubFolders.In(pc.Root, pc.Root).Single(f => f.Name == "Link to elsewhere");
        Assert.Equal((Care.Protected, false), (link.Care, link.HasSubfolders));
    }

    [Fact]
    public void Thousands_of_subfolders_are_listed_quickly()
    {
        for (var i = 0; i < 3000; i++) Folder($"Garden/Plot {i}");
        var timer = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(3000, SubFolders.In(_root, In("Garden")).Count);
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(10), $"Took {timer.Elapsed.TotalSeconds:0.0} seconds");
    }
}
