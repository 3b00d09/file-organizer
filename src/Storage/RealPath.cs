using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace FileOrganizer.Storage;

/// <summary>Finds where a folder really is, so that it is recognized when it's reached through a link or a mapped drive.</summary>
public static class RealPath
{
    /// <summary>The path without links, or simply the full path if the folder can't be opened.</summary>
    public static string Of(string folder)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (!OperatingSystem.IsWindows()) return folder;
        const uint shareAll = 7, openExisting = 3, allowFolders = 0x02000000;
        using var handle = CreateFile(folder, 0, shareAll, 0, openExisting, allowFolders, 0);
        if (handle.IsInvalid) return folder;
        var name = new char[32768];
        var length = GetFinalPathNameByHandle(handle, name, (uint)name.Length, 0);
        if (length == 0 || length >= name.Length) return folder;
        var path = new string(name, 0, (int)length);
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) path = @"\\" + path[8..];
        else if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) path = path[4..];
        return Path.TrimEndingDirectorySeparator(path);
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint creation, uint flags, nint template);

    [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle file, [Out] char[] path, uint size, uint flags);
}
