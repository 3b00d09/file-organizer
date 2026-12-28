using System.Security.AccessControl;
using System.Security.Principal;

namespace FileOrganizer.Platform;

/// <summary>Finds and removes folders that have nothing left in them. A folder with anything in it, hidden or not, always stays.</summary>
public static class EmptyFolders
{
    /// <summary>
    /// Which of these folders would be empty after the moves, deepest first. Folders that were empty before don't count.
    /// It only reads.
    /// </summary>
    /// <param name="folders">Full paths of folders that may be removed.</param>
    /// <param name="moves">Where files are and where they would go, as full paths.</param>
    public static IReadOnlyList<string> After(IReadOnlySet<string> folders, IReadOnlyCollection<(string From, string To)> moves)
    {
        var leaving = moves.Select(m => m.From).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var filled = moves.SelectMany(m => Above(m.To)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var empty = new List<string>();
        var gone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in moves.SelectMany(m => Above(m.From)).Distinct(StringComparer.OrdinalIgnoreCase).Where(folders.Contains).OrderByDescending(f => f.Length))
        {
            if (filled.Contains(folder) || !IsPlain(folder)) continue;
            try
            {
                if (!Directory.EnumerateFileSystemEntries(folder).All(e => leaving.Contains(e) || gone.Contains(e))) continue;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            empty.Add(folder);
            gone.Add(folder);
        }
        return empty;
    }

    /// <summary>
    /// True for a folder that would be the same if it was made again. Windows marks folders with a role of their own, such
    /// as "Camera Roll", as read-only or system folders, a link only looks like a folder, and a folder can have its own
    /// settings for who may open it.
    /// </summary>
    public static bool IsPlain(string folder)
    {
        try
        {
            if ((File.GetAttributes(folder) & (FileAttributes.ReadOnly | FileAttributes.System | FileAttributes.Hidden | FileAttributes.ReparsePoint
                | FileAttributes.Compressed | FileAttributes.Encrypted)) != 0) return false;
            if (!OperatingSystem.IsWindows()) return true;
            var access = new DirectoryInfo(folder).GetAccessControl(AccessControlSections.Access);
            return !access.AreAccessRulesProtected && access.GetAccessRules(includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier)).Count == 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>The folder a file or folder is in, the folder that one is in, and so on.</summary>
    public static IEnumerable<string> Above(string path)
    {
        for (var folder = Path.GetDirectoryName(path); folder is not null; folder = Path.GetDirectoryName(folder)) yield return folder;
    }
}
