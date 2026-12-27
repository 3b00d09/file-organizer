using System.Runtime.InteropServices;

namespace FileOrganizer.Platform;

public static class KnownFolders
{
    /// <summary>The real Downloads folder, even if it was moved to another drive.</summary>
    public static string Downloads()
    {
        if (OperatingSystem.IsWindows()
            && SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, 0, out var path) == 0)
        {
            try
            {
                if (Marshal.PtrToStringUni(path) is { Length: > 0 } folder) return folder;
            }
            finally
            {
                Marshal.FreeCoTaskMem(path);
            }
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, nint token, out nint path);
}
