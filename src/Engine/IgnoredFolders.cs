using FileOrganizer.Storage;

namespace FileOrganizer.Engine;

/// <summary>The folders below the chosen one that the user wants left alone, together with everything inside them.</summary>
public sealed class IgnoredFolders
{
    // Paths below the chosen folder. Ones that are gone are left out, since the user couldn't stop ignoring them.
    private readonly HashSet<string> _below = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="root">The chosen folder. Ignoring it, or a folder it is inside, has no effect on what is sorted.</param>
    /// <param name="ignored">Full paths, as saved.</param>
    public IgnoredFolders(string root, IEnumerable<string> ignored)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        string[] roots = [root, RealPath.Of(root)]; // the same folder may have been reached in another way before
        foreach (var folder in ignored.Select(f => Path.TrimEndingDirectorySeparator(Path.GetFullPath(f))))
        {
            if (roots.Any(r => IsIn(r, folder))) Above = folder;
            else if (roots.FirstOrDefault(r => IsIn(folder, r)) is { } start && Directory.Exists(Path.Combine(root, folder[(start.Length + 1)..])))
                _below.Add(folder[(start.Length + 1)..]);
        }
        Paths = _below.Select(f => Path.Combine(root, f)).ToList();
    }

    /// <summary>The full paths of the ignored folders below the chosen one.</summary>
    public IReadOnlyList<string> Paths { get; }

    /// <summary>The chosen folder itself, or one that it is inside, if that is ignored.</summary>
    public string? Above { get; }

    /// <summary>The ignored folder that a path below the root is, or is inside, in a form to show. Null if there is none.</summary>
    public string? Find(IReadOnlyList<string> path)
    {
        if (_below.Count == 0) return null;
        for (var depth = 1; depth <= path.Count; depth++)
            if (_below.Contains(Path.Combine([.. path.Take(depth)]))) return string.Join(" / ", path.Take(depth));
        return null;
    }

    private static bool IsIn(string folder, string parent) =>
        (folder + Path.DirectorySeparatorChar).StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
