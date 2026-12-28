using FileOrganizer.Platform;
using FileOrganizer.Storage;

namespace FileOrganizer.Engine;

/// <summary>A problem to show to the user as it is written.</summary>
public sealed class UserError(string message) : Exception(message);

/// <summary>The app's own data, and the rules for which folders it may organize.</summary>
public static class AppData
{
    /// <summary>Kept outside any folder being organized.</summary>
    public static string Folder => Path.GetFullPath(
        Environment.GetEnvironmentVariable("FILE_ORGANIZER_DATA")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".file-organizer"));

    public static bool HasHistory => File.Exists(Path.Combine(Folder, "history.db"));

    /// <summary>Opens the history and settles anything left unfinished by a crash.</summary>
    public static History OpenHistory(out Organizer organizer, out int recovered)
    {
        History history;
        try
        {
            history = new History(Folder);
        }
        catch (IOException)
        {
            throw new UserError("The organizer is already running, or its history can't be opened. Nothing was changed.");
        }
        organizer = new Organizer(history);
        recovered = organizer.Recover();
        return history;
    }

    public static IReadOnlyList<(string Code, string? Label)> KnownCourses()
    {
        if (!HasHistory) return [];
        using var history = OpenHistory(out _, out _);
        return history.Courses();
    }

    /// <summary>Folders the user chose to leave alone, as full paths.</summary>
    public static IReadOnlyList<string> IgnoredFolders()
    {
        if (!HasHistory) return [];
        using var history = OpenHistory(out _, out _);
        return history.IgnoredFolders();
    }

    /// <summary>Where the app has put files before, as full paths.</summary>
    public static IReadOnlyList<string> Placed()
    {
        if (!HasHistory) return [];
        using var history = OpenHistory(out _, out _);
        return history.Placed();
    }

    /// <summary>Throws a UserError if the folder must not be organized.</summary>
    public static void CheckSafeToOrganize(string folder)
    {
        CheckSafe(folder);
        // The same folder may be reached through a mapped drive or a link.
        if (Directory.Exists(folder) && RealPath.Of(folder) is var real && !real.Equals(folder, StringComparison.OrdinalIgnoreCase)) CheckSafe(real);
    }

    private static void CheckSafe(string folder)
    {
        static string Known(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        if (!Directory.Exists(folder)) throw new UserError($"Folder not found: {folder}");
        if (Path.GetPathRoot(folder) == folder || IsInside(folder, Known(Environment.SpecialFolder.Windows))
            || IsInside(folder, Known(Environment.SpecialFolder.ProgramFiles)) || IsInside(folder, Known(Environment.SpecialFolder.ProgramFilesX86))
            || string.Equals(folder, Known(Environment.SpecialFolder.UserProfile), StringComparison.OrdinalIgnoreCase))
            throw new UserError("That folder belongs to Windows or your apps, so it can't be organized.");
        if (Path.Exists(Path.Combine(folder, ".git"))) throw new UserError("That folder is a code project, so it can't be organized.");
        if (File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint)) throw new UserError("That folder is a link to somewhere else.");
        // Downloads and the like can hold loose parts of apps, but they are never an app themselves.
        if (!Known(Environment.SpecialFolder.DesktopDirectory).Equals(folder, StringComparison.OrdinalIgnoreCase)
            && !Known(Environment.SpecialFolder.MyDocuments).Equals(folder, StringComparison.OrdinalIgnoreCase)
            && !Path.Combine(Known(Environment.SpecialFolder.UserProfile), "Downloads").Equals(folder, StringComparison.OrdinalIgnoreCase)
            && FolderCheck.Read(folder) is { Care: Care.Protected, MostlyDocuments: false } check)
            throw new UserError($"That folder can't be organized because {check.Reason}.");
        if (IsInside(Folder, folder) || IsInside(RealPath.Of(Folder), folder)) throw new UserError("The organizer keeps its own history in there, so it can't be organized.");
    }

    public static bool IsSyncedByOneDrive(string folder) =>
        Environment.GetEnvironmentVariable("OneDrive") is { } synced && (IsInside(folder, synced) || IsInside(RealPath.Of(folder), synced));

    private static bool IsInside(string folder, string parent) => parent.Length > 0
        && (folder + Path.DirectorySeparatorChar).StartsWith(
            Path.TrimEndingDirectorySeparator(parent) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
