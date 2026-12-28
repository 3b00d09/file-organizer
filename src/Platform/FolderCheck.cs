using System.Text.RegularExpressions;

namespace FileOrganizer.Platform;

public enum Care
{
    /// <summary>Its files stand on their own.</summary>
    Ordinary,

    /// <summary>It might be an app or a project. If files are moved in or out, the user must be shown.</summary>
    Unsure,

    /// <summary>Something would probably break, so it must be left alone.</summary>
    Protected,
}

/// <summary>
/// Decides how careful to be with a folder, from the names in it and from which files mention each other.
/// It only reads, and never opens files that are stored online.
/// </summary>
public sealed partial class FolderCheck
{
    private FolderCheck(Care care, string reason, bool onlyItsFiles = false) => (Care, Reason, OnlyItsFiles) = (care, reason, onlyItsFiles);

    public Care Care { get; private init; }

    /// <summary>Why, as the end of a sentence such as "it looks like a game". Empty for ordinary folders.</summary>
    public string Reason { get; private init; }

    /// <summary>
    /// True if the only worry is that files in it use each other. Adding another file is harmless then,
    /// but taking one away is not.
    /// </summary>
    public bool OnlyItsFiles { get; private init; }

    /// <summary>True if most files directly in it are ones that people open themselves, such as documents and pictures.</summary>
    public bool MostlyDocuments { get; private init; }

    /// <summary>Names of files and subfolders that only work side by side.</summary>
    public IReadOnlyList<IReadOnlySet<string>> Linked { get; private init; } = [];

    /// <summary>True if even adding a file could do harm.</summary>
    public bool RefusesFiles => Care == Care.Protected && !OnlyItsFiles;

    public bool IsLinked(string name) => Linked.Any(set => set.Contains(name));

    /// <summary>The strictest answer for a folder and the ones it is inside, up to but not including the root.</summary>
    public static FolderCheck Within(string root, string folder)
    {
        var strictest = new FolderCheck(Care.Ordinary, "");
        var path = root;
        foreach (var name in Path.GetRelativePath(root, folder).Split(Path.DirectorySeparatorChar))
        {
            var parent = path;
            path = Path.Combine(path, name);
            var here = Read(path);
            // A worry about loose scripts in a parent says nothing about its subfolders, unless they are used by them.
            if (strictest.Care == Care.Unsure && strictest.OnlyItsFiles) strictest = new(Care.Ordinary, "");
            if (here.Care >= strictest.Care) strictest = here;
            if (strictest.Care != Care.Protected && LinkedFiles.Find(new(parent)).Any(s => s.Contains(name)))
                strictest = new(Care.Protected, NeedEachOther);
            if (strictest.Care == Care.Protected) return strictest;
        }
        return strictest;
    }

    /// <summary>Checks one folder by itself.</summary>
    public static FolderCheck Read(string folder)
    {
        try
        {
            var special = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint;
            if ((File.GetAttributes(folder) & special) != 0) return new(Care.Protected, "it's hidden, or a link to somewhere else");
            var listing = new Listing(folder);
            var linked = LinkedFiles.Find(listing);
            var found = Judge(listing, linked);
            return new(found.Care, found.Reason, found.OnlyItsFiles) { Linked = linked, MostlyDocuments = listing.Documents * 2 >= listing.Files.Count };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new(Care.Protected, "it can't be read");
        }
    }

    private const string NeedEachOther = "its files need each other";
    private const string Project = "it looks like a code project";
    private const string Game = "it looks like a game";
    private const string App = "it looks like an app";
    private const string Work = "it looks like a project whose files must stay together";

