using FileOrganizer.Storage;

namespace FileOrganizer.Platform;

/// <summary>A file to move, as it was when it was scanned, and the folder names to move it into.</summary>
public sealed record PlannedMove(string Path, FileIdentity Identity, IReadOnlyList<string> Folder);

public sealed record Problem(string Path, string Reason);

public sealed record MoveReport(long RunId, int Changed, IReadOnlyList<Problem> Problems);

/// <summary>
/// The only part of the app that moves files. It never overwrites or deletes a file, and it records each
/// change in the history before making it.
/// </summary>
public sealed class Organizer(History history)
{
    /// <summary>Lets tests stop the app between a move and its record, as a crash would.</summary>
    internal Action? AfterMove { get; set; }

    public MoveReport Apply(string root, string mode, IEnumerable<PlannedMove> moves, CancellationToken stop = default)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var problems = new List<Problem>();
        var folders = new List<string>();
        var files = new List<Operation>();
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var checks = new Dictionary<string, FolderCheck>(StringComparer.OrdinalIgnoreCase);

        foreach (var move in moves)
        {
            var target = Path.Combine([root, .. move.Folder, Path.GetFileName(move.Path)]);
            var reason = CheckFolder(root, move.Folder, checks)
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
            .Concat(files));

        var moved = 0;
        foreach (var operation in history.Operations(run))
        {
            if (stop.IsCancellationRequested)
            {
                history.SetStatus(operation, OperationStatus.Skipped, "stopped");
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
        }
        RemoveEmptyFolders(run, []);
        return new(run, moved, problems);
    }

    /// <summary>Puts back every file this run moved, or just one of them, except ones that have changed since. Safe to repeat.</summary>
    public MoveReport Undo(long run, long? onlyOperation = null)
    {
        var problems = new List<Problem>();
        var restored = 0;
        foreach (var operation in history.Operations(run).Reverse()
                     .Where(o => o is { Kind: OperationKind.Move, Status: OperationStatus.Done })
                     .Where(o => onlyOperation is null || o.Id == onlyOperation))
        {
            history.SetStatus(operation, OperationStatus.Undoing);
            string? problem;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(operation.From)!);
                problem = Move(operation, operation.To, operation.From);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                problem = "couldn't recreate its original folder";
            }
            if (problem is null) restored++;
            else problems.Add(new(operation.To, problem));
            history.SetStatus(operation, problem is null ? OperationStatus.Undone : OperationStatus.Done, problem);
        }
        RemoveEmptyFolders(run, problems);
        return new(run, restored, problems);
    }

    /// <summary>
    /// Settles changes left unconfirmed by a crash, by looking at where each file really is.
    /// Returns how many there were. Call this before anything else.
    /// </summary>
    public int Recover()
    {
        var unfinished = history.Unfinished();
        foreach (var operation in unfinished)
        {
            if (operation.Kind == OperationKind.CreateFolder)
            {
                history.SetStatus(operation, Directory.Exists(operation.To) ? OperationStatus.Done : OperationStatus.Skipped);
                continue;
            }
            var atTarget = FileIdentity.TryRead(operation.To)?.Id == operation.FileId;
            var atSource = FileIdentity.TryRead(operation.From)?.Id == operation.FileId;
            history.SetStatus(operation, operation.Status == OperationStatus.Planned
                ? atTarget ? OperationStatus.Done : OperationStatus.Skipped
                : atSource && !atTarget ? OperationStatus.Undone : OperationStatus.Done);
        }
        return unfinished.Count;
    }

    // Checks again right before moving that it is the same, unchanged file. Returns what went wrong, or null.
    private string? Move(Operation expected, string from, string to)
    {
        var now = FileIdentity.TryRead(from);
        if (now is null) return File.Exists(from) ? "it can't be opened" : "it's no longer there";
        if (now.Id != expected.FileId) return "it was replaced by a different file";
        if (now.Size != expected.Size || now.Modified != expected.Modified) return "it was changed since";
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

    // Removes only folders this run created, and only when completely empty.
    private void RemoveEmptyFolders(long run, List<Problem> problems)
    {
        foreach (var folder in history.Operations(run).Reverse()
                     .Where(o => o is { Kind: OperationKind.CreateFolder, Status: OperationStatus.Done }))
        {
            try
            {
                if (Directory.Exists(folder.To))
                {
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
