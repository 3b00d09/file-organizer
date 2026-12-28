using FileOrganizer.Core;
using FileOrganizer.Engine;
using FileOrganizer.Platform;
using FileOrganizer.Storage;
using FileOrganizer.Tests.MadeUp;
using static FileOrganizer.Tests.RandomPcTests;
using static FileOrganizer.Tests.RandomSortInsideTests;

namespace FileOrganizer.Tests;

/// <summary>
/// What must hold on any PC when the user ticks folders to sort inside, checked on the same made-up ones as
/// <see cref="RandomPcTests"/>. They are split into classes so that they can run at the same time.
/// </summary>
public sealed class RandomSortInsideTests
{
    // Names in the made-up PCs that say nothing about what is in a folder, and folders for a type of file.
    private static readonly HashSet<string> Empty = new(StringComparer.OrdinalIgnoreCase)
    {
        "Old stuff", "Backup", "From old laptop", "Documents", "2019", "Archive", "Sort later", "New folder", "Copy of Desktop", "Stuff", "asdf",
        "misc", "To sort", "Random", "Dump", "Unsorted", "Assorted", "Downloads old", "Desktop stuff", "Old backup", "Export", "empty", "temp", "output",
        "Camera", // where phones put everything
    };
    private static readonly HashSet<string> OnlyType = [".jpg", ".png", ".mp3", ".ogg", ".wav", ".mp4", ".ttf", ".stl", ".rar", ".exe"];
    private static readonly HashSet<string> Code = [".py", ".js", ".java", ".c", ".h", ".rs", ".php", ".bat", ".ipynb", ".jar", ".dll"];

    private static readonly HashSet<string> Broad = ["University", "Education", "Programming", "Finance", "Career", "Personal"];

    // "Stuff (2)" is a second folder with that name.
    private static bool SaysNothing(string name) => Empty.Contains(System.Text.RegularExpressions.Regex.Replace(name, @" \(\d+\)$", ""));

    // "Pictures" only says what type its files have, so it isn't a reason to keep them there.
    private static bool Tells(string name) => !SaysNothing(name) && name != "Pictures";

    /// <summary>Different ways to tick folders, as paths below the PC.</summary>
    private static IEnumerable<IReadOnlyList<string>> Ticks(MadeUpPc pc, PcSnapshot before)
    {
        var random = new Random(pc.Number);
        yield return before.Folders.Where(_ => random.Next(4) == 0).ToList();
        yield return before.Folders.Where(f => pc.Number % 2 == 0 || !f.Contains('\\')).ToList(); // everything, or only the topmost ones
        // Half of the unsure folders at a time, to see that ticking one doesn't open another.
        var unsure = pc.Folders.Where(f => f.Kind.Care == Care.Unsure).ToList();
        foreach (var half in new[] { 0, 1 })
            if (unsure.Where((_, i) => i % 2 == half).ToList() is { Count: > 0 } chosen) yield return before.Folders.Where(f => chosen.Any(u => MadeUpPc.IsIn(f, u.Path))).ToList();
    }

    internal static Plan Preview(MadeUpPc pc, History history, IEnumerable<string> ticked) => Plan.Create(pc.Root, ModeFor(pc.Number), history.Courses(),
        ignored: history.IgnoredFolders(), inside: ticked.Select(f => Path.Combine(pc.Root, f)).ToList(), placed: history.Placed());

