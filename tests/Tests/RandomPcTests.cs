using FileOrganizer.Engine;
using FileOrganizer.Platform;
using FileOrganizer.Storage;
using FileOrganizer.Tests.MadeUp;

namespace FileOrganizer.Tests;

/// <summary>
/// Rules that must hold on any PC, checked on random made-up ones. A failure names the number of the PC, which always
/// gives the same files. Set MADE_UP_PCS to a range such as 100-199 to check others.
/// </summary>
public sealed class RandomPcTests
{
    public static TheoryData<int> Numbers
    {
        get
        {
            var range = Environment.GetEnvironmentVariable("MADE_UP_PCS")?.Split('-').Select(int.Parse).ToArray() ?? [0, MadeUpPc.NumbersForEveryKind - 1];
            return [.. Enumerable.Range(range[0], range[1] - range[0] + 1)];
        }
    }

    public static TheoryData<string> Kinds => [.. FolderKind.All.Select(k => k.Name)];

    internal static Mode ModeFor(int number) => (Mode)(number / 2 % 3);

    internal static void None(int number, IEnumerable<string> problems)
    {
        var found = problems.Take(8).ToList();
        Assert.True(found.Count == 0, $"Made-up PC {number}, {ModeFor(number)}:\n{string.Join('\n', found)}");
    }

    /// <summary>Organizes the PC, and gives the state before and after.</summary>
    private static (PcSnapshot Before, PcSnapshot After, MoveReport Report) Organize(MadeUpPc pc, History history)
    {
        var before = new PcSnapshot(pc);
        var report = Plan.Create(pc.Root, ModeFor(pc.Number), []).Apply(history, new(history));
        return (before, new(pc), report);
    }

    [Theory]
    [MemberData(nameof(Numbers))]
    public void Nothing_is_lost_and_undo_restores_everything(int number)
    {
        using var pc = new MadeUpPc(number);
        using var history = new History(pc.DataFolder);
        var (before, after, report) = Organize(pc, history);
        Assert.True(report.Changed > 0, $"Made-up PC {number} had nothing to sort");
        None(number, before.LostOrChanged(after));
        // Only loose files are sorted for now, so everything inside a folder must still be there.
        None(number, before.Files.Where(f => f.Contains(Path.DirectorySeparatorChar)).Except(after.Files).Select(f => $"taken out of a folder: {f}"));

        var again = Plan.Create(pc.Root, ModeFor(number), history.Courses());
        // The only files it may still want to move are ones that were refused because the name is taken.
        var taken = report.Problems.Where(p => p.Reason == "a file with that name is already there").Select(p => p.Path).ToHashSet();
        None(number, again.Moves.Where(m => !taken.Contains(m.Path)).Select(m => $"wanted by a second run: {Path.GetFileName(m.Path)}"));
        Assert.Equal(0, again.Apply(history, new(history)).Changed);
        None(number, after.Differences(new(pc)));

        Assert.Equal(report.Changed, new Organizer(history).Undo(report.RunId).Changed);
        None(number, before.Differences(new(pc)));
    }

    [Theory]
    [MemberData(nameof(Numbers))]
    public void Protected_folders_are_never_touched(int number)
    {
        using var pc = new MadeUpPc(number);
        using var history = new History(pc.DataFolder);
        var before = new PcSnapshot(pc);
        var plan = Plan.Create(pc.Root, ModeFor(number), []);
        plan.Apply(history, new(history));
        var after = new PcSnapshot(pc);
        None(number, before.Touched(after, pc, Care.Protected).Concat(before.Separated(after, pc)));

        // Unsure folders may receive files, but only if the plan says so, since that is what the user gets to see.
        None(number, pc.Folders.Where(f => f.Kind.Care == Care.Unsure && before.Changed(after, f.Path) && !plan.UnsureFolders.Keys.Any(u => MadeUpPc.IsIn(u, f.Path)))
            .Select(f => $"touched without telling the user: {f.Path} ({f.Kind})"));
    }

    [Theory]
    [MemberData(nameof(Numbers))]
    public void Ignored_folders_are_never_touched(int number)
    {
        using var pc = new MadeUpPc(number);
        using var history = new History(pc.DataFolder);
        // Ignore the folders that would have received files, where that's most likely to go wrong, and a few others.
        string Existing(string folder) => Directory.Exists(folder) ? folder : Existing(Path.GetDirectoryName(folder)!);
        Directory.CreateDirectory(Path.Combine(pc.Root, "Finance"));
        var random = new Random(number);
        var used = Plan.Create(pc.Root, ModeFor(number), []).Moves.Select(m => Existing(Path.Combine([pc.Root, .. m.Folder])));
        var others = pc.Folders.Select(f => Path.Combine(pc.Root, f.Path)).OrderBy(_ => random.Next()).Take(3);
        var ignored = used.Concat(others).Where(f => f != pc.Root).Distinct().ToList();

        var before = new PcSnapshot(pc);
        var plan = Plan.Create(pc.Root, ModeFor(number), [], ignored: ignored);
        var report = plan.Apply(history, new(history));
        var after = new PcSnapshot(pc);
        None(number, before.LostOrChanged(after));
        None(number, ignored.Select(f => Path.GetRelativePath(pc.Root, f)).Where(f => before.Changed(after, f)).Select(f => $"ignored, but touched: {f}"));

        if (report.RunId > 0) new Organizer(history).Undo(report.RunId);
        None(number, before.Differences(new(pc)));
    }

