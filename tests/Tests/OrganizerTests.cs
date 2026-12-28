using FileOrganizer.Platform;
using FileOrganizer.Storage;

namespace FileOrganizer.Tests;

/// <summary>Moves and restores throwaway files in a temporary folder.</summary>
public sealed class OrganizerTests : IDisposable
{
    private readonly string _base = Directory.CreateTempSubdirectory("organizer-test-").FullName;
    private readonly string _root;
    private History _history;

    public OrganizerTests()
    {
        _root = Directory.CreateDirectory(Path.Combine(_base, "Messy")).FullName;
        _history = new History(Path.Combine(_base, "data"));
    }

    public void Dispose()
    {
        _history.Dispose();
        Directory.Delete(_base, recursive: true);
    }

    private Organizer App => new(_history);

    private void Restart()
    {
        _history.Dispose();
        _history = new History(Path.Combine(_base, "data"));
    }

    private string In(string relative) => Path.Combine(_root, relative);

    private PlannedMove File_(string name, params string[] folder)
    {
        File.WriteAllText(In(name), "contents of " + name);
        return new(In(name), FileIdentity.TryRead(In(name))!, folder);
    }

    /// <summary>Every file with its contents, and every folder.</summary>
    private string Snapshot() => string.Join('\n', Directory.GetFileSystemEntries(_root, "*", SearchOption.AllDirectories)
        .Order(StringComparer.Ordinal).Select(p => File.Exists(p) ? $"{p}={File.ReadAllText(p)}" : p));

