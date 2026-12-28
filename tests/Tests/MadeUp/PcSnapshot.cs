using System.Security.Cryptography;
using FileOrganizer.Platform;

namespace FileOrganizer.Tests.MadeUp;

/// <summary>Every file and folder in a made-up PC at one moment, and what went wrong between two moments.</summary>
internal sealed class PcSnapshot
{
    // Where each file is, and what is in it. The date is included, since moving a file must not change it.
    private readonly SortedDictionary<string, string> _files = new(StringComparer.Ordinal);
    private readonly SortedSet<string> _folders = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, string> _elsewhere = new(StringComparer.Ordinal);

    public PcSnapshot(MadeUpPc pc)
    {
        Read(pc.Root, pc.Root, _files, _folders);
        Read(pc.Elsewhere, pc.Elsewhere, _elsewhere, new HashSet<string>());
    }

    public IReadOnlyCollection<string> Files => _files.Keys;
    public IReadOnlyCollection<string> Folders => _folders;
    public int Depth => _files.Keys.Select(f => f.Count(c => c == Path.DirectorySeparatorChar)).DefaultIfEmpty().Max();

    /// <summary>Where the two differ, or nothing if they are exactly the same.</summary>
    public IEnumerable<string> Differences(PcSnapshot after) =>
        Compare(_files, after._files).Concat(Compare(_elsewhere, after._elsewhere).Select(d => $"outside the folder: {d}"))
            .Concat(_folders.Except(after._folders).Select(f => $"folder gone: {f}"))
            .Concat(after._folders.Except(_folders).Select(f => $"new folder: {f}"));

    /// <summary>Files that were lost, changed, or copied, wherever they are now.</summary>
    public IEnumerable<string> LostOrChanged(PcSnapshot after)
    {
        static Dictionary<string, int> Count(PcSnapshot s) => s._files.GroupBy(f => $"{Path.GetFileName(f.Key)} {f.Value}").ToDictionary(g => g.Key, g => g.Count());
        var (old, now) = (Count(this), Count(after));
        return old.Keys.Union(now.Keys).Where(k => old.GetValueOrDefault(k) != now.GetValueOrDefault(k)).Select(k => $"lost, changed, or copied: {k}")
            .Concat(Compare(_elsewhere, after._elsewhere).Select(d => $"outside the folder: {d}"));
    }

    /// <summary>Anything added to, taken from, or changed in a folder that needs at least this much care.</summary>
    public IEnumerable<string> Touched(PcSnapshot after, MadeUpPc pc, Care care) =>
        pc.Folders.Where(f => f.Kind.Care >= care).SelectMany(folder =>
            Compare(Inside(_files, folder.Path), Inside(after._files, folder.Path)).Select(d => $"{folder.Kind}: {d}")).Distinct();

    public bool Changed(PcSnapshot after, string folder) => Compare(Inside(_files, folder), Inside(after._files, folder)).Any();

    /// <summary>Things that only work side by side, but no longer are, or that lost a part.</summary>
    public IEnumerable<string> Separated(PcSnapshot after, MadeUpPc pc)
    {
        bool Exists(string path) => after._files.ContainsKey(path) || after._folders.Contains(path);
        return pc.Together.Where(set => set.Any(Exists) && !set.All(Exists)).Select(set => $"split up: {string.Join(" and ", set)}")
            .Concat(pc.Together.SelectMany(set => set).SelectMany(part => Inside(_files, part).Keys).Where(f => !after._files.ContainsKey(f)).Select(f => $"taken from a set: {f}"));
    }

    private static Dictionary<string, string> Inside(IDictionary<string, string> files, string folder) =>
        files.Where(f => MadeUpPc.IsIn(f.Key, folder)).ToDictionary();

    private static IEnumerable<string> Compare(IDictionary<string, string> old, IDictionary<string, string> now) =>
        old.Keys.Where(k => !now.ContainsKey(k)).Select(k => $"gone: {k}")
            .Concat(now.Keys.Where(k => !old.ContainsKey(k)).Select(k => $"new: {k}"))
            .Concat(old.Where(f => now.TryGetValue(f.Key, out var other) && other != f.Value).Select(f => $"changed: {f.Key}"));

    private static void Read(string root, string folder, IDictionary<string, string> files, ISet<string> folders)
    {
        foreach (var entry in new DirectoryInfo(folder).GetFileSystemInfos())
        {
            var name = Path.GetRelativePath(root, entry.FullName);
            if (entry is FileInfo file)
            {
                files[name] = $"{Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file.FullName)))[..16]} {file.LastWriteTimeUtc.Ticks}";
                continue;
            }
            folders.Add(name);
            if (!entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) Read(root, entry.FullName, files, folders);
        }
    }
}