    [Theory]
    [MemberData(nameof(Numbers))]
    public void Every_folder_gets_the_right_answer_at_any_depth(int number)
    {
        using var pc = new MadeUpPc(number);
        None(number, pc.Folders.SelectMany(made => WithFiles(Path.Combine(pc.Root, made.Path))
            .Select(folder => (Folder: Path.GetRelativePath(pc.Root, folder), made.Kind, Check: FolderCheck.Within(pc.Root, folder)))
            .Where(f => f.Check.Care != f.Kind.Care && !(f.Kind.Care == Care.Ordinary && f.Check.Reason == NextDoor && pc.IsBesideProject(f.Folder)))
            .Select(f => $"{f.Kind} should be {f.Kind.Care}, not {f.Check.Care} ({f.Check.Reason}): {f.Folder}")));
    }

    internal const string NextDoor = "a project next to it might use its files";

    private static IEnumerable<string> WithFiles(string folder) => Directory.EnumerateDirectories(folder, "*", SearchOption.AllDirectories)
        .Prepend(folder).Where(f => Directory.EnumerateFiles(f).Any());

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Every_kind_of_folder_is_recognized(string name)
    {
        var kind = FolderKind.All.Single(k => k.Name == name);
        var root = Directory.CreateTempSubdirectory("made-up-folder-").FullName;
        try
        {
            for (var number = 0; number < 10; number++)
            {
                var all = new FolderWriter(root, new Random(number));
                var folder = all.Folder(kind.Titles is null ? all.Name() : all.Pick(kind.Titles));
                kind.Fill(folder);
                Assert.All(WithFiles(folder.Path), f => Assert.Equal((f, kind.Care), (f, FolderCheck.Within(root, f).Care)));
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void The_same_number_gives_the_same_pc_and_others_differ()
    {
        using var first = new MadeUpPc(15);
        using var same = new MadeUpPc(15);
        using var other = new MadeUpPc(16);
        Assert.Empty(new PcSnapshot(first).Differences(new(same)));
        Assert.Equal(first.Folders.Select(f => (f.Path, f.Kind.Name)), same.Folders.Select(f => (f.Path, f.Kind.Name)));
        Assert.NotEmpty(new PcSnapshot(first).Differences(new(other)));
    }

    [Fact]
    public void Made_up_pcs_cover_every_kind_and_go_deep()
    {
        var seen = new HashSet<FolderKind>();
        var (deepest, longest) = (0, 0);
        for (var number = 0; number < MadeUpPc.NumbersForEveryKind; number++)
        {
            using var pc = new MadeUpPc(number);
            var snapshot = new PcSnapshot(pc);
            seen.UnionWith(pc.Folders.Select(f => f.Kind));
            deepest = Math.Max(deepest, snapshot.Depth);
            longest = Math.Max(longest, snapshot.Files.Max(f => Path.Combine(pc.Root, f).Length));
        }
        Assert.Empty(FolderKind.All.Except(seen));
        Assert.True(deepest >= 25, $"Only {deepest} folders deep");
        Assert.True(longest > 260, $"The longest path has only {longest} letters"); // Windows treats these differently
    }

    /// <summary>Breaks each rule on purpose, to show that the checks would notice.</summary>
    [Fact]
    public void The_checks_notice_every_kind_of_damage()
    {
        using var pc = new MadeUpPc(15);
        var before = new PcSnapshot(pc);
        var game = pc.Folders.First(f => f.Kind.Care == Care.Protected && Directory.EnumerateFiles(Path.Combine(pc.Root, f.Path)).Any());
        var file = Directory.GetFiles(Path.Combine(pc.Root, game.Path))[0];

        PcSnapshot During(Action damage, Action repair)
        {
            damage();
            var after = new PcSnapshot(pc);
            repair();
            Assert.Empty(before.Differences(new(pc)));
            return after;
        }

        var outside = Path.Combine(pc.Root, "moved here " + Path.GetFileName(file));
        var taken = During(() => File.Move(file, outside), () => File.Move(outside, file));
        Assert.NotEmpty(before.Touched(taken, pc, Care.Protected));
        Assert.NotEmpty(before.LostOrChanged(taken)); // the name changed too

        var extra = Path.Combine(pc.Root, game.Path, "stray.txt");
        var added = During(() => File.WriteAllText(extra, "stray"), () => File.Delete(extra));
        Assert.NotEmpty(before.Touched(added, pc, Care.Protected));

        var original = File.ReadAllBytes(file);
        var date = File.GetLastWriteTimeUtc(file);
        var changed = During(() => File.WriteAllText(file, "changed"), () => { File.WriteAllBytes(file, original); File.SetLastWriteTimeUtc(file, date); });
        Assert.NotEmpty(before.LostOrChanged(changed));
        Assert.NotEmpty(before.Touched(changed, pc, Care.Protected));

        var behindLink = Directory.GetFiles(pc.Elsewhere)[0];
        var parked = Path.Combine(pc.Root, Path.GetFileName(behindLink));
        Assert.NotEmpty(before.LostOrChanged(During(() => File.Move(behindLink, parked), () => File.Move(parked, behindLink))));

        using var withPage = new MadeUpPc(Enumerable.Range(0, 50).First(n => { using var p = new MadeUpPc(n); return p.Together.Count > 0; }));
        var side = new PcSnapshot(withPage);
        Assert.Empty(side.Separated(side, withPage));
        var page = Path.Combine(withPage.Root, withPage.Together[0][0]);
        File.Move(page, Path.Combine(Directory.CreateDirectory(Path.Combine(withPage.Root, "Elsewhere now")).FullName, Path.GetFileName(page)));
        Assert.NotEmpty(side.Separated(new(withPage), withPage));

        var folder = Path.Combine(pc.Root, "Empty and new");
        Assert.NotEmpty(before.Differences(During(() => Directory.CreateDirectory(folder), () => Directory.Delete(folder))));
    }
}
