using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace FileOrganizer.Platform;

/// <summary>Identifies one exact file. The ID stays the same when a file is moved or renamed on the same drive.</summary>
public sealed record FileIdentity(string Id, long Size, long Modified)
{
    /// <summary>Returns null if there is no readable file at the path.</summary>
    public static FileIdentity? TryRead(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (!GetFileInformationByHandle(handle, out var info)) throw new Win32Exception();
            // On USB sticks (FAT and exFAT), the usual ID can change when a file is moved. The moment it was created doesn't.
            var type = new char[32];
            var isSimple = GetVolumeInformationByHandle(handle, null, 0, 0, 0, 0, type, type.Length) && new string(type).TrimEnd('\0').Contains("FAT", StringComparison.OrdinalIgnoreCase);
            return new(
                isSimple ? $"{info.VolumeSerialNumber:X8}-C{File.GetCreationTimeUtc(handle).Ticks:X16}" : $"{info.VolumeSerialNumber:X8}-{info.FileIndexHigh:X8}{info.FileIndexLow:X8}",
                RandomAccess.GetLength(handle),
                File.GetLastWriteTimeUtc(handle).Ticks);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception)
        {
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint FileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime, LastAccessTime, LastWriteTime;
        public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInformation information);

    [DllImport("kernel32.dll", EntryPoint = "GetVolumeInformationByHandleW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeInformationByHandle(SafeFileHandle file, char[]? name, int nameSize, nint serial, nint longestName, nint flags, [Out] char[] type, int typeSize);
}
