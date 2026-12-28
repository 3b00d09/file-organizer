using FileOrganizer.Analysis;
using FileOrganizer.Core;
using FileOrganizer.Platform;

namespace FileOrganizer.Engine;

/// <summary>Looks at the folders that are already there. It only reads, and never changes them.</summary>
internal static class ExistingFolders
{
    private const int MaxDepth = 3;
    private const int MaxFolders = 1000;
    private const int SampleSize = 8;
    private const long MaxSampleBytes = 20 * 1024 * 1024;

    public static FolderMatcher Match(string root, CourseCatalog courses, IgnoredFolders ignored, CancellationToken stop)
    {
        var sorter = new Sorter(courses);
        var topics = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        return new(Scan(root, ignored), courses, folder =>
        {
            var path = Path.Combine([root, .. folder]);
            if (!topics.TryGetValue(path, out var found)) topics[path] = found = Topics(path, sorter, stop);
            return found;
        }, Path.GetFileName(root));
    }

    /// <summary>Folders that may receive files, as names below the root.</summary>
    internal static IReadOnlyList<IReadOnlyList<string>> Scan(string root, IgnoredFolders ignored)
    {
        var found = new List<IReadOnlyList<string>>();
        var next = new Queue<IReadOnlyList<string>>([[]]);
        while (next.TryDequeue(out var parent) && found.Count < MaxFolders)
        {
            var holder = FolderCheck.Read(Path.Combine([root, .. parent]));
            foreach (var folder in Children(Path.Combine([root, .. parent])))
            {
                if (FolderMatcher.IsPutAway(folder.Name) || holder.IsLinked(folder.Name)) continue;
                IReadOnlyList<string> path = [.. parent, folder.Name];
                if (ignored.Find(path) is not null) continue;
                // An unsure folder is left out too, unless the only doubt is about files that are already in it.
                var check = FolderCheck.Read(folder.FullName);
                if (check.Care == Care.Protected || (check.Care == Care.Unsure && !check.OnlyItsFiles)) continue;
                found.Add(path);
                if (path.Count < MaxDepth) next.Enqueue(path);
            }
        }
        return found;
    }

    private static DirectoryInfo[] Children(string folder)
    {
        try
        {
            return new DirectoryInfo(folder).GetDirectories().Where(d => FolderCheck.CanOpen(d.Name)).ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>The clear topics of a few files in a folder.</summary>
    private static IReadOnlyList<string> Topics(string folder, Sorter sorter, CancellationToken stop)
    {
        try
        {
            return new DirectoryInfo(folder).GetFiles()
                .Where(f => !FileReader.ShouldSkip(f) && f.Length <= MaxSampleBytes)
                .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).Take(SampleSize)
                .Select(f =>
                {
                    stop.ThrowIfCancellationRequested();
                    return sorter.Suggest(FileReader.Read(f.FullName)).Decide(80);
                })
                .Where(d => d.Outcome == Outcome.Sorted).Select(d => d.Path[0]).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
