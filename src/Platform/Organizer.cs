using FileOrganizer.Storage;

namespace FileOrganizer.Platform;

/// <summary>A file to move, as it was when it was scanned, and the folder names to move it into.</summary>
public sealed record PlannedMove(string Path, FileIdentity Identity, IReadOnlyList<string> Folder)
{
    /// <summary>True if the user chose to sort the files in its folder, although the app isn't sure about that folder.</summary>
    public bool FromUnsure { get; init; }
}

public sealed record Problem(string Path, string Reason);

public sealed record MoveReport(long RunId, int Changed, IReadOnlyList<Problem> Problems)
{
    /// <summary>Files that weren't moved because the user stopped the run.</summary>
    public int Stopped { get; init; }

    /// <summary>Full paths of folders that were removed because this run took out the last file.</summary>
    public IReadOnlyList<string> Removed { get; init; } = [];
}

/// <summary>
/// The only part of the app that changes anything in the user's folders. It never overwrites or deletes a file, it only
/// removes folders with nothing in them, and it records each change in the history before making it.
/// </summary>
public sealed class Organizer(History history)
{
    /// <summary>Lets tests stop the app between a change and its record, as a crash would.</summary>
    internal Action? AfterMove { get; set; }

    /// <param name="root">The folder being organized.</param>
    /// <param name="mode">How careful the user wanted it to be.</param>
    /// <param name="moves">What to move.</param>
    /// <param name="stop">Stops between files. Emptied folders then stay.</param>
    /// <param name="removable">Full paths of folders that may be removed if this run empties them.</param>
    /// <param name="doubts">Folders the user should check afterwards. They are saved with the run.</param>
    /// <param name="progress">Told how many files have been handled, and how many there are.</param>
    public MoveReport Apply(string root, string mode, IEnumerable<PlannedMove> moves, CancellationToken stop = default, IReadOnlySet<string>? removable = null,
        IReadOnlyList<Doubt>? doubts = null, IProgress<(int Done, int Total)>? progress = null)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var problems = new List<Problem>();
        var folders = new List<string>();
        var files = new List<Operation>();
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var checks = new Dictionary<string, FolderCheck>(StringComparer.OrdinalIgnoreCase);
        var sources = new Dictionary<string, (string? Problem, FolderCheck Check)>(StringComparer.OrdinalIgnoreCase);

        foreach (var move in moves)
        {
            var target = Path.Combine([root, .. move.Folder, Path.GetFileName(move.Path)]);
            var reason = CheckSource(root, move, sources) ?? CheckFolder(root, move.Folder, checks)
                ?? (Path.Exists(target) || !targets.Add(target) ? "a file with that name is already there" : null);
            if (reason is not null)
            {
                problems.Add(new(move.Path, reason));
                continue;
            }
            for (var depth = 1; depth <= move.Folder.Count; depth++)
            {
                var folder = Path.Combine([root, .. move.Folder.Take(depth)]);
                if (!Directory.Exists(folder) && !folders.Contains(folder, StringComparer.OrdinalIgnoreCase)) folders.Add(folder);
            }
            files.Add(new(0, 0, OperationKind.Move, move.Path, target,
                move.Identity.Id, move.Identity.Size, move.Identity.Modified, OperationStatus.Planned, null));
        }
        if (files.Count == 0) return new(0, 0, problems);

        var run = history.StartRun(root, mode, folders
            .Select(f => new Operation(0, 0, OperationKind.CreateFolder, "", f, "", 0, 0, OperationStatus.Planned, null))
            .Concat(files), doubts);