    private static FolderCheck Judge(Listing l, IReadOnlyList<IReadOnlySet<string>> linked)
    {
        FolderCheck Safe(string reason) => new(Care.Protected, reason);
        FolderCheck Maybe(string reason) => new(Care.Unsure, reason);

        // Names that only belong to one kind of thing
        if (l.HasFolder(FileTypes.ProjectFolders) || (l.HasFolder("ProjectSettings") && l.HasFolder("Assets"))) return Safe(Project);
        if (l.HasFile(FileTypes.GameFiles) || l.HasFolder("steamapps") || l.HasFolder("MonoBleedingEdge")
            || (l.HasFile("options.txt") && (l.HasFolder("mods") || l.HasFolder("saves") || l.HasFolder("resourcepacks")))) return Safe(Game);
        if (l.Folders.Count > 0 && FileTypes.SaveFolders.Contains(l.Name)) return Safe("it looks like saved games");
        if (l.HasFile(FileTypes.AppFiles) || l.HasFolder("_CommonRedist") || l.Folders.Any(d => d.EndsWith(".app", StringComparison.OrdinalIgnoreCase))) return Safe(App);
        if (l.HasFolder("VIDEO_TS") || l.HasFolder("BDMV") || l.Name.ToUpperInvariant() is "VIDEO_TS" or "BDMV") return Safe("it's a copy of a disc");
        if (l.HasFolder(".obsidian")) return Safe(Work);

        // Code. A stray project file among documents could have been downloaded by itself.
        if (l.HasFile(FileTypes.ProjectFiles) || l.Any(FileTypes.ProjectTypes))
            return l.Documents < 3 || l.Code > 0 || l.HasCodeBelow() ? Safe(Project) : Maybe("it might be a code project");
        if (l.HasCodeBelow()) return Safe(Project);

        // Types that belong to games and apps
        int games = l.Count(FileTypes.GameTypes), parts = l.Count(FileTypes.AppTypes) + games;
        if (parts > 0)
            return parts >= l.Documents || (parts >= 3 && parts * 10 >= l.Documents) || (l.Programs > 0 && (parts + l.Programs) * 4 >= l.Files.Count)
                ? Safe(games * 2 >= parts ? Game : App)
                : Maybe("it has files that belong to an app or a game");

        // A program with its files next to it
        if (l.Programs > 0)
        {
            var clear = l.Count(FileTypes.AppFolders);
            var vague = l.Count(FileTypes.PossibleAppFolders);
            var own = linked.Where(s => s.Any(IsProgram)).Sum(s => s.Count);
            if (clear > 0 || vague >= 2 || own * 4 > l.Files.Count || l.HasAppPartsBelow() || (l.Support > 0 && vague > 0) || l.Support >= 2 && l.Support + l.Programs >= l.Documents || (l.Support > 0 && l.Documents == 0))
                return Safe("it looks like an app or a game");
            if (l.Support > 0 || l.Folders.Count > 0 || (l.Documents > 0 && l.Programs * 10 >= l.Files.Count)) return Maybe("it has a program that might use the other files");
        }

        // Projects of other programs, which remember where their files are
        if (l.Any(FileTypes.WorkTypes))
            return l.Documents - l.Media < 3 || l.Media > 0 || l.Folders.Count > 0 ? Safe(Work) : Maybe("it might be a project whose files belong together");

        // The app's own folder for code, where files that use each other are put together
        if (l.Code > 0 && l.Code == l.Files.Count && l.Folders.Count == 0 && l.Parent.Equals("Programming", StringComparison.OrdinalIgnoreCase)) return new(Care.Ordinary, "");

        var together = linked.Sum(s => s.Count);
        if (together > 0 && together * 2 >= l.Files.Count + linked.Sum(s => s.Count(l.Folders.Contains))) return new(Care.Protected, NeedEachOther, onlyItsFiles: true);

        if (l.Count([".jar"]) > 0) return Maybe("it might hold mods or parts of an app");
        if (l.Count([".opf"]) > 0) return Maybe("it might belong to an e-book app");
        if (l.Logs > 0 && l.Logs == l.Files.Count) return Maybe("it only has log files, which an app might still use");
        if (l.Unknown > 0 && l.Unknown * 2 >= l.Files.Count) return Maybe("it mostly has files the organizer doesn't know");
        if (l.Code > 0 && l.Code * 4 >= l.Files.Count) return new(Care.Unsure, "it has code that might use the other files", onlyItsFiles: true);
        if (l.Pages > 0 && l.Pictures > 0) return new(Care.Unsure, "it has web pages that might use the pictures", onlyItsFiles: true);
        return new(Care.Ordinary, "");
    }

    /// <summary>What is directly in a folder, sorted into kinds.</summary>
    internal sealed class Listing
    {
        private readonly string _path;