    /// <summary>What a run did that it never may, going by the made-up PC's own right answers.</summary>
    private static IEnumerable<string> Mistakes(MadeUpPc pc, Plan plan, PcSnapshot before, PcSnapshot after, IReadOnlyList<Operation> done, IReadOnlyList<string> ticked)
    {
        foreach (var problem in before.LostOrChanged(after).Concat(before.Touched(after, pc, Care.Protected)).Concat(before.Separated(after, pc))) yield return problem;
        foreach (var folder in before.Folders.Except(after.Folders))
        {
            if (!plan.EmptiedFolders.Contains(folder)) yield return $"removed without telling the user: {folder}";
            if (!before.Files.Any(f => MadeUpPc.IsIn(f, folder))) yield return $"removed, but it was empty before: {folder}";
            if (pc.CareOf(folder) != Care.Ordinary) yield return $"removed, but it needs care: {folder}";
            if (!ticked.Any(t => MadeUpPc.IsIn(folder, t))) yield return $"removed, but it wasn't ticked: {folder}";
        }

        string Below(string path) => Path.GetRelativePath(pc.Root, path);
        var moves = done.Select(o => (From: Below(o.From), To: Below(o.To))).ToList();
        foreach (var file in before.Files.Except(after.Files).Except(moves.Select(m => m.From))) yield return $"moved without a record: {file}";

        foreach (var (file, to) in moves.Where(m => m.From.Contains('\\')))
        {
            var folder = Path.GetDirectoryName(file)!;
            var type = Path.GetExtension(file).ToLowerInvariant();
            var move = $"{file} -> {to}";
            // The closest folder above it that was ticked. The names below that one count.
            var tick = ticked.Where(t => MadeUpPc.IsIn(folder, t)).MaxBy(t => t.Length);
            if (tick is null)
            {
                yield return $"taken out of a folder that wasn't ticked: {move}";
                continue;
            }
            if (pc.CareOf(folder) == Care.Unsure)
            {
                if (tick != folder) yield return $"taken out of an unsure folder that wasn't ticked itself: {move}";
                if (string.IsNullOrEmpty(plan.UnsureSources.GetValueOrDefault(folder))) yield return $"taken out of an unsure folder without telling the user: {move}";
            }
            if (Path.GetFileName(file) == "logins.txt") yield return $"passwords moved: {move}";
            if (Code.Contains(type) || (type == ".exe" && !file.Contains("setup") && !file.Contains("install"))) yield return $"code or a program moved: {move}";

            // A folder with the same name as the file was made for it. Otherwise only its type speaks for moving it.
            var target = Path.GetDirectoryName(to)!;
            if (Path.GetFileName(file).Contains(Path.GetFileName(target), StringComparison.OrdinalIgnoreCase)) continue;
            // The names from the ticked folder on, with that one.
            var fromTick = folder[(tick.LastIndexOf('\\') + 1)..].Split('\\');
            if (Broad.Contains(target) && fromTick.FirstOrDefault(Tells) is { } named && !MadeUpPc.IsIn(target, folder))
                yield return $"moved to a folder that says less than \"{named}\": {move}";
            if (OnlyType.Contains(type) && fromTick.FirstOrDefault(Tells) is { } telling)
                yield return $"moved for its type only, out of \"{telling}\": {move}";
            // Already in the right main folder, and in one of the user's own folders there.
            var names = folder.Split('\\');
            var main = names.TakeWhile(SaysNothing).Count() + 1;
            if (names.Length > main && MadeUpPc.IsIn(target, Path.Combine(names[..main])) && names.Skip(main).Any(n => !SaysNothing(n)) && !MadeUpPc.IsIn(target, folder))
                yield return $"moved sideways in \"{names[main - 1]}\": {move}";
        }

        var least = plan.Mode switch { Mode.Conservative => 95, Mode.Balanced => 90, _ => 80 };
        foreach (var item in plan.Items.Where(i => i.Outcome == Outcome.Sorted && Path.GetDirectoryName(i.Path) != pc.Root && i.Score < least))
            yield return $"not sure enough ({item.Score}): {Below(item.Path)}";
    }

