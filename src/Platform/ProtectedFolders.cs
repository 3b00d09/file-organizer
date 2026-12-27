namespace FileOrganizer.Platform;

/// <summary>Spots folders whose files depend on each other, so nothing should be added to them.</summary>
public static class ProtectedFolders
{
    private static readonly HashSet<string> Markers = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".svn", ".hg", ".vs", ".idea", "node_modules", "package.json", "cargo.toml", "go.mod", "pom.xml",
        "build.gradle", "build.gradle.kts", "pyproject.toml", "cmakelists.txt", "steam_appid.txt",
    };

    private static readonly HashSet<string> MarkerTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ".sln", ".slnx", ".csproj", ".vcxproj", ".iml", ".uproject", ".dll",
    };

    /// <summary>True for code projects, apps, and games, and for folders that can't be read.</summary>
    public static bool IsProtected(string folder)
    {
        try
        {
            return Directory.EnumerateFileSystemEntries(folder)
                .Any(p => Markers.Contains(Path.GetFileName(p)) || MarkerTypes.Contains(Path.GetExtension(p)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }
}
