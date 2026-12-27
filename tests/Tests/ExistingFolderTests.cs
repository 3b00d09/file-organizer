using FileOrganizer.Engine;
using FileOrganizer.Platform;
using FileOrganizer.Storage;

namespace FileOrganizer.Tests;

/// <summary>Sorts made-up files next to folders that already exist, in a temporary folder.</summary>
public sealed class ExistingFolderTests : IDisposable
{
    private const string Invoice = "Invoice number, bill to, amount due, subtotal";
    private const string Recipe = "Ingredients: 2 tbsp flour. Preheat the oven. Recipe by Robin Example.";
    private readonly string _base = Directory.CreateTempSubdirectory("organizer-folders-").FullName;
    private readonly string _root;

    public ExistingFolderTests() => _root = Directory.CreateDirectory(Path.Combine(_base, "Messy")).FullName;

    public void Dispose() => Directory.Delete(_base, recursive: true);

    private void Folder(params string[] names)
    {
        foreach (var name in names) Directory.CreateDirectory(Path.Combine(_root, name));
    }

    private void Add(string path, string text) => File.WriteAllText(Path.Combine(_root, path), text);

    private string Place(string name, Mode mode = Mode.Balanced)
    {
        var item = Plan.Create(_root, mode, []).Items.Single(i => i.Name == name);
        return item.Outcome == Core.Outcome.Sorted ? string.Join('/', item.Target) : item.Outcome.ToString();
    }

    [Theory]
    [InlineData("bills", "bills")]
    [InlineData("My Invoices", "My Invoices")]
    [InlineData("money", "money/Invoices")]
    [InlineData("Finance/bill", "Finance/bill")]
    [InlineData("Documents/Finances", "Documents/Finances/Invoices")]
    [InlineData("Old bills", "Finance/Invoices")]
    [InlineData("New folder (2)", "Finance/Invoices")]
    [InlineData("Bills 2019", "Finance/Invoices")]
    [InlineData("Bike Club/Invoices", "Finance/Invoices")]
    [InlineData("Archive/Invoices", "Finance/Invoices")]
    [InlineData("Kitchen", "Finance/Invoices")]
    public void Categories_use_a_fitting_folder(string existing, string expected)
    {
        Folder(existing);
        Add("Acme.txt", Invoice);
        Assert.Equal(expected, Place("Acme.txt"));
    }

    [Fact]
    public void The_exact_name_beats_a_similar_one()
    {
        Folder("Bills", "Invoices");
        Add("Acme.txt", Invoice);
        Assert.Equal("Invoices", Place("Acme.txt"));
    }

    [Fact]
    public void A_folder_full_of_something_else_is_not_used()
    {
        Folder("Bills");
        for (var i = 0; i < 3; i++) Add($"Bills/{(char)('a' + i)}.txt", Recipe);
        Add("Acme.txt", Invoice);
        Assert.Equal("Finance/Invoices", Place("Acme.txt"));
    }

    [Theory]
    [InlineData("package.json")]
    [InlineData("engine.dll")]
    [InlineData("Thing.sln")]
    public void Projects_and_apps_are_not_used(string marker)
    {
        Folder("Bills", "Sourdough Club/Invoices");
        Add("Bills/" + marker, "x");
        Add("Sourdough Club/" + marker, "x");
        Add("Acme.txt", Invoice);
        Add("Sourdough club notes.txt", "Hello there, see you soon at the club.");
        Assert.Equal("Finance/Invoices", Place("Acme.txt"));
        Assert.Equal("Unsure", Place("Sourdough club notes.txt"));
    }

    [Fact]
    public void Nothing_is_moved_into_a_project_with_the_same_name()
    {
        Folder("Finance");
        Add("Finance/package.json", "{}");
        Add("Acme.txt", Invoice);
        var plan = Plan.Create(_root, Mode.Balanced, []);
        using var history = new History(Path.Combine(_base, "data"));
        var report = plan.Apply(history, new Organizer(history));
        Assert.Equal(0, report.Changed);
        Assert.Contains("code project", Assert.Single(report.Problems).Reason);
    }