    /// <summary>Folders with files that were passed over without saying so, or for no reason.</summary>
    private static IEnumerable<string> WronglyListed(MadeUpPc pc, Plan plan, PcSnapshot before, IReadOnlyList<string> ticked)
    {
        foreach (var folder in before.Files.Select(f => Path.GetDirectoryName(f)!).Where(f => f.Length > 0).Distinct().Where(f => ticked.Any(t => MadeUpPc.IsIn(f, t))))
        {
            var care = pc.CareOf(folder);
            var left = plan.LeftFolders.FirstOrDefault(l => l.Reason.Length > 0 && MadeUpPc.IsIn(folder, l.Folder));
            var stays = care == Care.Protected || (care == Care.Unsure && !ticked.Contains(folder)) || pc.Together.Any(set => set.Contains(folder));
            if (stays && left is null) yield return $"passed over without a reason: {folder}";
            // Folders that only hold others may be passed over, since the made-up PC doesn't say what is right for those.
            if (!stays && care == Care.Ordinary && pc.Folders.Any(f => MadeUpPc.IsIn(folder, f.Path)) && plan.LeftFolders.FirstOrDefault(l => l.Folder == folder) is { } wrong
                && !(wrong.Reason == RandomPcTests.NextDoor && pc.IsBesideProject(folder)))
                yield return $"passed over although it is fine, because {wrong.Reason}: {folder}";
        }
    }

    [Theory]
    [MemberData(nameof(RandomPcTests.Numbers), MemberType = typeof(RandomPcTests))]
    public void Only_what_may_leave_a_ticked_folder_does(int number)
    {
        using var pc = new MadeUpPc(number);
        var before = new PcSnapshot(pc);
        static List<string> Loose(Plan plan) => [.. plan.Items.Where(i => Path.GetDirectoryName(i.Path) == plan.Folder).Select(i => $"{i.Name}: {i.Outcome} {string.Join('/', i.Target)} {i.Score}")];
        var without = Loose(Plan.Create(pc.Root, ModeFor(number), []));
        var (taken, first) = (0, true);
        foreach (var ticked in Ticks(pc, before))
        {
            using var history = new History(pc.DataFolder);
            history.Clear();
            var plan = Preview(pc, history, ticked);
            None(number, Loose(plan).Except(without).Select(f => $"a tick changed a loose file: {f}"));
            None(number, WronglyListed(pc, plan, before, ticked));
            var report = plan.Apply(history, new(history));
            var after = new PcSnapshot(pc);
            var done = history.Operations(report.RunId).Where(o => o is { Kind: OperationKind.Move, Status: OperationStatus.Done }).ToList();
            None(number, Mistakes(pc, plan, before, after, done, ticked));
            taken += done.Count(o => Path.GetDirectoryName(o.From) != pc.Root);

            if (report.Problems.Count == 0) None(number, plan.EmptiedFolders.Intersect(after.Folders).Select(f => $"said to be removed, but still there: {f}"));

            // The same ticks again, and everything, with the folders that the first run made.
            var refused = report.Problems.Where(p => p.Reason == "a file with that name is already there").Select(p => p.Path).ToHashSet();
            var again = Preview(pc, history, ticked);
            None(number, again.Moves.Where(m => !refused.Contains(m.Path)).Select(m => $"wanted by a second run: {m.Path} -> {string.Join('/', m.Folder)}"));
            Assert.Equal(0, again.Apply(history, new(history)).Changed);
            var placed = done.Select(o => o.To).ToHashSet();
            if (first) None(number, Preview(pc, history, after.Folders).Moves.Where(m => placed.Contains(m.Path)).Select(m => $"placed before, but wanted again: {m.Path}"));

            Assert.Equal(report.Changed, new Organizer(history).Undo(report.RunId).Changed);
            None(number, before.Differences(new(pc)));
            first = false;
        }
        Assert.True(taken > 0, $"Made-up PC {number} had nothing to take out of a folder");
    }

