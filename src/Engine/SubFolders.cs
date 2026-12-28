using FileOrganizer.Platform;

namespace FileOrganizer.Engine;

/// <param name="Path">The full path.</param>
/// <param name="Name">Its name.</param>
/// <param name="Care">Protected if nothing may be put in it, counting the folders it is inside. Unsure if there is any other doubt.</param>
/// <param name="Reason">Why, such as "it looks like a game". Empty for ordinary folders.</param>
/// <param name="HasSubfolders">True if there is something to show below it. Protected folders are not opened.</param>
public sealed record SubFolder(string Path, string Name, Care Care, string Reason, bool HasSubfolders)
{
    /// <summary>True if its files are never sorted elsewhere, since they need each other. Others may still join them.</summary>
    public bool FilesStay { get; init; }
}

/// <summary>Lists folders one level at a time, so that the user can choose what to leave alone. It only reads.</summary>
public static class SubFolders
{
    /// <summary>The folders directly in a folder, by name. Hidden and system folders are left out.</summary>
    /// <param name="root">The folder being organized.</param>
    /// <param name="folder">The root itself, or a folder anywhere below it.</param>
    public static IReadOnlyList<SubFolder> In(string root, string folder)
    {
        root = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(root));
        folder = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(folder));
        var children = Shown(folder, int.MaxValue).OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (children.Count == 0) return [];

        var here = FolderCheck.Read(folder);
        var above = folder.Equals(root, StringComparison.OrdinalIgnoreCase) ? FolderCheck.Ordinary : FolderCheck.Within(root, folder);
        return children.Select(child =>
        {
            if (!FolderCheck.CanOpen(child.Name)) return new SubFolder(child.FullName, child.Name, Care.Protected, FolderCheck.CannotOpen, false);
            var check = above.RefusesFiles ? above : FolderCheck.Below(above, here, child.Name, FolderCheck.Read(child.FullName));
            // Files that need each other stay where they are, but others may still join them. So the user can ignore such a folder.
            var care = check is { Care: Care.Protected, RefusesFiles: false } ? Care.Unsure : check.Care;
            return new SubFolder(child.FullName, child.Name, care, check.Reason, care != Care.Protected && Shown(child.FullName, 1).Count > 0) { FilesStay = check.Care == Care.Protected };
        }).ToList();
    }

    private static List<DirectoryInfo> Shown(string folder, int most)
    {
        try
        {
            return new DirectoryInfo(folder)
                .EnumerateDirectories("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System })
                .Take(most).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