    [Fact]
    public void A_folder_made_for_something_specific_takes_files_named_after_it()
    {
        Folder("Sourdough Club", "Zorbing stuff");
        Add("sourdough_club invoice.txt", Invoice);
        Add("SourdoughClub rota.txt", "Hello there, see you soon at the club.");
        Add("Zorbing rota.txt", "Hello there, see you soon on the hill.");
        Add("Zorbing leaflet.txt", "Zorbing is fun, so come and join us.");
        Add("Acme.txt", Invoice);
        Assert.Equal("Sourdough Club", Place("sourdough_club invoice.txt", Mode.Conservative));
        Assert.Equal("Sourdough Club", Place("SourdoughClub rota.txt"));
        Assert.Equal("Zorbing stuff", Place("Zorbing rota.txt"));
        Assert.Equal("Unsure", Place("Zorbing rota.txt", Mode.Conservative)); // only one shared word
        Assert.Equal("Zorbing stuff", Place("Zorbing leaflet.txt", Mode.Conservative));
        Assert.Equal("Finance/Invoices", Place("Acme.txt"));
    }

    [Fact]
    public void Conservative_falls_back_to_the_category()
    {
        Folder("Zorbing");
        Add("Zorbing 1.txt", Invoice);
        Assert.Equal("Zorbing", Place("Zorbing 1.txt"));
        Assert.Equal("Finance/Invoices", Place("Zorbing 1.txt", Mode.Conservative));
    }

    [Fact]
    public void Common_words_unclear_matches_and_secrets_stay_out()
    {
        Folder("Final", "Work", "2024", "Zorbing", "Zorbing stuff", "Sourdough");
        const string text = "Hello there, see you soon at the club.";
        foreach (var name in new[] { "final v2.txt", "work things.txt", "2024 list.txt", "Zorbing rota.txt" })
        {
            Add(name, text);
            Assert.Equal("Unsure", Place(name));
        }
        Add("Sourdough login.txt", "password: hunter2-example");
        Assert.Equal("Private", Place("Sourdough login.txt"));
    }

    [Theory]
    [InlineData(Mode.Conservative)]
    [InlineData(Mode.Balanced)]
    [InlineData(Mode.Aggressive)]
    public void A_second_run_moves_nothing_and_undo_restores_everything(Mode mode)
    {
        Folder("Bills", "Sourdough Club", "Zorbing", "Old bills", "uni");
        Add("Bills/kept.txt", Invoice);
        Add("Acme.txt", Invoice);
        Add("Zorbing 1.txt", Invoice);
        Add("Zorbing rota.txt", "Hello there, see you soon on the hill.");
        Add("Sourdough club rota.txt", "Hello there, see you soon at the club.");
        Add("Movies to see.txt", "Hello there, see you soon at the cinema.");
        Add("Baking7Z_BAKING9876.txt", "Baking 7Z (BAKING9876). Learning outcomes. Semester 1. Assessment.");
        Add("7Z handout.txt", "Lecture, tutorial, semester. Hello there.");
        Add("film.txt", "My watchlist. Movies to see: a film directed by Robin Example, then more films.");
        Add("bread.py", "import flour");
        var before = Snapshot();

        using var history = new History(Path.Combine(_base, "data"));
        var organizer = new Organizer(history);
        var first = Plan.Create(_root, mode, history.Courses()).Apply(history, organizer);
        Assert.True(first.Changed >= 5);
        Assert.Empty(first.Problems);
        Assert.True(File.Exists(Path.Combine(_root, "Bills", "Acme.txt")));
        Assert.True(File.Exists(Path.Combine(_root, "Bills", "kept.txt")));
        Assert.False(Directory.Exists(Path.Combine(_root, "University")));
        Assert.Empty(Plan.Create(_root, mode, history.Courses()).Moves);

        organizer.Undo(first.RunId);
        Assert.Equal(before, Snapshot());
    }

    private string Snapshot() => string.Join('\n', Directory.GetFileSystemEntries(_root, "*", SearchOption.AllDirectories)
        .Order(StringComparer.Ordinal).Select(p => File.Exists(p) ? $"{p}={File.ReadAllText(p)}" : p));
}