    /// <summary>Judges a good run as if other folders had been ticked, to show that the checks would notice.</summary>
    [Fact]
    public void The_checks_notice_what_should_have_stayed()
    {
        var found = new List<string>();
        for (var number = MadeUpPc.NumbersForEveryKind - 3; number < MadeUpPc.NumbersForEveryKind; number++) // these have the ordinary and unsure kinds
        {
            using var pc = new MadeUpPc(number);
            using var history = new History(pc.DataFolder);
            var before = new PcSnapshot(pc);
            var plan = Preview(pc, history, before.Folders);
            var run = plan.Apply(history, new(history)).RunId;
            var done = history.Operations(run).Where(o => o is { Kind: OperationKind.Move, Status: OperationStatus.Done }).ToList();
            var after = new PcSnapshot(pc);
            var topmost = before.Folders.Where(f => !f.Contains('\\')).ToList();
            var untold = Preview(pc, history, []);
            found.AddRange(Mistakes(pc, plan, before, after, done, []).Concat(Mistakes(pc, untold, before, after, done, topmost)).Concat(Mistakes(pc, plan, before, after, [], topmost)));
            found.AddRange(WronglyListed(pc, untold, before, topmost).Concat(WronglyListed(pc, plan, before, [.. pc.Folders.Where(f => f.Kind.Care == Care.Ordinary).Select(f => f.Path)])));
        }
        foreach (var problem in new[] { "a folder that wasn't ticked", "wasn't ticked itself", "without telling the user", "for its type only", "without a record", "passed over without a reason" })
            Assert.True(found.Any(f => f.Contains(problem)), $"Not noticed: {problem}");
    }
}

/// <summary>The same with ignored folders, crashes, and folders that the user deletes.</summary>
public sealed class RandomSortInsideTroubleTests
{
    [Theory]
    [MemberData(nameof(RandomPcTests.Numbers), MemberType = typeof(RandomPcTests))]
    public void Ignored_folders_stay_closed_when_everything_is_ticked(int number)
    {
        using var pc = new MadeUpPc(number);
        using var history = new History(pc.DataFolder);
        var before = new PcSnapshot(pc);
        // Half of the folders that files would leave or enter.
        var random = new Random(number);
        var places = Preview(pc, history, before.Folders).Moves
            .SelectMany(m => new[] { Path.GetDirectoryName(Path.GetRelativePath(pc.Root, m.Path))!, Path.Combine([.. m.Folder]) })
            .Where(f => before.Folders.Contains(f)).Distinct().Order(StringComparer.Ordinal).ToList();
        Assert.NotEmpty(places);
        var used = places.Where(_ => random.Next(2) == 0).ToList();
        if (used.Count == 0) used = [places[random.Next(places.Count)]]; // with few places, chance may pick none
        foreach (var folder in used) history.SetIgnored(Path.Combine(pc.Root, folder), true);

        var report = Preview(pc, history, before.Folders).Apply(history, new(history));
        var after = new PcSnapshot(pc);
        None(number, before.LostOrChanged(after).Concat(used.Where(f => before.Changed(after, f)).Select(f => $"ignored, but touched: {f}")));
        if (report.RunId > 0) new Organizer(history).Undo(report.RunId);
        None(number, before.Differences(new(pc)));
    }

    private sealed class Crash : Exception;

    [Theory]
    [MemberData(nameof(RandomPcTests.Numbers), MemberType = typeof(RandomPcTests))]
    public void Undo_survives_crashes_and_deleted_folders(int number)
    {
        using var pc = new MadeUpPc(number);
        var before = new PcSnapshot(pc);
        var random = new Random(number);

        T With<T>(Func<History, T> use)
        {
            using var history = new History(pc.DataFolder);
            new Organizer(history).Recover(); // as each start of the app does
            return use(history);
        }
        Organizer Crashing(History history, int moves) => new(history) { AfterMove = () => { if (--moves == 0) throw new Crash(); } };

        var planned = With(h => Preview(pc, h, before.Folders).Moves.Count());
        Assert.Throws<Crash>(() => With(h => Preview(pc, h, before.Folders).Apply(h, Crashing(h, random.Next(planned / 2, planned) / 2 + 1))));
        var run = With(h => h.Runs().Single());
        Assert.True(run.Moved > 0);

        // The user deletes folders that are empty now. Undo needs them, and is cut off as well.
        var had = before.Files.Select(f => Path.GetDirectoryName(f)!).ToHashSet();
        foreach (var folder in had.Where(f => f.Length > 0).Select(f => Path.Combine(pc.Root, f)))
            if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        Assert.Throws<Crash>(() => With(h => Crashing(h, random.Next(run.Moved) + 1).Undo(run.Id)));
        With(h => new Organizer(h).Undo(run.Id));
        None(number, before.Differences(new(pc)));
    }
}