        var (moved, stopped, handled) = (0, 0, 0);
        foreach (var operation in history.Operations(run))
        {
            if (stop.IsCancellationRequested)
            {
                history.SetStatus(operation, OperationStatus.Skipped, "stopped");
                if (operation.Kind == OperationKind.Move) stopped++;
                continue;
            }
            if (operation.Kind == OperationKind.CreateFolder)
            {
                try
                {
                    Directory.CreateDirectory(operation.To);
                    history.SetStatus(operation, OperationStatus.Done);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    history.SetStatus(operation, OperationStatus.Skipped, "couldn't create the folder"); // its moves then fail and are reported
                }
                continue;
            }
            var problem = Move(operation, operation.From, operation.To);
            if (problem is null) moved++;
            else problems.Add(new(operation.From, problem));
            history.SetStatus(operation, problem is null ? OperationStatus.Done : OperationStatus.Skipped, problem);
            progress?.Report((++handled, files.Count));
        }
        RemoveEmptyFolders(run, []);
        return new(run, moved, problems) { Stopped = stopped, Removed = stop.IsCancellationRequested || removable is null ? [] : RemoveEmptied(run, root, removable) };
    }

    // Removes folders that this run took the last file out of, the deepest first.
    private List<string> RemoveEmptied(long run, string root, IReadOnlySet<string> removable)
    {
        var removed = new List<string>();
        var emptied = history.Operations(run).Where(o => o is { Kind: OperationKind.Move, Status: OperationStatus.Done })
            .SelectMany(o => EmptyFolders.Above(o.From)).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(f => f.Length > root.Length && removable.Contains(f)).OrderByDescending(f => f.Length).ToList();
        foreach (var folder in emptied)
        {
            Operation? operation = null;
            try
            {
                if (!EmptyFolders.IsPlain(folder) || IsThroughLink(root, folder) || Directory.EnumerateFileSystemEntries(folder).Any()) continue;
                operation = history.Add(new(0, run, OperationKind.RemoveFolder, folder, "", "", 0, Directory.GetCreationTimeUtc(folder).Ticks, OperationStatus.Planned, null));
                Directory.Delete(folder, recursive: false); // Windows refuses this if something was put in it just now
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (operation is not null) history.SetStatus(operation, OperationStatus.Skipped, "it's in use or can't be removed");
                continue;
            }
            AfterMove?.Invoke();
            history.SetStatus(operation, OperationStatus.Done);
            removed.Add(folder);
        }
        return removed;
    }

    // Brings back the folders that this run removed. A parent was removed after what was in it, so it comes back first.
    private void RestoreEmptied(long run, string root)
    {
        foreach (var operation in history.Operations(run).Reverse().Where(o => o is { Kind: OperationKind.RemoveFolder, Status: OperationStatus.Done }))
        {
            if (!Directory.Exists(root)) return; // such as a drive that isn't plugged in
            history.SetStatus(operation, OperationStatus.Undoing);
            string? problem = null;
            try
            {
                if (IsThroughLink(root, operation.From)) problem = "its place is now a link to somewhere else";
                else if (!Directory.Exists(operation.From))
                {
                    Directory.CreateDirectory(operation.From);
                    AfterMove?.Invoke();
                }
                if (problem is null) SetCreated(operation);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                problem = Directory.Exists(operation.From) ? null : "couldn't recreate the folder"; // its files then say so
            }
            history.SetStatus(operation, problem is null ? OperationStatus.Undone : OperationStatus.Done, problem);
        }
    }

    /// <summary>Puts back every file this run moved, or just some of them, except ones that have changed since. Safe to repeat.</summary>
    /// <param name="run">The run.</param>
    /// <param name="only">The numbers of the moves to undo, or null for all of them.</param>
    public MoveReport Undo(long run, IReadOnlyCollection<long>? only = null)
    {
        var chosen = only?.ToHashSet();
        var problems = new List<Problem>();
        var restored = 0;
        var root = history.Runs().FirstOrDefault(r => r.Id == run)?.Root ?? "";
        if (chosen is null) RestoreEmptied(run, root);
        foreach (var operation in history.Operations(run).Reverse()
                     .Where(o => o is { Kind: OperationKind.Move, Status: OperationStatus.Done })
                     .Where(o => chosen is null || chosen.Contains(o.Id)))
        {
            history.SetStatus(operation, OperationStatus.Undoing);
            // Looks at the file first, so that no folders are made for one that can't be put back.
            var problem = Check(operation, operation.To)
                ?? (IsThroughLink(root, Path.GetDirectoryName(operation.From)!) ? "its original folder is now a link to somewhere else" : null);
            if (problem is null)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(operation.From)!);
                    problem = Move(operation, operation.To, operation.From);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    problem = "couldn't recreate its original folder";
                }
            }
            if (problem is null) restored++;
            else problems.Add(new(operation.To, problem));
            history.SetStatus(operation, problem is null ? OperationStatus.Undone : OperationStatus.Done, problem);
        }
        NoticeRestored(run);
        RemoveEmptyFolders(run, problems);
        // An earlier run may have been undone already, but had to keep a folder that this run still used.
        foreach (var other in history.Runs().Where(r => r.Id != run && r.Moved > 0 && r.Moved == r.Undone && r.Root.Equals(root, StringComparison.OrdinalIgnoreCase)))
            RemoveEmptyFolders(other.Id, problems);
        return new(run, restored, problems);
    }

    // Files that were put back by themselves may have brought back their folders.
    private void NoticeRestored(long run)
    {
        foreach (var operation in history.Operations(run).Where(o => o is { Kind: OperationKind.RemoveFolder, Status: OperationStatus.Done } && Directory.Exists(o.From)))
        {
            SetCreated(operation);
            history.SetStatus(operation, OperationStatus.Undone);
        }
    }

    // The folder that came back shows the date it always had.
    private static void SetCreated(Operation removed)
    {
        try
        {
            Directory.SetCreationTimeUtc(removed.From, new(removed.Modified, DateTimeKind.Utc));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Only the date is wrong then.
        }
    }

    /// <summary>
    /// Settles changes left unconfirmed by a crash, by looking at where each file really is.
    /// Returns how many were settled. Call this before anything else. If the drive isn't there, they are kept for next time.
    /// </summary>
    public int Recover()
    {
        var unfinished = history.Unfinished();
        if (unfinished.Count == 0) return 0;
        var roots = history.Runs().ToDictionary(r => r.Id, r => r.Root);
        var settled = 0;
        foreach (var operation in unfinished)
        {
            if (!Directory.Exists(roots[operation.RunId])) continue;
            settled++;
            if (operation.Kind == OperationKind.CreateFolder)
            {
                history.SetStatus(operation, Directory.Exists(operation.To) ? OperationStatus.Done : OperationStatus.Skipped);
                continue;
            }
            if (operation.Kind == OperationKind.RemoveFolder)
            {
                history.SetStatus(operation, (operation.Status, Directory.Exists(operation.From)) switch
                {
                    (OperationStatus.Planned, true) => OperationStatus.Skipped,
                    (OperationStatus.Undoing, true) => OperationStatus.Undone,
                    _ => OperationStatus.Done,
                });
                continue;
            }
            var (source, target) = (FileIdentity.TryRead(operation.From)?.Id, FileIdentity.TryRead(operation.To)?.Id);
            // A file that can't be opened, or was saved again since, is recognized by the empty place it left.
            var atTarget = target == operation.FileId || (File.Exists(operation.To) && (source is null ? !File.Exists(operation.From) : source != operation.FileId));
            var atSource = source == operation.FileId || (File.Exists(operation.From) && !File.Exists(operation.To));
            history.SetStatus(operation, operation.Status == OperationStatus.Planned
                ? atTarget ? OperationStatus.Done : OperationStatus.Skipped
                : atSource && !atTarget ? OperationStatus.Undone : OperationStatus.Done);
        }
        foreach (var run in unfinished.Select(o => o.RunId).Distinct().Where(r => Directory.Exists(roots[r]))) NoticeRestored(run);
        return settled;
    }

    // Checks that it is the same, unchanged file. Returns what is wrong, or null.
    private static string? Check(Operation expected, string from)
    {
        var now = FileIdentity.TryRead(from);
        if (now is null) return File.Exists(from) ? "it can't be opened" : "it's no longer there";
        if (now.Id != expected.FileId) return "it was replaced by a different file";
        if (now.Size != expected.Size || now.Modified != expected.Modified) return "it was changed since";
        return null;
    }

    // Checks the file again right before moving it. Returns what went wrong, or null.
    private string? Move(Operation expected, string from, string to)
    {
        if (Check(expected, from) is { } problem) return problem;
        if (Path.Exists(to)) return "a file with that name is already there";
        try
        {
            File.Move(from, to, overwrite: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "it's in use or can't be moved";
        }
        AfterMove?.Invoke();
        return null;
    }

    // True if a folder, or one that it is in, was replaced by a link. The root itself doesn't count.
    private static bool IsThroughLink(string root, string folder)
    {
        for (var at = folder; at.Length > root.Length; at = Path.GetDirectoryName(at)!)
            if (Directory.Exists(at) && File.GetAttributes(at).HasFlag(FileAttributes.ReparsePoint)) return true;
        return false;
    }

    // Removes only folders this run created, and only when completely empty.
    private void RemoveEmptyFolders(long run, List<Problem> problems)
    {
        var root = history.Runs().FirstOrDefault(r => r.Id == run)?.Root ?? "";
        foreach (var folder in history.Operations(run).Reverse()
                     .Where(o => o is { Kind: OperationKind.CreateFolder, Status: OperationStatus.Done }))
        {
            try
            {
                if (Directory.Exists(folder.To))
                {
                    if (IsThroughLink(root, folder.To)) continue;
                    if (Directory.EnumerateFileSystemEntries(folder.To).Any()) continue;
                    Directory.Delete(folder.To, recursive: false);
                }
                history.SetStatus(folder, OperationStatus.Undone);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                problems.Add(new(folder.To, "the empty folder couldn't be removed"));
            }
        }
    }

    // Looks once more at the folder a file would leave, since it may have changed after the plan was made.
    private static string? CheckSource(string root, PlannedMove move, Dictionary<string, (string? Problem, FolderCheck Check)> sources)
    {
        var folder = Path.GetDirectoryName(move.Path)!;
        if (folder.Equals(root, StringComparison.OrdinalIgnoreCase)) return null;
        if (!Directory.Exists(folder)) return "its folder is no longer there";
        if (!(folder + Path.DirectorySeparatorChar).StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return "it isn't in the folder being organized";
        if (!sources.TryGetValue(folder, out var source))
        {
            var all = FolderCheck.Within(root, folder);
            sources[folder] = source = (all.Care == Care.Protected ? $"its folder is protected because {all.Reason}"
                : all.Care == Care.Unsure && !move.FromUnsure ? $"its folder has changed, and now {all.Reason}" : null, FolderCheck.Read(folder));
        }
        return source.Problem ?? (source.Check.IsLinked(Path.GetFileName(move.Path)) ? "other files next to it need it" : null);
    }

    private static string? CheckFolder(string root, IReadOnlyList<string> names, Dictionary<string, FolderCheck> checks)
    {
        var path = root;
        foreach (var name in names)
        {
            if (name.Length == 0 || name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return "the suggested folder name isn't valid";
            path = Path.Combine(path, name);
            if (File.Exists(path)) return "a file has the same name as the folder it needs";
            if (!Directory.Exists(path)) continue;
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) return "that folder is a link to somewhere else";
            if (!checks.TryGetValue(path, out var check)) checks[path] = check = FolderCheck.Read(path);
            if (check.RefusesFiles) return $"the folder \"{name}\" is protected because {check.Reason}";
        }
        return null;
    }
}
