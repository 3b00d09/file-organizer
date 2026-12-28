using System.Diagnostics;
using System.Text;
using FileOrganizer.Core;
using FileOrganizer.Engine;
using FileOrganizer.Platform;
using FileOrganizer.Storage;

namespace FileOrganizer.Tests;

/// <summary>Moving files out of folders the user ticked, on made-up files in a temporary folder.</summary>
public sealed class SortInsideTests : IDisposable
{
    private const string Invoice = "Invoice number, bill to, amount due, subtotal";
    private const string Recipe = "Ingredients: 2 tbsp flour. Preheat the oven. Recipe by Robin Example.";
    private const string Lecture = "Lecture notes for the tutorial. Coursework, semester, seminar, syllabus.";
    private const string Vague = "Hello there, see you soon at the club.";
    private const string Sound = "not really a sound";
    private readonly string _base = Directory.CreateTempSubdirectory("organizer-inside-").FullName;
    private readonly string _root;
    private History _history;

    public SortInsideTests()
    {
        _root = Directory.CreateDirectory(Path.Combine(_base, "Messy")).FullName;
        _history = new History(Data);
    }

    public void Dispose()
    {
        _history.Dispose();
        foreach (var file in Directory.GetFiles(_root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_base, recursive: true);
    }

    private string Data => Path.Combine(_base, "data");
    private string In(string relative) => Path.Combine(_root, relative.Replace('/', '\\'));
    private bool Has(string relative) => File.Exists(In(relative));

    private void Restart()
    {
        _history.Dispose();
        _history = new History(Data);
    }

    private void Add(string path, string text = Invoice)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(In(path))!);
        File.WriteAllText(In(path), text);
    }

    private void Folder(string name) => Directory.CreateDirectory(In(name));

    private static void Link(string link, string to)
    {
        using var made = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, to]) { CreateNoWindow = true, RedirectStandardOutput = true })!;
        made.StandardOutput.ReadToEnd();
        made.WaitForExit();
        Assert.Equal(0, made.ExitCode);
    }

    private Plan Preview(Mode mode, params string[] ticked) =>
        Plan.Create(_root, mode, _history.Courses(), ignored: _history.IgnoredFolders(), inside: ticked.Select(In).ToList(), placed: _history.Placed());

    private MoveReport Apply(Plan plan) => plan.Apply(_history, new(_history));

    /// <summary>Where a file would go, why it stays, or "-" if it wasn't looked at.</summary>
    private static string Place(Plan plan, string path) => plan.Items.SingleOrDefault(i => Path.GetRelativePath(plan.Folder, i.Path).Equals(path.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase)) switch
    {
        null => "-",
        { Outcome: Outcome.Sorted } item => string.Join('/', item.Target),
        var item => item.Outcome.ToString(),
    };

    private string Place(string path, params string[] ticked) => Place(Preview(Mode.Balanced, ticked), path);

    private static bool Goes(string place) => place != "-" && !Enum.TryParse<Outcome>(place, out _);

    /// <summary>Every file with its contents and date, and whether it is read-only, and every folder.</summary>
    private string Snapshot() => string.Join('\n', Directory.GetFileSystemEntries(_root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
        .Select(p => File.Exists(p) ? $"{p}={File.ReadAllText(p)} {File.GetLastWriteTimeUtc(p).Ticks} {File.GetAttributes(p) & FileAttributes.ReadOnly}" : p));

    /// <summary>Organizes, checks that a second run finds nothing to do, and puts everything back.</summary>
    private void ThereAndBack(int expected, params string[] ticked)
    {
        var before = Snapshot();
        var run = Apply(Preview(Mode.Balanced, ticked));
        Assert.Equal((expected, 0), (run.Changed, run.Problems.Count));
        var after = Snapshot();
        Assert.Empty(Preview(Mode.Balanced, ticked).Moves);
        Assert.Equal(after, Snapshot());
        Assert.Equal(expected, new Organizer(_history).Undo(run.RunId).Changed);
        Assert.Equal(before, Snapshot());
    }

    // What may be taken out

    [Fact]
    public void Only_files_below_a_ticked_folder_leave_it()
    {
        Add("Acme.txt");
        Add("Heap/Birch.txt");
        Add("Heap/New folder/Cedar.txt");
        Add("Heap 2/Dogwood.txt");
        Add("Attic/Elder.txt");
        Add("Attic/stuff/Fir.txt");
        Add("Attic/stuff 2/Gum.txt");
        string[] files = ["Acme.txt", "Heap/Birch.txt", "Heap/New folder/Cedar.txt", "Heap 2/Dogwood.txt", "Attic/Elder.txt", "Attic/stuff/Fir.txt", "Attic/stuff 2/Gum.txt"];
        string[] Leaving(params string[] ticked) => files.Where(f => Goes(Place(f, ticked))).ToArray();
        Assert.Equal(["Acme.txt"], Leaving());
        Assert.Equal(["Acme.txt", "Heap/Birch.txt", "Heap/New folder/Cedar.txt"], Leaving("Heap"));
        Assert.Equal(["Acme.txt", "Attic/stuff/Fir.txt"], Leaving("Attic/stuff"));
        Assert.Equal(files, Leaving("Heap", "Heap 2", "Attic"));
        ThereAndBack(3, "Heap");
    }

    [Fact]
    public void Ticks_that_make_no_sense_do_nothing_and_ones_written_differently_work()
    {
        Add("Heap/Birch.txt");
        Directory.CreateDirectory(Path.Combine(_base, "Messy 2"));
        File.WriteAllText(Path.Combine(_base, "Messy 2", "Cedar.txt"), Invoice);
        Assert.Empty(Preview(Mode.Aggressive, "", ".", "..", "../Messy 2", "Gone", "Heap/Gone", "Heap/Birch.txt").Items);
        foreach (var tick in new[] { "HEAP", "heap/", "Heap/../Heap", "./Heap" })
            Assert.Equal(("Finance/Invoices", 1), (Place("Heap/Birch.txt", tick), Preview(Mode.Balanced, tick).Items.Count));
    }

    [Fact]
    public void A_tick_inside_another_tick_counts_each_file_once()
    {
        Add("Heap/Birch.txt");
        Add("Heap/Holiday 2022/Cedar.txt");
        Add("Heap/Holiday 2022/kettle.mp3", Sound);
        foreach (var ticked in new string[][] { ["Heap", "Heap/Holiday 2022"], ["Heap/Holiday 2022", "Heap"], ["Heap", "heap", "Heap/Holiday 2022", "Heap/Holiday 2022/"] })
        {
            var plan = Preview(Mode.Balanced, ticked);
            Assert.Equal(3, plan.Items.Count);
            Assert.Equal("Unsure", Place(plan, "Heap/Holiday 2022/kettle.mp3")); // ticked itself, but "Music" says less about it
        }
        Assert.Equal("Unsure", Place("Heap/Holiday 2022/kettle.mp3", "Heap"));
        ThereAndBack(2, "Heap", "Heap/Holiday 2022");
    }

    [Fact]
    public void Ticking_folders_only_changes_loose_files_by_teaching_courses()
    {
        const string Lecture = "Lecture, tutorial, semester, coursework for BAKE1234. Read BAKE1234 before BAKE1234 starts.";
        Add("kneading.txt", Lecture);
        Add("Acme.txt");
        Add("Zorbing rota part 1.txt", Vague);
        Add("otter.mp3", Sound);
        Add("Heap/BAKE1234 Baking 7Z proving.txt", Lecture);
        Add("Heap/crumbs.txt", Lecture);
        Add("Heap/Acme.txt", Invoice + " again");
        for (var i = 2; i < 5; i++) Add($"Heap/Zorbing rota part {i}.txt");
        string Loose(Plan plan) => string.Join('\n', plan.Items.Where(i => i.From.Count == 0).Select(i => $"{i.Name}: {i.Outcome} {string.Join('/', i.Target)} {i.Score}"));
        foreach (var mode in Enum.GetValues<Mode>())
        {
            // The same as without the tick, if the courses had been known already.
            var plan = Preview(mode, "Heap");
            Assert.Equal("BAKE1234", Assert.Single(plan.Courses).Code);
            Assert.Equal(Loose(Plan.Create(_root, mode, plan.Courses.Select(c => (c.Code, c.Label)).ToList())), Loose(plan));
        }
        Assert.Equal("University", Place("kneading.txt"));
        Assert.StartsWith("University/", Place("kneading.txt", "Heap"));
        foreach (var file in new[] { "Acme.txt", "Zorbing rota part 1.txt", "otter.mp3" }) Assert.Equal(Place(file), Place(file, "Heap"));

        // When both want the same name, the loose file gets it, as it would have without the tick.
        Apply(Preview(Mode.Balanced, "Heap"));
        Assert.Equal(Invoice, File.ReadAllText(In("Finance/Invoices/Acme.txt")));
        Assert.True(Has("Heap/Acme.txt"));
    }

    [Fact]
    public void Files_in_different_folders_never_form_a_set()
    {
        Add("Heap/Zorbing rota part 1.txt", Vague);
        for (var i = 2; i < 5; i++) Add($"Pile/Zorbing rota part {i}.txt");
        Assert.Equal("Unsure", Place("Heap/Zorbing rota part 1.txt", "Heap", "Pile"));
    }

    // What is always left alone

    [Fact]
    public void Nothing_leaves_or_enters_folders_that_must_be_left_alone_even_if_ticked()
    {
        Add("Acme.txt");
        Add("Heap/Otter Quest/UnityPlayer.dll", "x");
        Add("Heap/Otter Quest/Birch.txt");
        Add("Heap/Otter Quest/Notes/More/Cedar.txt");
        Add("Heap/Secret/Dogwood.txt");
        Add("Heap/Secret/Inner/Elder.txt");
        Add("Heap/Mine/Fir.txt");
        Add("Heap/Mine/Inner/Gum.txt");
        Add("Heap/stuff/Hazel.txt");
        new DirectoryInfo(In("Heap/Secret")).Attributes |= FileAttributes.Hidden;
        _history.SetIgnored(In("Heap/Mine"), true);
        var elsewhere = Directory.CreateDirectory(Path.Combine(_base, "Elsewhere", "Inner")).Parent!.FullName;
        File.WriteAllText(Path.Combine(elsewhere, "Ivy.txt"), Invoice);
        File.WriteAllText(Path.Combine(elsewhere, "Inner", "Juniper.txt"), Invoice);
        Link(In("Heap/Shortcut"), elsewhere);
        try
        {
            string[] closed = ["Heap/Otter Quest", "Heap/Otter Quest/Notes", "Heap/Otter Quest/Notes/More", "Heap/Secret", "Heap/Secret/Inner", "Heap/Mine", "Heap/Mine/Inner", "Heap/Shortcut", "Heap/Shortcut/Inner"];
            foreach (var ticked in closed.Select(f => new[] { "Heap", f }).Append(["Heap"]).Append(["Heap", .. closed]))
                Assert.Equal(["Acme.txt", "Hazel.txt"], Preview(Mode.Aggressive, ticked).Moves.Select(m => Path.GetFileName(m.Path)));
            Assert.All(closed, f => Assert.Equal(["Acme.txt"], Preview(Mode.Aggressive, f).Moves.Select(m => Path.GetFileName(m.Path))));

            var left = Preview(Mode.Aggressive, "Heap").LeftFolders.ToDictionary(f => f.Folder, f => f.Reason);
            Assert.Contains("game", left[@"Heap\Otter Quest"]);
            Assert.Contains("link", left[@"Heap\Shortcut"]);
            Assert.DoesNotContain(@"Heap\Free", left.Keys);
            Assert.All(left.Values, r => Assert.NotEmpty(r));
            Assert.Equal([@"Heap\Otter Quest\Notes"], Preview(Mode.Aggressive, "Heap/Otter Quest/Notes").LeftFolders.Select(f => f.Folder));
            ThereAndBack(2, ["Heap", .. closed]);
            Assert.Equal((Invoice, Invoice), (File.ReadAllText(Path.Combine(elsewhere, "Ivy.txt")), File.ReadAllText(Path.Combine(elsewhere, "Inner", "Juniper.txt"))));
        }
        finally
        {
            Directory.Delete(In("Heap/Shortcut")); // only the link
        }
    }

    [Fact]
    public void Folders_in_doubt_only_count_if_they_were_ticked_themselves()
    {
        Add("Heap/Birch.txt");
        foreach (var folder in new[] { "Heap/Odds", "Heap/Odds 2" })
        {
            Add(folder + "/helper.dll", "x");
            Add(folder + "/Inner/Dogwood.txt");
            for (var i = 0; i < 4; i++) Add($"{folder}/Cedar {i}.txt", i == 0 ? Invoice : Vague);
        }
        var plan = Preview(Mode.Balanced, "Heap");
        Assert.Equal(["Birch.txt"], plan.Moves.Select(m => Path.GetFileName(m.Path)));
        Assert.Empty(plan.UnsureSources);
        Assert.All(new[] { @"Heap\Odds", @"Heap\Odds 2" }, f => Assert.NotEmpty(plan.LeftFolders.Single(l => l.Folder == f).Reason));

        plan = Preview(Mode.Balanced, "Heap", "Heap/Odds");
        Assert.Equal(("Finance/Invoices", "-", "-"), (Place(plan, "Heap/Odds/Cedar 0.txt"), Place(plan, "Heap/Odds/Inner/Dogwood.txt"), Place(plan, "Heap/Odds 2/Cedar 0.txt")));
        Assert.False(Goes(Place(plan, "Heap/Odds/helper.dll")));
        var source = Assert.Single(plan.UnsureSources);
        Assert.Equal(@"Heap\Odds", source.Key);
        Assert.NotEmpty(source.Value);
        ThereAndBack(2, "Heap", "Heap/Odds");
    }

    [Theory]
    [InlineData("helper.dll", "x", true)] // the doubt is about everything in it
    [InlineData("knead.py", "print(1)", false)] // the doubt is only about the files next to the script
    public void Nothing_below_a_folder_in_doubt_is_opened_without_a_tick_of_its_own(string odd, string text, bool deeper)
    {
        Add("Heap/Birch.txt");
        Add("Heap/Odds/" + odd, text);
        for (var i = 0; i < 2; i++) Add($"Heap/Odds/Cedar {i}.txt");
        Add("Heap/Odds/Zorbing/Dogwood.txt");
        Assert.Equal(Care.Unsure, FolderCheck.Within(_root, In("Heap/Odds")).Care);
        Assert.Equal(["Birch.txt"], Preview(Mode.Aggressive, "Heap").Moves.Select(m => Path.GetFileName(m.Path)));

        var plan = Preview(Mode.Aggressive, "Heap", "Heap/Odds/Zorbing");
        Assert.Equal(["Birch.txt", "Dogwood.txt"], plan.Moves.Select(m => Path.GetFileName(m.Path)).Order());
        Assert.Equal(deeper ? [@"Heap\Odds\Zorbing"] : [], plan.UnsureSources.Keys);
    }

    [Fact]
    public void Files_that_only_work_side_by_side_stay()
    {
        for (var i = 0; i < 6; i++) Add($"Heap/Plum {i}.txt");
        Add("Heap/Pancakes.html", $"<p>{Recipe}</p><img src=\"Pancakes_files/pan.jpg\">");
        Add("Heap/Pancakes_files/pan.jpg", "x");
        Add("Heap/Pancakes_files/Birch.txt");
        Add("Heap/road trip.m3u", "kettle.mp3\nteapot.mp3");
        Add("Heap/kettle.mp3", Sound);
        Add("Heap/teapot.mp3", Sound);
        Add("Heap/lantern.mp3", Sound);
        Assert.Empty(FolderCheck.Within(_root, In("Heap")).Care == Care.Protected ? ["the folder itself is protected, so this shows nothing"] : Array.Empty<string>());
        var plan = Preview(Mode.Aggressive, "Heap", "Heap/Pancakes_files");
        Assert.All(new[] { "Heap/Pancakes.html", "Heap/kettle.mp3", "Heap/teapot.mp3" }, f => Assert.Equal((f, "Linked"), (f, Place(plan, f))));
        Assert.Equal(("Music", "-"), (Place(plan, "Heap/lantern.mp3"), Place(plan, "Heap/Pancakes_files/Birch.txt")));
        Assert.Equal(7, plan.Moves.Count());
    }

    [Fact]
    public void Code_programs_and_passwords_stay()
    {
        for (var i = 0; i < 12; i++) Add($"Heap/Plum {i}.txt");
        Add("Heap/knead.py", "print(1)");
        Add("Heap/Oven.java", "public class Oven { }");
        Add("Heap/toaster.exe", "MZ and some more letters");
        Add("Heap/logins.txt", "Password: hunter2-example\n" + Invoice);
        Add("Heap/passwords.txt");
        Add("Heap/spare.txt", "Recovery codes. " + Invoice);
        Add("Heap/door.txt", "-----BEGIN PRIVATE KEY-----\n" + Invoice);
        Add("Heap/gate.pem", "-----BEGIN PRIVATE KEY-----\n" + Invoice);
        var plan = Preview(Mode.Aggressive, "Heap");
        Assert.Equal(12, plan.Moves.Count(m => Path.GetFileName(m.Path).StartsWith("Plum"))); // so the folder itself isn't what holds them back
        Assert.Equal(12, plan.Moves.Count());
        Assert.All(new[] { "logins.txt", "passwords.txt", "spare.txt", "door.txt" }, f => Assert.Equal((f, "Private"), (f, Place(plan, "Heap/" + f))));
    }

    // How sure it must be

    [Theory]
    [InlineData("2 tbsp and 2 tsp", Mode.Aggressive, false)] // 78
    [InlineData("Ingredients: tbsp", Mode.Aggressive, true)] // 83
    [InlineData("Ingredients: tbsp", Mode.Balanced, false)]
    [InlineData("Ingredients: preheat", Mode.Balanced, false)] // 86
    [InlineData("Ingredients: tbsp, tsp", Mode.Balanced, true)] // 92
    [InlineData("Ingredients: tbsp, tsp", Mode.Conservative, false)]
    [InlineData("Ingredients: preheat, recipe", Mode.Conservative, true)] // 95
    public void Leaving_a_folder_needs_a_higher_score(string text, Mode mode, bool leaves)
    {
        text += ", and a few more words that say nothing at all";
        Add("Birch.txt", text);
        Add("Heap/Cedar.txt", text);
        var plan = Preview(mode, "Heap");
        Assert.Equal("Recipes", Place(plan, "Birch.txt")); // a loose file with the same words does go
        Assert.Equal(leaves ? "Recipes" : "Unsure", Place(plan, "Heap/Cedar.txt"));
        var least = mode switch { Mode.Conservative => 95, Mode.Balanced => 90, _ => 80 };
        Assert.Equal(leaves, plan.Items.Single(i => i.Name == "Cedar.txt").Score >= least);
    }

    [Theory]
    [InlineData("Heap", true)]
    [InlineData("Heap/New folder (2)", true)]
    [InlineData("Heap/stuff", true)]
    [InlineData("Heap/New folder/misc/New folder (3)", true)]
    [InlineData("Heap/Holiday 2022", false)]
    [InlineData("Heap/Holiday 2022/New folder", false)]
    [InlineData("Heap/New folder/Holiday 2022", false)]
    [InlineData("Heap/New folder/Éclair Club/stuff", false)]
    public void Folders_named_on_purpose_keep_their_files(string folder, bool free)
    {
        Add(folder + "/kettle.mp3", Sound);
        Add(folder + "/crumpet.ttf", "x");
        Add(folder + "/Birch.txt");
        Directory.CreateDirectory(In(folder));
        File.WriteAllBytes(In(folder + "/IMG_2001.jpg"), [0xFF, 0xD8, 0xFF, 1, 2, 3]);
        foreach (var mode in Enum.GetValues<Mode>())
        {
            var plan = Preview(mode, "Heap");
            Assert.Equal(free || mode == Mode.Aggressive ? "Finance/Invoices" : "Unsure", Place(plan, folder + "/Birch.txt"));
            Assert.Equal(free ? ("Music", "Fonts", "Photos") : ("Unsure", "Unsure", "Unsure"),
                (Place(plan, folder + "/kettle.mp3"), Place(plan, folder + "/crumpet.ttf"), Place(plan, folder + "/IMG_2001.jpg")));
        }
    }

    [Theory]
    [InlineData("Week 3 pack", false)]
    [InlineData("Week 3 pack/New folder", true)] // the user ticked only the heap in it
    [InlineData("New folder/Week 3 pack", false)]
    [InlineData("Heap", true)]
    [InlineData("Old mess (2)", true)]
    public void A_ticked_folder_with_a_real_name_only_loses_files_to_a_more_specific_one(string folder, bool free)
    {
        Add(folder + "/Hazel.txt", Lecture); // only fits University as a whole
        Add(folder + "/Birch.txt");
        Add(folder + "/Cedar.txt", Recipe); // a folder without subfolders is as specific as it gets
        Add(folder + "/kettle.mp3", Sound);
        foreach (var mode in Enum.GetValues<Mode>())
        {
            var plan = Preview(mode, folder);
            Assert.Equal(free ? ("University", "Music") : ("Unsure", "Unsure"), (Place(plan, folder + "/Hazel.txt"), Place(plan, folder + "/kettle.mp3")));
            Assert.Equal(("Finance/Invoices", "Recipes"), (Place(plan, folder + "/Birch.txt"), Place(plan, folder + "/Cedar.txt")));
            if (!free) Assert.Equal("It fits no folder that says more about it than \"Week 3 pack\"", plan.Items.Single(i => i.Name == "Hazel.txt").StaysBecause);
            if (!free) Assert.Empty(plan.EmptiedFolders);
        }
    }

    [Theory]
    [InlineData("Birch papers", false)] // half of the words in its name are in the file
    [InlineData("Zorbing club", true)]
    public void A_ticked_folder_keeps_files_that_are_about_its_name(string folder, bool leaves)
    {
        Add(folder + "/Birch.txt");
        foreach (var mode in Enum.GetValues<Mode>()) Assert.Equal(leaves ? "Finance/Invoices" : "Unsure", Place(Preview(mode, folder), folder + "/Birch.txt"));
    }

    [Fact]
    public void There_is_only_one_new_maths_folder()
    {
        const string sums = "Calculus: integral, derivative, matrix, theorem, eigenvalue, differential equation.";
        Add("Acme.txt", sums);
        Assert.Equal("Education/Mathematics", Place("Acme.txt"));
        Add("Heap/Hazel.txt", Lecture + " " + sums);
        Assert.Equal(("Education/Mathematics", "University/Mathematics"), (Place("Acme.txt", "Heap"), Place("Heap/Hazel.txt", "Heap"))); // a tick doesn't change loose files

        Add("Hazel.txt", Lecture + " " + sums);
        Assert.Equal(("University/Mathematics", "University/Mathematics"), (Place("Acme.txt"), Place("Hazel.txt")));
        Folder("Education");
        Assert.Equal("Education/Mathematics", Place("Acme.txt")); // the user has both
        Directory.Delete(In("Education"));
        File.Delete(In("Hazel.txt"));
        Folder("Uni/Maths");
        Assert.Equal("Uni/Maths", Place("Acme.txt"));
        _history.SetIgnored(In("Uni"), true);
        Assert.Equal("Education/Mathematics", Place("Acme.txt"));
    }

    [Theory]
    [InlineData("", "University/Mathematics/Maths 7A")]
    [InlineData("University/Maths 7A", "University/Maths 7A")] // made by version 0.2.0
    [InlineData("Uni/MATHS9871", "Uni/MATHS9871")]
    [InlineData("Uni/Maths", "Uni/Maths/Maths 7A")]
    [InlineData("Uni/Programming/Maths 7A", "Uni/Programming/Maths 7A")] // where the user wants it
    [InlineData("University/Maths 7A;University/Mathematics/Maths 7A", "University/Mathematics/Maths 7A")]
    [InlineData("Maths 7A", "Maths 7A")]
    [InlineData("Maths", "Maths/Maths 7A")]
    public void A_course_has_one_folder_wherever_it_is(string folders, string expected)
    {
        foreach (var folder in folders.Split(';', StringSplitOptions.RemoveEmptyEntries)) Folder(folder);
        for (var i = 1; i <= 3; i++) Add($"MATHS9871 Maths 7A week {i}.txt", $"Lecture notes, semester 1. MATHS9871 Maths 7A.");
        var before = Snapshot();
        var plan = Preview(Mode.Balanced);
        Assert.All(plan.Items, i => Assert.Equal(expected, string.Join('/', i.Target)));
        var run = Apply(plan);
        Assert.Empty(Preview(Mode.Balanced).Moves);
        Add("MATHS9871 Maths 7A week 4.txt", "Lecture notes, semester 1. MATHS9871 Maths 7A.");
        Assert.Equal(expected, Place("MATHS9871 Maths 7A week 4.txt")); // later files join the others
        File.Delete(In("MATHS9871 Maths 7A week 4.txt"));
        new Organizer(_history).Undo(run.RunId);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void A_course_keeps_its_folder_when_other_files_would_change_its_subject()
    {
        for (var i = 1; i <= 3; i++) Add($"ZORB9871 week {i}.txt", "Lecture notes, semester 1. ZORB9871. Calculus: an integral, a derivative, and a matrix.");
        Assert.Equal("University/Mathematics/ZORB9871", Place("ZORB9871 week 1.txt"));
        Apply(Preview(Mode.Balanced));
        for (var i = 4; i <= 6; i++) Add($"ZORB9871 week {i}.txt", "Lecture notes, semester 1. ZORB9871. How to roll down a hill.");
        Assert.Equal("University/Mathematics/ZORB9871", Place("ZORB9871 week 5.txt"));
    }

    [Theory]
    [InlineData("Heap/Birch Homes", "", false)] // the file is about the same thing as its folder
    [InlineData("Heap/Birch Homes/New folder", "", false)]
    [InlineData("Heap/Homes for Cedar", "", true)] // only one word of its name and text
    [InlineData("Heap/Zorbing club", "for zorbing", false)]
    [InlineData("Heap/Zorbing club", "", true)]
    public void Aggressive_leaves_files_that_are_about_their_folder(string folder, string about, bool leaves)
    {
        Add(folder + "/Birch.txt", $"{Invoice} {about}");
        Assert.Equal(leaves ? "Finance/Invoices" : "Unsure", Place(Preview(Mode.Aggressive, "Heap"), folder + "/Birch.txt"));
    }

    [Theory]
    [InlineData("Tax/2022", "Tax", false)]
    [InlineData("Tax/2021-22", "Tax", false)]
    [InlineData("Heap/Zorbing club/2022", "Heap", false)]
    [InlineData("Old stuff/2022", "Old stuff", true)]
    [InlineData("Phone/2019", "Phone", true)]
    [InlineData("Heap/Camera uploads", "Heap", true)]
    [InlineData("Tax/New folder", "Tax", true)]
    public void A_year_belongs_to_the_folder_it_is_in(string folder, string ticked, bool leaves)
    {
        Add(folder + "/Birch.txt");
        Assert.Equal(leaves ? "Finance/Invoices" : "Unsure", Place(folder + "/Birch.txt", ticked));
    }

    [Fact]
    public void A_file_that_fits_the_folder_it_is_in_stays_in_every_mode()
    {
        Add("Kids/Nursery/nursery invoice 1.txt");
        foreach (var mode in Enum.GetValues<Mode>())
            Assert.Equal("Settled", Place(Preview(mode, "Kids", "Kids/Nursery"), "Kids/Nursery/nursery invoice 1.txt"));
    }

    [Theory]
    [InlineData("Finance/Birch.txt", "Finance", "Finance/Invoices")]
    [InlineData("Money/Birch.txt", "Money", "Money/Invoices")] // another name for the same folder
    [InlineData("Finance/Invoices/Birch.txt", "Finance", "stays")]
    [InlineData("Finance/Invoices/Birch.txt", "Finance/Invoices", "stays")]
    [InlineData("Finance/Invoices/Acme/Birch.txt", "Finance", "stays")]
    [InlineData("Finance/Acme/Birch.txt", "Finance", "stays")]
    [InlineData("Finance/Acme/Birch.txt", "Finance/Acme", "stays")]
    [InlineData("Finance/New folder (2)/Birch.txt", "Finance", "Finance/Invoices")] // nobody chose that folder for it
    [InlineData("Finance/New folder (2)/Acme/Birch.txt", "Finance", "stays")]
    [InlineData("Finance/Acme/New folder (2)/Birch.txt", "Finance", "stays")]
    [InlineData("Bike Club/Invoices/Birch.txt", "Bike Club", "stays")]
    [InlineData("Bike Club/Invoices/Birch.txt", "Bike Club/Invoices", "stays")]
    [InlineData("Bike Club/Bills/Birch.txt", "Bike Club", "stays")]
    [InlineData("Heap/Birch.txt", "Heap", "Finance/Invoices")]
    public void A_file_in_the_right_main_folder_only_goes_straight_deeper(string file, string ticked, string place)
    {
        Add(file);
        var found = Place(file, ticked);
        Assert.Equal(place, Goes(found) ? found : "stays");
    }

    // Runs after the first

    [Fact]
    public void Files_the_app_placed_before_stay()
    {
        Add("Heap/Birch.txt");
        Add("Heap/Cedar.txt");
        var plan = Plan.Create(_root, Mode.Aggressive, [], inside: [In("Heap")], placed: [In("HEAP/birch.TXT")]);
        Assert.Equal(("Settled", "Finance/Invoices"), (Place(plan, "Heap/Birch.txt"), Place(plan, "Heap/Cedar.txt")));
    }

    [Fact]
    public void A_second_run_moves_nothing_even_if_the_new_folders_are_ticked_too()
    {
        Folder("Zorbing");
        Add("Zorbing invoice.txt", Invoice + " for zorbing");
        Add("Heap/Birch.txt");
        Add("Heap/Pancakes.txt", Recipe);
        Add("Heap/New folder/kettle.mp3", Sound);
        Add("Heap/Holiday 2022/teapot.mp3", Sound);
        Add("Pile/Birch.txt", Invoice + " too");
        string[] ticked = ["Heap", "Pile", "Zorbing"];
        var run = Apply(Preview(Mode.Balanced, ticked));
        Assert.Empty(run.Problems);
        Assert.True(Has("Pile/Birch.txt"));
        Assert.Equal(4, run.Changed);
        var after = Snapshot();

        Restart();
        foreach (var again in new[] { ticked, [.. Directory.GetDirectories(_root).Select(d => Path.GetFileName(d)!)] })
        {
            var second = Preview(Mode.Balanced, again);
            Assert.Empty(second.Moves);
            Assert.Contains("same name", second.Items.Single(i => i.Path == In("Pile/Birch.txt")).StaysBecause);
            Assert.Equal(0, Apply(second).Changed);
            Assert.Equal(after, Snapshot());
        }
    }

    [Fact]
    public void Files_with_the_same_name_are_never_overwritten()
    {
        Add("Heap/Birch.txt", Invoice + " one");
        Add("Pile/BIRCH.txt", Invoice + " two");
        Add("Stack/birch.TXT", Invoice + " three");
        Add("Finance/Invoices/Cedar.txt", "already here");
        Add("Heap/Cedar.txt", Invoice + " four");
        Add("Pile/Éclair.txt", Invoice + " five");
        Add("Stack/éclair.txt", Invoice + " six");
        var before = Snapshot();
        var run = Apply(Preview(Mode.Balanced, "Heap", "Pile", "Stack"));
        Assert.Equal((2, 0), (run.Changed, run.Problems.Count)); // the preview didn't promise the other four
        Assert.Equal("already here", File.ReadAllText(In("Finance/Invoices/Cedar.txt")));
        foreach (var text in new[] { "one", "two", "three", "four", "five", "six" })
            Assert.Single(Directory.GetFiles(_root, "*", SearchOption.AllDirectories), f => File.ReadAllText(f) == $"{Invoice} {text}");
        Assert.Equal(2, new Organizer(_history).Undo(run.RunId).Changed);
        Assert.Equal(before, Snapshot());
    }

    // Undo

    /// <summary>Five files that leave three folders, two of which are then empty.</summary>
    private Plan Several()
    {
        Add("Acme.txt");
        Add("Heap/Birch.txt");
        Add("Heap/New folder/Cedar.txt");
        Add("Heap/New folder/Pancakes.txt", Recipe);
        Add("Pile/Dogwood.txt");
        Add("Pile/stays.txt", Vague);
        return Preview(Mode.Balanced, "Heap", "Pile");
    }

    [Fact]
    public void Emptied_folders_are_removed_and_undo_brings_them_back()
    {
        var plan = Several();
        var before = Snapshot();
        var made = new DateTime(2019, 5, 4, 3, 2, 1, DateTimeKind.Utc);
        Directory.SetCreationTimeUtc(In("Heap"), made);
        Assert.Equal(["Heap", @"Heap\New folder"], plan.EmptiedFolders);
        var run = Apply(plan);
        Assert.Equal((5, 0), (run.Changed, run.Problems.Count));
        Assert.Equal([In("Heap/New folder"), In("Heap")], run.Removed);
        Assert.False(Directory.Exists(In("Heap")));
        Assert.True(Has("Pile/stays.txt"));
        Restart();
        Assert.Equal(5, new Organizer(_history).Undo(run.RunId).Changed);
        Assert.Equal(before, Snapshot());
        Assert.Equal(made, Directory.GetCreationTimeUtc(In("Heap")));
        Assert.Empty(new Organizer(_history).Undo(run.RunId).Problems); // again changes nothing
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void Only_folders_that_this_run_emptied_are_removed()
    {
        Add("Heap/Birch.txt");
        Add("Heap/stuff/New folder/Cedar.txt"); // "stuff" holds only a folder
        Folder("Heap/misc/temp"); // was empty before
        Add("Pile/Dogwood.txt");
        Add("Pile/desktop.ini", "x");
        File.SetAttributes(In("Pile/desktop.ini"), FileAttributes.Hidden | FileAttributes.System);
        Add("Special/Elder.txt");
        new DirectoryInfo(In("Special")).Attributes |= FileAttributes.ReadOnly; // as Windows marks "Camera Roll"
        Add("Attic/New folder/Fir.txt");
        var before = Snapshot();
        var plan = Preview(Mode.Balanced, "Heap", "Pile", "Special", "Attic/New folder");
        string[] expected = [@"Attic\New folder", @"Heap\stuff", @"Heap\stuff\New folder"];
        Assert.Equal(expected, plan.EmptiedFolders);
        var run = Apply(plan);
        Assert.Equal((5, 0), (run.Changed, run.Problems.Count));
        Assert.Equal(expected, run.Removed.Select(f => Path.GetRelativePath(_root, f)).Order());
        // "Attic" wasn't ticked itself, and nothing hidden is ever deleted.
        Assert.All(new[] { "Heap/misc/temp", "Pile", "Special", "Attic" }, f => Assert.True(Directory.Exists(In(f))));
        new Organizer(_history).Undo(run.RunId);
        Assert.Equal(before, Snapshot());
        new DirectoryInfo(In("Special")).Attributes = FileAttributes.Directory;
    }

    [Fact]
    public void Doubtful_and_loose_folders_are_never_removed()
    {
        Add("Tools/helper.exe", "x");
        Add("Tools/Birch.txt");
        Add("Tools/New folder/Cedar.txt");
        Folder("Empty");
        Add("Acme.txt");
        var plan = Preview(Mode.Balanced, "Tools", "Empty");
        Assert.NotEmpty(plan.UnsureSources);
        File.Delete(In("Tools/helper.exe")); // so it does end up empty
        Assert.Empty(plan.EmptiedFolders);
        var run = Apply(plan);
        Assert.False(Has("Tools/Birch.txt"));
        Assert.Empty(run.Removed);
        Assert.False(Has("Tools/New folder/Cedar.txt"));
        Assert.True(Directory.Exists(In("Tools/New folder")) && Directory.Exists(In("Empty")));
    }

    [Fact]
    public void Folders_that_undo_could_not_make_the_same_again_stay()
    {
        Add("Heap/Birch.txt");
        Add("Pile/Cedar.txt");
        Add("Crate/Elm.txt");
        var mine = new DirectoryInfo(In("Heap"));
        var access = mine.GetAccessControl();
        access.SetAccessRuleProtection(isProtected: true, preserveInheritance: true); // someone chose who may open it
        mine.SetAccessControl(access);
        var plan = Preview(Mode.Balanced, "Heap", "PILE", "Crate");
        Assert.Equal(["Crate", "Pile"], plan.EmptiedFolders); // spelled as it is on disk
        var before = Snapshot();
        var run = Apply(plan);
        Assert.True(Directory.Exists(In("Heap")));
        new Organizer(_history).Undo(run.RunId);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void Only_folders_in_the_preview_are_removed()
    {
        // The loose file gets no place next to one with its name, so "Invoices" ends up empty after all.
        Add("Birch.txt");
        Add("Finance/Invoices/Birch.txt", Recipe);
        Add("Heap/Cedar.txt");
        Add("Heap/other.txt", Vague);
        var plan = Preview(Mode.Balanced, "Finance/Invoices", "Heap");
        Assert.Empty(plan.EmptiedFolders);
        File.Delete(In("Heap/other.txt")); // after the preview
        Assert.Empty(Apply(plan).Removed);
        Assert.True(Directory.Exists(In("Finance/Invoices")) && Directory.Exists(In("Heap")));
        Assert.False(Has("Heap/Cedar.txt"));
    }

    [Fact]
    public void A_folder_brought_back_by_one_file_has_its_old_date()
    {
        var made = new DateTime(2019, 5, 4, 3, 2, 1, DateTimeKind.Utc);
        Add("Heap/Birch.txt");
        Directory.SetCreationTimeUtc(In("Heap"), made);
        var run = Apply(Preview(Mode.Balanced, "Heap")).RunId;
        new Organizer(_history).Undo(run, [_history.Operations(run).Single(o => o.Kind == OperationKind.Move).Id]);
        Assert.Equal(made, Directory.GetCreationTimeUtc(In("Heap")));
    }

    [Fact]
    public void A_folder_stays_if_something_was_put_in_it_or_if_the_run_was_stopped()
    {
        var plan = Several();
        Add("Heap/New folder/new.txt", Vague); // after the preview
        Assert.Empty(Apply(plan).Removed);
        Assert.True(Has("Heap/New folder/new.txt"));

        Add("Crate/Elm.txt");
        Add("Crate/New folder/Fig.txt");
        using var stop = new CancellationTokenSource();
        var organizer = new Organizer(_history) { AfterMove = stop.Cancel };
        var run = Preview(Mode.Balanced, "Crate").Apply(_history, organizer, stop.Token);
        Assert.Equal((1, 1, 0), (run.Changed, run.Stopped, run.Removed.Count));
        Assert.True(Directory.Exists(In("Crate/New folder")));
    }

    [Fact]
    public void Doubts_are_kept_with_the_run_until_its_files_are_back()
    {
        Add("Tools/helper.exe", "x");
        Add("Tools/Birch.txt");
        Add("Acme.txt");
        Assert.Empty(_history.RunsToCheck());
        // Stops right after the first move, so they must have been saved before that.
        Assert.Throws<Crash>(() => Preview(Mode.Balanced, "Tools").Apply(_history, new(_history) { AfterMove = () => throw new Crash() }));
        Restart();
        new Organizer(_history).Recover();
        Assert.Equal(("Tools", true), (_history.Doubts(1).Single().Folder, _history.Doubts(1)[0].IsSource));
        new Organizer(_history).Undo(1);
        Assert.Empty(_history.RunsToCheck());

        var run = Apply(Preview(Mode.Balanced, "Tools")).RunId;
        Restart();
        Assert.Equal([run], _history.RunsToCheck());
        var moves = _history.Operations(run).Where(o => o.Kind == OperationKind.Move).ToList();
        new Organizer(_history).Undo(run, [moves.Single(o => o.From == In("Acme.txt")).Id]);
        Assert.Equal([run], _history.RunsToCheck()); // another file
        new Organizer(_history).Undo(run, [moves.Single(o => o.From == In("Tools/Birch.txt")).Id]);
        Assert.Empty(_history.RunsToCheck());
        _history.Clear();
        Assert.Empty(_history.Doubts(run));
    }

    [Theory]
    [InlineData("Tools", true, "Tools", "Finance", true)]
    [InlineData("tools", true, "Tools", "Finance", true)]
    [InlineData("Tools", true, @"Tools\New folder", "Finance", false)] // each folder is judged by itself
    [InlineData("Finance", false, ".", @"Finance\Invoices", true)]
    [InlineData("Finance", false, ".", "Finance 2", false)]
    [InlineData("Finance", false, "Finance", "Recipes", false)]
    public void A_doubt_is_about_the_right_files(string folder, bool isSource, string from, string to, bool isAbout) =>
        Assert.Equal(isAbout, new Doubt(folder, isSource, "").IsAbout(from, to));

    [Fact]
    public void Putting_back_one_file_brings_back_only_its_folders()
    {
        Add("Heap/stuff/Birch.txt");
        Add("Heap/misc/Cedar.txt");
        var run = Apply(Preview(Mode.Balanced, "Heap"));
        Assert.Equal(3, run.Removed.Count);
        var birch = _history.Operations(run.RunId).Single(o => o.From == In("Heap/stuff/Birch.txt"));
        Assert.Equal(1, new Organizer(_history).Undo(run.RunId, [birch.Id]).Changed);
        Assert.True(Has("Heap/stuff/Birch.txt"));
        Assert.False(Directory.Exists(In("Heap/misc")));
        Directory.Delete(In("Heap"), recursive: true); // the user doesn't want it after all
        new Organizer(_history).Undo(run.RunId);
        Assert.True(Has("Heap/misc/Cedar.txt"));
        Assert.False(Directory.Exists(In("Heap/stuff")));
    }

    [Fact]
    public void A_removed_folder_is_not_restored_over_a_file_a_link_or_a_missing_drive()
    {
        var run = Apply(Several()).RunId;
        var organizer = new Organizer(_history);
        Directory.Move(_root, _root + " unplugged");
        organizer.Undo(run);
        Assert.False(Directory.Exists(_root));
        Directory.Move(_root + " unplugged", _root);

        File.WriteAllText(In("Heap"), "a file now");
        organizer.Undo(run);
        Assert.Equal("a file now", File.ReadAllText(In("Heap")));
        File.Delete(In("Heap"));

        var elsewhere = Directory.CreateDirectory(Path.Combine(_base, "Elsewhere")).FullName;
        Link(In("Heap"), elsewhere);
        organizer.Undo(run);
        Assert.Empty(Directory.GetFileSystemEntries(elsewhere));
        Directory.Delete(In("Heap"));

        organizer.Undo(run);
        Assert.True(Has("Heap/New folder/Cedar.txt") && Has("Heap/Birch.txt"));
    }

    private sealed class Crash : Exception;

    /// <summary>Stops the app after each possible change, while organizing and while undoing.</summary>
    [Fact]
    public void Crashes_never_lose_track_of_removed_folders()
    {
        Organizer Crashing(int changes) => new(_history) { AfterMove = () => { if (--changes == 0) throw new Crash(); } };
        Several();
        var before = Snapshot();
        for (var at = 1; at <= 7; at++) // five files and two folders
        {
            Assert.Throws<Crash>(() => Preview(Mode.Balanced, "Heap", "Pile").Apply(_history, Crashing(at)));
            Restart();
            new Organizer(_history).Recover();
            var run = _history.Runs()[^1].Id;
            Assert.Equal(at > 5 ? at - 5 : 0, _history.Operations(run).Count(o => o is { Kind: OperationKind.RemoveFolder, Status: OperationStatus.Done }));
            new Organizer(_history).Undo(run);
            Assert.Equal(before, Snapshot());

            run = Apply(Preview(Mode.Balanced, "Heap", "Pile")).RunId;
            Assert.Throws<Crash>(() => Crashing(at).Undo(run));
            Restart();
            new Organizer(_history).Recover();
            new Organizer(_history).Undo(run);
            Assert.Equal(before, Snapshot());
            Assert.Empty(_history.Unfinished());
        }
    }

    [Fact]
    public void Each_file_can_be_put_back_by_itself()
    {
        var plan = Several();
        var before = Snapshot();
        var run = Apply(plan).RunId;
        foreach (var move in _history.Operations(run).Where(o => o.Kind == OperationKind.Move))
        {
            Assert.False(File.Exists(move.From));
            Assert.Equal(1, new Organizer(_history).Undo(run, [move.Id]).Changed);
            Assert.True(File.Exists(move.From) && !File.Exists(move.To));
        }
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void Undo_does_not_overwrite_what_took_the_old_place()
    {
        Add("Heap/Birch.txt");
        var run = Apply(Preview(Mode.Balanced, "Heap")).RunId;
        Add("Heap/Birch.txt", "a newer file");
        Assert.Single(new Organizer(_history).Undo(run).Problems);
        Assert.Equal(("a newer file", Invoice), (File.ReadAllText(In("Heap/Birch.txt")), File.ReadAllText(In("Finance/Invoices/Birch.txt"))));

        Directory.Delete(In("Heap"), recursive: true);
        File.WriteAllText(In("Heap"), "a file with the name of the folder");
        Assert.Single(new Organizer(_history).Undo(run).Problems);
        Assert.Equal(Invoice, File.ReadAllText(In("Finance/Invoices/Birch.txt")));
        File.Delete(In("Heap"));
        Assert.Equal(1, new Organizer(_history).Undo(run).Changed);
        Assert.True(Has("Heap/Birch.txt"));
    }

    private Organizer CrashAfter(int moves)
    {
        var count = 0;
        return new(_history) { AfterMove = () => { if (++count == moves) throw new Crash(); } };
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void A_crash_after_any_move_can_be_undone(int moves)
    {
        var plan = Several();
        var before = Snapshot();
        Assert.Throws<Crash>(() => plan.Apply(_history, CrashAfter(moves)));
        Restart();
        new Organizer(_history).Recover();
        var run = Assert.Single(_history.Runs()).Id;
        // Emptied folders that the user then deletes, and another crash while putting things back.
        foreach (var folder in new[] { "Heap/New folder", "Heap" }.Select(In))
            if (Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Length == 0) Directory.Delete(folder, recursive: true);
        Assert.Throws<Crash>(() => CrashAfter((moves + 1) / 2).Undo(run));
        Restart();
        new Organizer(_history).Recover();
        new Organizer(_history).Undo(run);
        Assert.Equal(before, Snapshot());
        Assert.Equal(0, new Organizer(_history).Recover());
    }

    [Fact]
    public void Stopping_halfway_can_be_undone()
    {
        var plan = Several();
        var before = Snapshot();
        using var stop = new CancellationTokenSource();
        var run = plan.Apply(_history, new(_history) { AfterMove = stop.Cancel }, stop.Token);
        Assert.Equal(1, run.Changed);
        new Organizer(_history).Undo(run.RunId);
        Assert.Equal(before, Snapshot());
    }

    // Changes between the preview and the move

    [Theory]
    [InlineData("it becomes a game", "protected")]
    [InlineData("the folder above it becomes a game", "protected")]
    [InlineData("it becomes doubtful", "has changed")]
    [InlineData("it is hidden", "protected")]
    [InlineData("it is ignored", "ignore")]
    [InlineData("the folder above it is ignored", "ignore")]
    [InlineData("another file needs it now", "need")]
    [InlineData("the file is edited", "changed")]
    [InlineData("the file is replaced", "different file")]
    [InlineData("the file is deleted", "no longer there")]
    public void What_changed_after_the_preview_is_refused(string change, string reason)
    {
        Add("Heap/New folder/Birch.txt");
        for (var i = 0; i < 4; i++) Add($"Heap/New folder/stays {i}.txt", Vague);
        Add("Pile/Cedar.txt");
        var plan = Preview(Mode.Balanced, "Heap", "Pile");
        Assert.Equal(2, plan.Moves.Count());
        switch (change)
        {
            case "it becomes a game": Add("Heap/New folder/UnityPlayer.dll", "x"); break;
            case "the folder above it becomes a game": Add("Heap/UnityPlayer.dll", "x"); break;
            case "it becomes doubtful": Add("Heap/New folder/helper.dll", "x"); break;
            case "it is hidden": new DirectoryInfo(In("Heap/New folder")).Attributes |= FileAttributes.Hidden; break;
            case "it is ignored": _history.SetIgnored(In("Heap/New folder"), true); break;
            case "the folder above it is ignored": _history.SetIgnored(In("Heap"), true); break;
            case "another file needs it now": Add("Heap/New folder/page.html", "<a href=\"Birch.txt\">Birch</a>"); break;
            case "the file is edited": File.AppendAllText(In("Heap/New folder/Birch.txt"), " and more"); break;
            case "the file is replaced": File.Move(In("Heap/New folder/Birch.txt"), In("Heap/New folder/kept.txt")); Add("Heap/New folder/Birch.txt"); break;
            case "the file is deleted": File.Delete(In("Heap/New folder/Birch.txt")); break;
        }
        var before = Snapshot();
        var run = Apply(plan);
        var problem = Assert.Single(run.Problems);
        Assert.Equal((1, In("Heap/New folder/Birch.txt")), (run.Changed, problem.Path));
        Assert.Contains(reason, problem.Reason);
        Assert.True(Has("Finance/Invoices/Cedar.txt"));
        new Organizer(_history).Undo(run.RunId);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void A_folder_that_was_swapped_for_a_link_after_the_preview_is_left_alone()
    {
        Add("Heap/New folder/Birch.txt");
        var plan = Preview(Mode.Balanced, "Heap");
        var elsewhere = Path.Combine(_base, "Elsewhere");
        Directory.Move(In("Heap/New folder"), elsewhere); // the same files, now reached through a link
        Link(In("Heap/New folder"), elsewhere);
        try
        {
            Assert.Equal((0, 1), (Apply(plan).Changed, Apply(plan).Problems.Count));
            Assert.True(File.Exists(Path.Combine(elsewhere, "Birch.txt")));
        }
        finally
        {
            Directory.Delete(In("Heap/New folder")); // only the link
        }
    }

    // Unusual files and names

    [Fact]
    public void Very_deep_folders_and_long_paths_work()
    {
        var folder = "Heap/" + string.Join('/', Enumerable.Range(0, 40).Select(i => $"New folder ({i})"));
        Add(folder + "/Birch.txt");
        Add(folder + "/kettle.mp3", Sound);
        var name = new string('b', 200) + ".txt";
        Add(folder + "/" + name);
        Assert.True(In(folder + "/" + name).Length > 700);
        ThereAndBack(3, "Heap");

        var before = Snapshot();
        var run = Apply(Preview(Mode.Balanced, "Heap")).RunId;
        Assert.False(Directory.Exists(In("Heap")));
        new Organizer(_history).Undo(run);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void Read_only_files_stay_read_only_and_files_in_use_stay()
    {
        Add("Heap/Birch.txt");
        Add("Heap/open.txt");
        Add("Heap/locked.txt");
        File.SetAttributes(In("Heap/Birch.txt"), FileAttributes.ReadOnly);
        var before = Snapshot();
        MoveReport run;
        using (new FileStream(In("Heap/open.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
        using (new FileStream(In("Heap/locked.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
            run = Apply(Preview(Mode.Balanced, "Heap"));
        Assert.Equal((1, "open.txt"), (run.Changed, Path.GetFileName(Assert.Single(run.Problems).Path)));
        Assert.True(Has("Heap/open.txt") && Has("Heap/locked.txt"));
        Assert.True(File.GetAttributes(In("Finance/Invoices/Birch.txt")).HasFlag(FileAttributes.ReadOnly));
        new Organizer(_history).Undo(run.RunId);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void Odd_names_work()
    {
        string[] files = ["Heap/Été 🍞/Crème brûlée 🥐.txt", "Heap/日本 パン/請求 パン.txt", "Heap/ leading/ spaces first.txt", "Heap/dots.. in/a..b...txt",
            "Heap/100% & (co) [x]; 'y'/#1 $a ^b, {c}!.txt", "Heap/E\u0301clair/E\u0301clat.txt", "Heap/no space before type .txt"];
        foreach (var file in files) Add(file);
        Assert.All(files, f => Assert.Equal((f, "Finance/Invoices"), (f, Place(f, Path.GetDirectoryName(f)!))));
        ThereAndBack(files.Length, files.Select(f => Path.GetDirectoryName(f)!).ToArray());
    }

    /// <summary>Windows drops a space or dot at the end of a name, so "Rota " can be mistaken for "Rota".</summary>
    [Theory]
    [InlineData("Rota ")]
    [InlineData("Rota.")]
    public void A_folder_whose_name_ends_in_a_space_or_dot_is_not_mistaken_for_another(string odd)
    {
        Add("Heap/Rota/Birch.txt");
        Add("Heap/Cedar.txt");
        var exact = @"\\?\" + In("Heap") + @"\" + odd;
        Directory.CreateDirectory(exact);
        File.WriteAllText(exact + @"\Dogwood.txt", Invoice);
        try
        {
            var plan = Preview(Mode.Balanced, "Heap", "Heap/Rota");
            Assert.Equal(["Birch.txt", "Cedar.txt"], plan.Items.Select(i => i.Name).Order());
            Assert.NotEmpty(plan.LeftFolders.Single(f => f.Folder == @"Heap\" + odd).Reason);
            var listed = SubFolders.In(_root, In("Heap")).ToDictionary(f => f.Name, f => (f.Care, f.HasSubfolders));
            Assert.Equal(((Care.Protected, false), (Care.Ordinary, false)), (listed[odd], listed["Rota"]));
            _history.SetIgnored(In("Heap/Rota"), true);
            plan = Preview(Mode.Balanced, "Heap", "Heap/Rota");
            Assert.Equal(["Cedar.txt"], plan.Items.Select(i => i.Name));
            var run = Apply(plan);
            Assert.Equal((1, true, true), (run.Changed, Has("Heap/Rota/Birch.txt"), File.Exists(exact + @"\Dogwood.txt")));
            new Organizer(_history).Undo(run.RunId);
            Assert.Equal((true, Invoice), (Has("Heap/Cedar.txt"), File.ReadAllText(exact + @"\Dogwood.txt")));
        }
        finally
        {
            Directory.Delete(exact, recursive: true);
        }
    }

    /// <summary>Without the folder "Finance", Windows can't open "Finance " at all. With it, it opens the wrong one.</summary>
    [Theory]
    [InlineData("Finance ", false)]
    [InlineData("Finance ", true)]
    [InlineData("Finance.", false)]
    [InlineData("Finance.", true)]
    public void A_destination_whose_name_ends_in_a_space_or_dot_gets_nothing(string odd, bool both)
    {
        Add("Birch.txt");
        Add("Heap/Cedar.txt");
        if (both) Add("Finance/kept.txt", Vague);
        var exact = @"\\?\" + _root + @"\" + odd;
        Directory.CreateDirectory(exact);
        File.WriteAllText(exact + @"\Dogwood.txt", Invoice);
        try
        {
            var run = Apply(Preview(Mode.Balanced, "Heap"));
            Assert.Equal((2, 0), (run.Changed, run.Problems.Count));
            Assert.True(Has("Finance/Invoices/Birch.txt") && Has("Finance/Invoices/Cedar.txt"));
            Assert.Equal([exact + @"\Dogwood.txt"], Directory.GetFileSystemEntries(exact));
            Assert.Equal(2, new Organizer(_history).Undo(run.RunId).Changed);
            Assert.True(Has("Birch.txt") && Has("Heap/Cedar.txt") && File.Exists(exact + @"\Dogwood.txt"));
            Assert.Equal(both, Has("Finance/kept.txt"));
        }
        finally
        {
            Directory.Delete(exact, recursive: true);
        }
    }

    /// <summary>"Birch.txt " can't be opened by that name, and next to a "Birch.txt" it would be mistaken for it.</summary>
    [Theory]
    [InlineData("Birch.txt ", false)]
    [InlineData("Birch.txt ", true)]
    [InlineData("Birch.txt.", false)]
    [InlineData("Birch.txt.", true)]
    public void A_file_whose_name_ends_in_a_space_or_dot_stays(string odd, bool both)
    {
        Folder("Heap");
        var exact = new[] { _root, In("Heap") }.Select(f => @"\\?\" + f + @"\" + odd).ToList();
        foreach (var file in exact) File.WriteAllText(file, Invoice + " in the odd one");
        if (both) Add("Birch.txt");
        if (both) Add("Heap/Birch.txt", Invoice + " again");
        try
        {
            var plan = Preview(Mode.Balanced, "Heap");
            Assert.DoesNotContain(plan.Items, i => i.Name == odd);
            Assert.Equal(both ? 1 : 0, plan.Items.Count(i => i.From.Count == 0 && i.Outcome == Outcome.Sorted));
            var run = Apply(plan);
            Assert.All(exact, f => Assert.Equal(Invoice + " in the odd one", File.ReadAllText(f)));
            if (run.RunId > 0) Assert.Equal(1, new Organizer(_history).Undo(run.RunId).Changed); // both have the same name, so only one moved
            Assert.Equal((both, both), (Has("Birch.txt"), Has("Heap/Birch.txt")));
        }
        finally
        {
            foreach (var file in exact) File.Delete(file);
        }
    }

    [Fact]
    public void Dates_and_contents_do_not_change()
    {
        Add("Heap/Birch.txt", Invoice + " Éclair 🥐");
        var date = new DateTime(2003, 4, 5, 6, 7, 8, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(In("Heap/Birch.txt"), date);
        var bytes = File.ReadAllBytes(In("Heap/Birch.txt"));
        Apply(Preview(Mode.Balanced, "Heap"));
        Assert.Equal((date, Encoding.UTF8.GetString(bytes)), (File.GetLastWriteTimeUtc(In("Finance/Invoices/Birch.txt")), File.ReadAllText(In("Finance/Invoices/Birch.txt"))));
    }
}