    [Fact]
    public void Clearing_forgets_runs_and_file_names_but_not_courses()
    {
        var first = App.Apply(_root, "balanced", [File_("sourdough starter.txt", "Kitchen")]).RunId;
        _history.RememberCourses([("BAKING9876", "Baking 7Z")]);
        var before = Snapshot();
        _history.Clear();
        Assert.Empty(_history.Runs());
        Assert.Empty(_history.Operations(first));
        Assert.Equal(0, App.Undo(first).Changed);
        Assert.Equal(before, Snapshot());
        Assert.Equal("BAKING9876", Assert.Single(_history.Courses()).Code);

        Restart();
        Assert.Empty(_history.Runs());
        Assert.True(App.Apply(_root, "balanced", [File_("new.txt", "Kitchen")]).RunId > first);
        _history.Dispose();
        foreach (var file in Directory.GetFiles(Path.Combine(_base, "data")))
            Assert.DoesNotContain("sourdough", System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(file)));
        Restart();
    }

    private sealed class Crash : Exception;

    [Fact]
    public void Organize_then_undo_after_a_restart_restores_everything()
    {
        PlannedMove[] moves = [File_("a.txt", "Kitchen", "Bread"), File_("b.txt", "Kitchen"), File_("c.txt", "Zips")];
        File_("stay.txt");
        var before = Snapshot();

        var run = App.Apply(_root, "balanced", moves);
        Assert.Equal((3, 0), (run.Changed, run.Problems.Count));
        Assert.True(File.Exists(In(@"Kitchen\Bread\a.txt")) && File.Exists(In(@"Kitchen\b.txt")) && File.Exists(In("stay.txt")));
        Assert.False(File.Exists(In("a.txt")));

        Restart();
        Assert.Equal(3, App.Undo(run.RunId).Changed);
        Assert.Equal(before, Snapshot());
        Assert.Equal(0, App.Undo(run.RunId).Changed); // safe to repeat
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void Existing_folders_and_their_files_are_kept()
    {
        Directory.CreateDirectory(In("Finance"));
        File.WriteAllText(In(@"Finance\old invoice.txt"), "mine");
        var move = File_("new.txt", "Finance");
        var before = Snapshot();
        App.Undo(App.Apply(_root, "balanced", [move]).RunId);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void Nothing_is_ever_overwritten()
    {
        Directory.CreateDirectory(In("Zips"));
        File.WriteAllText(In(@"Zips\A.TXT"), "original");
        var taken = File_("a.txt", "Zips");
        var fine = File_("b.txt", "Zips");
        var run = App.Apply(_root, "balanced", [taken, fine]);
        Assert.Equal((1, "a file with that name is already there"), (run.Changed, Assert.Single(run.Problems).Reason));
        Assert.Equal("original", File.ReadAllText(In(@"Zips\A.TXT")));

        File.WriteAllText(In("b.txt"), "someone else's new file");
        Assert.Single(App.Undo(run.RunId).Problems);
        Assert.Equal("someone else's new file", File.ReadAllText(In("b.txt")));
        Assert.Equal("contents of b.txt", File.ReadAllText(In(@"Zips\b.txt")));

        File.Delete(In("b.txt")); // once the spot is free, undo works again
        Assert.Equal(1, App.Undo(run.RunId).Changed);
    }

    [Fact]
    public void Files_changed_after_scanning_are_not_moved()
    {
        PlannedMove edited = File_("edited.txt", "X"), replaced = File_("replaced.txt", "X"), gone = File_("gone.txt", "X");
        File.AppendAllText(In("edited.txt"), " more");
        File.Move(In("replaced.txt"), In("moved away.txt"));
        File.WriteAllText(In("replaced.txt"), "different");
        File.Delete(In("gone.txt"));
        var run = App.Apply(_root, "balanced", [edited, replaced, gone]);
        Assert.Equal((0, 3), (run.Changed, run.Problems.Count));
        Assert.False(Directory.Exists(In("X"))); // no pointless empty folder left behind
    }

    [Fact]
    public void Undo_leaves_files_that_were_edited_since()
    {
        PlannedMove[] moves = [File_("a.txt", "X"), File_("b.txt", "X")];
        var run = App.Apply(_root, "balanced", moves);
        File.AppendAllText(In(@"X\a.txt"), " new work");
        var undo = App.Undo(run.RunId);
        Assert.Equal((1, "it was changed since"), (undo.Changed, Assert.Single(undo.Problems).Reason));
        Assert.Equal("contents of a.txt new work", File.ReadAllText(In(@"X\a.txt")));
        Assert.True(File.Exists(In("b.txt")));
    }

    [Fact]
    public void A_file_in_use_is_skipped()
    {
        var move = File_("open.txt", "X");
        using (new FileStream(In("open.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Single(App.Apply(_root, "balanced", [move]).Problems);
        Assert.True(File.Exists(In("open.txt")));
    }

    [Fact]
    public void A_crash_while_organizing_can_still_be_undone()
    {
        PlannedMove[] moves = [File_("a.txt", "X"), File_("b.txt", "X"), File_("c.txt", "X")];
        var before = Snapshot();
        var count = 0;
        var app = App;
        app.AfterMove = () => { if (++count == 2) throw new Crash(); }; // moved, but not yet recorded
        Assert.Throws<Crash>(() => app.Apply(_root, "balanced", moves));

        Restart();
        Assert.Equal(2, App.Recover()); // the unrecorded move, and the one that never started
        Assert.Equal(0, App.Recover());
        var run = Assert.Single(_history.Runs());
        Assert.Equal(2, run.Moved);
        Assert.Equal(2, App.Undo(run.Id).Changed);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void A_crash_while_undoing_can_be_finished()
    {
        PlannedMove[] moves = [File_("a.txt", "X"), File_("b.txt", "X"), File_("c.txt", "X")];
        var before = Snapshot();
        var run = App.Apply(_root, "balanced", moves).RunId;
        var app = App;
        app.AfterMove = () => throw new Crash();
        Assert.Throws<Crash>(() => app.Undo(run));

        Restart();
        Assert.Equal(1, App.Recover());
        Assert.Equal(2, App.Undo(run).Changed);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void Unsafe_folders_are_refused()
    {
        Directory.CreateDirectory(In(@"Project\.git"));
        File.WriteAllText(In("Taken"), "a file, not a folder");
        var run = App.Apply(_root, "balanced",
            [File_("a.txt", ".."), File_("b.txt", @"X\..\..\Y"), File_("c.txt", "Project"), File_("d.txt", "Taken")]);
        Assert.Equal((0, 4), (run.Changed, run.Problems.Count));
    }

    [Fact]
    public void Courses_are_remembered_and_keep_their_first_name()
    {
        _history.RememberCourses([("BAKING9876", "Baking 7Z"), ("CYCLES1234", null)]);
        _history.RememberCourses([("BAKING9876", "Other")]);
        Restart();
        Assert.Equal([("BAKING9876", "Baking 7Z"), ("CYCLES1234", null)], _history.Courses());
    }

    [Fact]
    public void Only_one_copy_can_use_the_history() =>
        Assert.Throws<IOException>(() => new History(Path.Combine(_base, "data")));

    [Fact]
    public void Stopping_early_keeps_undo_working()
    {
        PlannedMove[] moves = [File_("a.txt", "X"), File_("b.txt", "X")];
        var before = Snapshot();
        using var stop = new CancellationTokenSource();
        var app = App;
        app.AfterMove = stop.Cancel;
        var run = app.Apply(_root, "balanced", moves, stop.Token);
        Assert.Equal((1, 1), (run.Changed, run.Stopped));
        App.Undo(run.RunId);
        Assert.Equal(before, Snapshot());
    }

    /// <summary>Moves a file out of Heap, and stops the app before that is written down.</summary>
    private long CrashAfterMoving()
    {
        Directory.CreateDirectory(In("Heap"));
        File.WriteAllText(In(@"Heap\a.txt"), "contents");
        var app = App;
        app.AfterMove = () => throw new Crash();
        Assert.Throws<Crash>(() => app.Apply(_root, "balanced", [new(In(@"Heap\a.txt"), FileIdentity.TryRead(In(@"Heap\a.txt"))!, ["X"])]));
        Restart();
        return _history.Runs().Single().Id;
    }

    [Fact]
    public void A_crash_is_settled_later_if_the_drive_is_not_there()
    {
        var run = CrashAfterMoving();
        Directory.Move(_root, _root + " unplugged");
        Assert.Equal(0, App.Recover());
        Directory.Move(_root + " unplugged", _root);
        Assert.Equal(1, App.Recover());
        Assert.Equal(1, App.Undo(run).Changed);
        Assert.Equal("contents", File.ReadAllText(In(@"Heap\a.txt")));
    }

    [Fact]
    public void A_moved_file_that_is_in_use_after_a_crash_is_not_forgotten()
    {
        var run = CrashAfterMoving();
        using (new FileStream(In(@"X\a.txt"), FileMode.Open, FileAccess.Read, FileShare.None)) App.Recover();
        Assert.Equal(1, App.Undo(run).Changed);
        Assert.True(File.Exists(In(@"Heap\a.txt")));
    }

    [Fact]
    public void A_moved_file_that_was_saved_again_after_a_crash_is_explained()
    {
        var run = CrashAfterMoving();
        File.Delete(In(@"X\a.txt"));
        File.WriteAllText(In(@"X\a.txt"), "a new version");
        App.Recover();
        Assert.Single(App.Undo(run).Problems);
        Assert.Equal("a new version", File.ReadAllText(In(@"X\a.txt")));
    }

    private static void Link(string link, string to)
    {
        using var made = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, to]) { CreateNoWindow = true, RedirectStandardOutput = true })!;
        made.WaitForExit();
        Assert.Equal(0, made.ExitCode);
    }

    [Fact]
    public void Undo_never_follows_or_removes_a_link()
    {
        Directory.CreateDirectory(In("Heap"));
        File.WriteAllText(In(@"Heap\a.txt"), "contents");
        var run = App.Apply(_root, "balanced", [new(In(@"Heap\a.txt"), FileIdentity.TryRead(In(@"Heap\a.txt"))!, ["X"])]).RunId;
        var outside = Directory.CreateDirectory(Path.Combine(_base, "Outside")).FullName;
        Directory.Delete(In("Heap"));
        Link(In("Heap"), outside);
        try
        {
            Assert.Contains("link", Assert.Single(App.Undo(run).Problems).Reason);
            Assert.Empty(Directory.GetFiles(outside));
            // The folder that the app made was replaced by a link as well.
            File.Move(In(@"X\a.txt"), In("a.txt"));
            Directory.Delete(In("X"));
            Link(In("X"), outside);
            App.Undo(run);
            Assert.True(Directory.Exists(In("X")));
        }
        finally
        {
            foreach (var link in new[] { "Heap", "X" }.Select(In)) if (Directory.Exists(link)) Directory.Delete(link);
        }
    }

    [Fact]
    public void Undo_makes_no_folders_for_files_it_can_not_find()
    {
        Directory.CreateDirectory(In("Heap"));
        File.WriteAllText(In(@"Heap\a.txt"), "contents");
        var run = App.Apply(_root, "balanced", [new(In(@"Heap\a.txt"), FileIdentity.TryRead(In(@"Heap\a.txt"))!, ["X"])]).RunId;
        Directory.Move(_root, _root + " renamed");
        Assert.Single(App.Undo(run).Problems);
        Assert.False(Directory.Exists(_root));
    }

    [Fact]
    public void Folders_two_runs_used_are_removed_in_any_order_of_undoing()
    {
        PlannedMove[] moves = [File_("a.txt", "X", "Y"), File_("b.txt", "X", "Y")];
        var before = Snapshot();
        var first = App.Apply(_root, "balanced", [moves[0]]).RunId;
        var second = App.Apply(_root, "balanced", [moves[1]]).RunId;
        App.Undo(first);
        App.Undo(second);
        Assert.Equal(before, Snapshot());
    }
}