        public Listing(string folder)
        {
            _path = Path.TrimEndingDirectorySeparator(folder);
            foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
            {
                if (entry is DirectoryInfo)
                {
                    Folders.Add(entry.Name);
                    continue;
                }
                var type = entry.Extension.ToLowerInvariant();
                if (FileTypes.Ignored.Contains(type) || entry.Name.ToLowerInvariant() is "desktop.ini" or "thumbs.db" or ".ds_store") continue;
                Files.Add(entry.Name);
                if (entry is FileInfo file && ((int)file.Attributes & (int)(FileAttributes.Offline | FileAttributes.ReparsePoint) | ((int)file.Attributes & 0x440000)) == 0) Readable.Add(entry.Name);

                if (type is ".exe" or ".msi")
                {
                    if (IsProgram(entry.Name)) Programs++;
                    continue;
                }
                if (type == ".log") Logs++;
                var known = FileTypes.Documents.Contains(type);
                if (known) Documents++;
                if (FileTypes.Media.Contains(type)) Media++;
                if (FileTypes.Pictures.Contains(type)) Pictures++;
                if (type is ".html" or ".htm") Pages++;
                if (FileTypes.Code.Contains(type)) Code++;
                else if (!known)
                {
                    Support++;
                    if (type != ".jar") Unknown++;
                }
                else if (FileTypes.Scripts.Contains(type)) Support++;
            }
            // An installer works by itself, but one that has settings or data next to it is a program like any other.
            if (Support > 0) Programs += Files.Count(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && IsInstaller(f));
            if (Any([".jar"]) && (Any(FileTypes.Scripts) || HasFolder("lib") || HasFolder("libs"))) Programs++;
        }

        public string Name => Path.GetFileName(_path);
        public string Parent => Path.GetFileName(Path.GetDirectoryName(_path)) ?? "";
        public string FullPath => _path;
        public HashSet<string> Files { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Folders { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Files that can be opened without starting a download or following a link.</summary>
        public HashSet<string> Readable { get; } = new(StringComparer.OrdinalIgnoreCase);

        public int Documents { get; }
        public int Media { get; }
        public int Pictures { get; }
        public int Pages { get; }
        public int Code { get; }
        public int Logs { get; }
        public int Unknown { get; }

        /// <summary>Files that programs often need, such as settings and data.</summary>
        public int Support { get; }
        public int Programs { get; }

        public bool HasFile(string name) => Files.Contains(name);
        public bool HasFile(HashSet<string> names) => Files.Any(names.Contains);
        public bool HasFolder(string name) => Folders.Contains(name);
        public bool HasFolder(HashSet<string> names) => Folders.Any(names.Contains);
        public bool Any(HashSet<string> types) => Files.Concat(Folders).Any(f => types.Contains(Path.GetExtension(f)));
        public int Count(HashSet<string> names) => names.Count > 0 && names.First().StartsWith('.')
            ? Files.Concat(Folders).Count(f => names.Contains(Path.GetExtension(f))) : Folders.Count(names.Contains);

        /// <summary>True if a folder with a name that code projects use has code in it.</summary>
        public bool HasCodeBelow() => Folders.Where(FileTypes.CodeFolders.Contains).SelectMany(Below)
            .Any(f => FileTypes.Code.Contains(f.Extension) || f.Extension.Equals(".class", StringComparison.OrdinalIgnoreCase));

        /// <summary>True if subfolders have parts of an app or game, but no program of their own that they could belong to.</summary>
        public bool HasAppPartsBelow() => Folders.Any(name =>
        {
            var below = Below(name).ToList();
            return below.Any(f => FileTypes.GameTypes.Contains(f.Extension) || FileTypes.AppTypes.Contains(f.Extension)) && !below.Any(f => IsProgram(f.Name));
        });

        // Only looks at so many files, so that a huge folder can't take long.
        private IEnumerable<FileInfo> Below(string name) => new DirectoryInfo(Path.Combine(_path, name))
            .EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true }).Take(500);
    }

    internal static bool IsInstaller(string name) => InstallerName().IsMatch(name);

    internal static bool IsProgram(string name) => name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !IsInstaller(name);

    [GeneratedRegex(@"set-?up|install", RegexOptions.IgnoreCase)]
    private static partial Regex InstallerName();
}
