using FileOrganizer.Analysis;
using FileOrganizer.Platform;

namespace FileOrganizer.Engine;

/// <summary>A folder whose own files may be sorted elsewhere.</summary>
/// <param name="Path">The full path.</param>
/// <param name="Names">The same as names below the chosen folder.</param>
/// <param name="Ticked">How many of those names lead to the folder the user ticked.</param>
/// <param name="Files">Its files, without ones that are never sorted.</param>
/// <param name="Linked">Names in it that must stay side by side.</param>
/// <param name="Doubt">Why it might be better left alone, or empty. The user ticked it anyway.</param>
public sealed record InsideFolder(string Path, IReadOnlyList<string> Names, int Ticked, IReadOnlyList<FileInfo> Files, IReadOnlyList<IReadOnlySet<string>> Linked, string Doubt)
{
    /// <summary>Where it really is, if the chosen folder is reached through a link or a mapped drive.</summary>
    public string RealPath { get; init; } = Path;
}

/// <param name="Folder">Its path below the chosen folder.</param>
/// <param name="Reason">Why, such as "it looks like a game".</param>
public sealed record LeftFolder(string Folder, string Reason);

/// <summary>
/// Finds the files in the folders that the user ticked, at any depth. Protected and ignored folders are never opened.
/// Folders it isn't sure about only count if the user ticked those themselves. It only reads.
/// </summary>
public sealed class InsideFolders
{
    private readonly List<InsideFolder> _folders = [];
    private readonly List<LeftFolder> _left = [];
    private readonly HashSet<string> _removable = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<InsideFolder> Folders => _folders;

    /// <summary>Folders in the ticked ones whose files stay, except ones the user ignores.</summary>
    public IReadOnlyList<LeftFolder> Left => _left;

    /// <summary>
    /// Full paths of the ticked folders and the ones in them that may be removed if a run empties them. Those the app
    /// isn't sure about always stay, with everything in them, since an app may expect them.
    /// </summary>
    public IReadOnlySet<string> Removable => _removable;

    public int Files { get; private set; }

    /// <param name="root">The folder being organized.</param>
    /// <param name="ticked">Full paths of folders below it.</param>
    /// <param name="ignored">Full paths of folders the user wants left alone.</param>
    /// <param name="stop">Stops between folders.</param>
    public static InsideFolders Find(string root, IReadOnlyCollection<string> ticked, IReadOnlyCollection<string> ignored, CancellationToken stop = default)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var found = new InsideFolders();
        var real = Storage.RealPath.Of(root);
        var chosen = ticked.Select(f => Path.TrimEndingDirectorySeparator(Path.GetFullPath(f)))
            .Where(f => f.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && Directory.Exists(f))
            .Select(f => AsOnDisk(root, f))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var off = new IgnoredFolders(root, ignored);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Parents first, so that a folder ticked inside another one is only read once.
        foreach (var start in chosen.OrderBy(f => f.Length))
        {
            if (seen.Contains(start)) continue;
            var names = Path.GetRelativePath(root, start).Split(Path.DirectorySeparatorChar);
            var next = new Stack<(string Folder, string[] Names, int Ticked, FolderCheck Check, FolderCheck Own, bool InDoubt)>();
            var inDoubt = EmptyFolders.Above(start).TakeWhile(f => f.Length > root.Length).Any(f => FolderCheck.Within(root, f).Care != Care.Ordinary);
            next.Push((start, names, names.Length, FolderCheck.Within(root, start), FolderCheck.Read(start), inDoubt));
            while (next.TryPop(out var at))
            {
                stop.ThrowIfCancellationRequested();
                if (!seen.Add(at.Folder) || off.Find(at.Names) is not null) continue;
                var isChosen = chosen.Contains(at.Folder);
                var depth = isChosen ? at.Names.Length : at.Ticked;
                if (at.Check.Care == Care.Protected || (at.Check.Care == Care.Unsure && !isChosen)) found._left.Add(new(Path.Combine(at.Names), at.Check.Reason));
                else found.Add(new(at.Folder, at.Names, depth, Plan.LooseFiles(at.Folder, out _), at.Own.LinkedInside, at.Check.Care == Care.Unsure ? at.Check.Reason : "") { RealPath = Path.Combine([real, .. at.Names]) });
                var doubt = at.InDoubt || at.Check.Care != Care.Ordinary;
                if (!doubt) found._removable.Add(at.Folder);
                // The list shows everything below such a folder as not ticked, unless it has its own tick.
                if (at.Check.Care == Care.Protected || (at.Check.Care == Care.Unsure && !isChosen)) continue;

                foreach (var child in Children(at.Folder))
                {
                    if (!FolderCheck.CanOpen(child.Name))
                    {
                        found._left.Add(new(Path.Combine([.. at.Names, child.Name]), FolderCheck.CannotOpen));
                        continue;
                    }
                    var own = FolderCheck.Read(child.FullName);
                    next.Push((child.FullName, [.. at.Names, child.Name], depth, FolderCheck.Below(at.Check, at.Own, child.Name, own), own, doubt));
                }
            }
        }
        found._folders.Sort((a, b) => string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase));
        found._left.Sort((a, b) => string.Compare(a.Folder, b.Folder, StringComparison.OrdinalIgnoreCase));
        return found;
    }

    // The same folder with its names spelled as they are, since undo may have to make it again.
    private static string AsOnDisk(string root, string folder)
    {
        var path = root;
        foreach (var name in Path.GetRelativePath(root, folder).Split(Path.DirectorySeparatorChar))
        {
            // Windows takes no wildcards from here: they aren't allowed in names.
            var found = Directory.EnumerateDirectories(path, name).Select(Path.GetFileName).ToList();
            path = Path.Combine(path, found.Contains(name) || found.Count != 1 ? name : found[0]!);
        }
        return path;
    }

    private void Add(InsideFolder folder)
    {
        Files += folder.Files.Count;
        if (folder.Files.Count > 0) _folders.Add(folder);
    }

    private static IEnumerable<DirectoryInfo> Children(string folder)
    {
        try
        {
            return new DirectoryInfo(folder).GetDirectories("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System })
                .OrderByDescending(d => d.Name, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
