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

    // True if something in it leaves no doubt, however many documents are next to it.
    private bool Certain { get; init; }

    /// <summary>The answer when there is nothing to worry about.</summary>
    public static FolderCheck Ordinary { get; } = new(Care.Ordinary, "");

    public Care Care { get; private init; }

    /// <summary>Why, as the end of a sentence such as "it looks like a game". Empty for ordinary folders.</summary>
    public string Reason { get; private init; }

    /// <summary>
    /// True if the only worry is that files in it use each other. Adding another file is harmless then,
    /// but taking one away is not.
    /// </summary>
    public bool OnlyItsFiles { get; private init; }

    /// <summary>True if a doubt about its files is also about the ones in its subfolders.</summary>
    private bool CoversSubfolders { get; init; }

    /// <summary>True if most files directly in it are ones that people open themselves, such as documents and pictures.</summary>
    public bool MostlyDocuments { get; private init; }

    /// <summary>Names of files and subfolders that only work side by side.</summary>
    public IReadOnlyList<IReadOnlySet<string>> Linked { get; private init; } = [];

    /// <summary>
    /// The same, plus weaker signs, such as a script that opens every table next to it. These are enough to keep a file
    /// in its folder, but too weak to leave a loose file unsorted.
    /// </summary>
    public IReadOnlyList<IReadOnlySet<string>> LinkedInside => Weak.Value;

    // Finding these takes much more reading, so that waits until they are needed.
    private Lazy<IReadOnlyList<IReadOnlySet<string>>> Weak { get; init; } = new(() => []);

    /// <summary>Subfolders with media that a project here, or in the folder next to them, might use.</summary>
    private HashSet<string> Doubted { get; init; } = [];

    /// <summary>True if even adding a file could do harm.</summary>
    public bool RefusesFiles => Care == Care.Protected && !OnlyItsFiles;

    /// <summary>
    /// False for names that end in a space or a dot. Windows drops those, so opening "Photos " would open "Photos" instead.
    /// </summary>
    public static bool CanOpen(string name) => !name.EndsWith(' ') && !name.EndsWith('.');

    public const string CannotOpen = "its name ends in a space or a dot, so Windows can mistake it for another folder";

    public bool IsLinked(string name) => LinkedInside.Any(set => set.Contains(name));

    /// <summary>The strictest answer for a folder and the ones it is inside, up to but not including the root.</summary>
    public static FolderCheck Within(string root, string folder)
    {
        var strictest = new FolderCheck(Care.Ordinary, "");
        var path = root;
        var parent = Read(root);
        foreach (var name in Path.GetRelativePath(root, folder).Split(Path.DirectorySeparatorChar))
        {
            path = Path.Combine(path, name);
            var here = Read(path);
            strictest = Below(strictest, parent, name, here);
            if (strictest.RefusesFiles) return strictest;
            parent = here;
        }
        return strictest;
    }

    /// <summary>The strictest answer for a folder, given the one for the folders it is inside.</summary>
    /// <param name="above">The answer for the folder it is in.</param>
    /// <param name="parent">The answer for the folder it is in by itself.</param>
    /// <param name="name">The name of the folder.</param>
    /// <param name="here">The answer for the folder by itself.</param>
    public static FolderCheck Below(FolderCheck above, FolderCheck parent, string name, FolderCheck here)
    {
        if (above.RefusesFiles) return above;
        // A worry about loose scripts in a parent says nothing about its subfolders, unless they are used by them, or
        // have a name such as "images". In that case it also covers everything below that folder.
        if (above.Care == Care.Unsure && above.OnlyItsFiles && !above.CoversSubfolders) above = FileTypes.PartFolders.Contains(name) ? new(Care.Unsure, above.Reason) : Ordinary;
        if (above.Care == Care.Ordinary && parent.Doubted.Contains(name)) above = new(Care.Unsure, "a project next to it might use its files");
        var strictest = here.Care >= above.Care ? here : above;
        return parent.IsLinked(name) && strictest.Care != Care.Protected ? new(Care.Protected, NeedEachOther, onlyItsFiles: true) : strictest;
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
            return new(found.Care, found.Reason, found.OnlyItsFiles)
            {
                Linked = linked,
                Weak = new(() => [.. linked, .. LinkedFiles.FindWeak(listing)]),
                Doubted = listing.ProjectMedia(),
                MostlyDocuments = !found.Certain && listing.Files.Count > 0 && listing.Documents * 2 >= listing.Files.Count,
            };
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
    private const string UsesOthers = "it has a program that might use the other files";
    private const string Work = "it looks like a project whose files must stay together";

    private static FolderCheck Judge(Listing l, IReadOnlyList<IReadOnlySet<string>> linked)
    {
        FolderCheck Sure(string reason) => new(Care.Protected, reason) { Certain = true };
        FolderCheck Safe(string reason) => new(Care.Protected, reason);
        FolderCheck Maybe(string reason) => new(Care.Unsure, reason);
        FolderCheck MaybeItsFiles(string reason) => new(Care.Unsure, reason, onlyItsFiles: true);

        // Names that only belong to one kind of thing
        if (l.HasFolder("ProjectSettings") && l.HasFolder("Assets")) return Sure(Project);
        if (l.HasFolder(FileTypes.ProjectFolders)) return Safe(Project);
        if (FileTypes.Packages.Contains(Path.GetExtension(l.Name))) return Sure("an app uses it as a single file");
        if (l.HasFile(FileTypes.GameFiles) || l.HasFolder("steamapps") || l.HasFolder("MonoBleedingEdge")
            || (l.HasFile("options.txt") && (l.HasFolder("mods") || l.HasFolder("saves") || l.HasFolder("resourcepacks")))) return Sure(Game);
        if (l.Folders.Count > 0 && (FileTypes.SaveFolders.Contains(l.Name) || (FileTypes.PossibleSaveFolders.Contains(l.Name) && l.HasMoreThanDocumentsBelow()))) return Sure("it looks like saved games");
        if (l.HasFile(FileTypes.AppFiles) || l.HasFolder("_CommonRedist") || l.Folders.Any(d => d.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
            || (l.HasFile("autorun.inf") && l.Files.Any(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))) return Sure(App);
        if (l.HasFolder("VIDEO_TS") || l.HasFolder("BDMV") || l.Name.ToUpperInvariant() is "VIDEO_TS" or "BDMV") return Sure("it's a copy of a disc");
        if (l.HasFolder(".obsidian")) return Sure(Work);
        foreach (var (names, reason) in FileTypes.FolderSets)
            if (names.All(n => l.HasFolder(n) && !l.HasPapers(n))) return Maybe(reason);
        if (l.HasFolder(".stfolder") || l.HasFolder(".sync") || l.HasFile("sync.ffs_db") || l.HasFile(".stignore")) return Maybe("a program keeps it the same as a folder somewhere else");
        if (l.Files.Count(f => ConsoleGame().IsMatch(f)) * 2 > l.Files.Count) return Maybe("it looks like games for a console");
        if (l.HasFile(FileTypes.KeyFiles)) return Maybe("it has a file that keeps track of the others");

        // Code. A stray project file among documents could have been downloaded by itself.
        if (l.HasFile(FileTypes.ProjectFiles) || l.Any(FileTypes.ProjectTypes))
            return l.Documents < 3 || l.Code > 0 || l.HasCodeBelow() ? Safe(Project) : Maybe("it might be a code project");
        if (l.HasCodeBelow() || (l.HasFile("requirements.txt") && l.Code > 0)) return Safe(Project);

        // Types that belong to games and apps
        int games = l.Count(FileTypes.GameTypes), parts = l.Count(FileTypes.AppTypes) + games;
        if (parts > 0)
            return parts >= l.Documents || (parts >= 3 && parts * 10 >= l.Documents) || (l.Programs > 0 && (parts + l.Programs) * 4 >= l.Files.Count)
                ? Safe(games * 2 >= parts ? Game : App)
                : Maybe("it has files that belong to an app or a game");

        // A program with its files next to it
        if (l.Programs > 0)
        {
            var clear = l.PartsIn(FileTypes.AppFolders);
            // Folders with names such as "Music" say little if there are many documents.
            var vague = l.Documents < 8 ? l.PartsIn(FileTypes.PossibleAppFolders) : 0;
            var own = linked.Where(s => s.Any(IsProgram)).Sum(s => s.Count);
            if ((clear > 0 && l.Documents < 8) || vague >= 2 || own * 4 > l.Files.Count || l.HasAppPartsBelow() || (l.Support > 0 && vague > 0) || l.Support >= 2 && l.Support + l.Programs >= l.Documents || (l.Support > 0 && l.Documents == 0))
                return Safe("it looks like an app or a game");
            if (l.Support > 0 || clear + vague > 0 || (l.Documents > 0 && (l.Programs * 10 >= l.Files.Count || l.Papers == 0))) return l.Documents - l.Media >= 8 || (l.Programs == 1 && l.Support == 0 && clear + vague == 0) ? MaybeItsFiles(UsesOthers) : Maybe(UsesOthers);
        }
        if (!(l.Folders.Count == 0 && FileTypes.InstallerFolders.Contains(l.Name)) && (l.HasFile("setup.exe") || l.HasFile("install.exe")) && l.Documents < 3 && (l.Folders.Count > 0 || l.Files.Any(f => f.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))))
            return Maybe("it looks like an installer with its parts");

        // Projects of other programs, which remember where their files are
        if (l.Any(FileTypes.WorkTypes))
            return l.Documents - l.Media < 3 || l.Media > 0 || l.Folders.Count > 0 ? Safe(Work) : Maybe("it might be a project whose files belong together");

        // The app's own folder for code, where files that use each other are put together
        if (l.Code > 0 && l.Code == l.Files.Count && l.Folders.Count == 0 && l.Parent.Equals("Programming", StringComparison.OrdinalIgnoreCase)) return new(Care.Ordinary, "");

        var together = linked.Sum(s => s.Count);
        if (together > 0 && together * 2 >= l.Files.Count + linked.Sum(s => s.Count(l.Folders.Contains))) return new(Care.Protected, NeedEachOther, onlyItsFiles: true);

        // One file that needs the others is easily missed among many ordinary ones, so its share doesn't matter
        if (l.Any(FileTypes.KeyTypes) || l.Files.Any(f => f.Contains("xref", StringComparison.OrdinalIgnoreCase) && f.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase))
            || (l.Any([".fbx"]) && l.Pictures > 0) || (l.Any([".ai"]) && l.HasFolder("Links"))) return new(Care.Unsure, "it has a file that might need the others", onlyItsFiles: true) { CoversSubfolders = l.Documents - l.Media < 8 };
        if (l.Count([".one"]) > 1 || l.Any([".onetoc2"])) return Maybe("its files might belong to one notebook");
        if (l.Settings > 0 && l.Media * 2 >= l.Files.Count) return MaybeItsFiles("it has settings that might belong to the other files");
        if (l.Strange > 0 && l.Media * 2 >= l.Files.Count) return MaybeItsFiles("it has a file the organizer doesn't know, which might use the others");
        if (l.Files.Any(f => FileHistory().IsMatch(f))) return Maybe("Windows might keep older versions of your files in it");
        if (l.HasFolder("CaptureOne")) return MaybeItsFiles("a photo app keeps its edits in it");
        if (l.Name.Equals("roms", StringComparison.OrdinalIgnoreCase) || l.Files.Any(f => f.Contains(".dblock.", StringComparison.OrdinalIgnoreCase))) return Maybe("an app might need its files as they are");
        if (l.Unchecked) return MaybeItsFiles("it has too many pages to check whether they use the other files");
        if (l.NumberedPictures) return MaybeItsFiles("its pictures look like parts of a film or animation");
        if (l.Captions >= 8 && l.Captions * 5 >= l.Files.Count * 2) return MaybeItsFiles("its texts seem to describe its pictures");

        if (l.Count([".jar"]) > 0) return Maybe("it might hold mods or parts of an app");
        if (l.Count([".opf"]) > 0) return Maybe("it might belong to an e-book app");
        if (l.Logs > 0 && l.Logs == l.Files.Count) return Maybe("it only has log files, which an app might still use");
        if (l.Unknown > 0 && l.Unknown * (l.Unknown == 1 ? 2 : 3) >= l.Files.Count) return Maybe("it has many files the organizer doesn't know");
        if (l.Code > 0 && (l.Code * 4 >= l.Files.Count || l.Media * 2 >= l.Files.Count || l.HasFolder(FileTypes.PartFolders)) || l.HasPossibleCodeBelow())
            return MaybeItsFiles("it has code that might use the other files");
        if (l.PagesUseMore && l.Pictures > 0) return MaybeItsFiles("it has web pages that might use the pictures");
        return new(Care.Ordinary, "");
    }

    /// <summary>What is directly in a folder, sorted into kinds.</summary>
    internal sealed class Listing
    {
        private readonly string _path;
        private readonly HashSet<string> _surveys = new(StringComparer.OrdinalIgnoreCase);

        public Listing(string folder)
        {
            _path = Path.TrimEndingDirectorySeparator(folder);
            var others = new List<string>();
            foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
            {
                if (entry is DirectoryInfo)
                {
                    Folders.Add(entry.Name);
                    continue;
                }
                var type = entry.Extension.ToLowerInvariant();
                if (type == ".sav" && IsSurvey(entry.FullName)) type = ".csv"; // a table of answers, not a saved game
                if (FileTypes.Ignored.Contains(type) || entry.Name.ToLowerInvariant() is "desktop.ini" or "thumbs.db" or ".ds_store") continue;
                Files.Add(entry.Name);
                if (type != entry.Extension.ToLowerInvariant()) _surveys.Add(entry.Name);
                if (entry is FileInfo file && ((int)file.Attributes & (int)(FileAttributes.Offline | FileAttributes.ReparsePoint) | ((int)file.Attributes & 0x440000)) == 0) Readable.Add(entry.Name);

                if (type is ".exe" or ".msi")
                {
                    if (IsProgram(entry.Name)) Programs++;
                    continue;
                }
                if (type == ".log") Logs++;
                var known = FileTypes.Documents.Contains(type);
                if (known) Documents++;
                if (FileTypes.Papers.Contains(type)) Papers++;
                if (FileTypes.Media.Contains(type)) Media++;
                if (FileTypes.Pictures.Contains(type)) Pictures++;
                if (type is ".html" or ".htm") Pages++;
                if (FileTypes.Code.Contains(type)) Code++;
                else if (!known) others.Add(entry.Name);
                if (FileTypes.Scripts.Contains(type)) Support++;
            }
            var stems = Files.Where(f => FileTypes.Documents.Contains(Path.GetExtension(f))).Select(Path.GetFileNameWithoutExtension).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var name in others)
            {
                var stem = Path.GetFileNameWithoutExtension(name);
                if (FileTypes.Companions.Contains(Path.GetExtension(name)) && (Files.Contains(stem) || stems.Contains(stem) || (stem.EndsWith("M01", StringComparison.OrdinalIgnoreCase) && stems.Contains(stem[..^3])))) continue;
                Support++;
                if (!name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)) Unknown++;
                if (FileTypes.Settings.Contains(Path.GetExtension(name))) Settings++;
                else if (!FileTypes.Strays.Contains(Path.GetExtension(name))) Strange++;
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
        public int Papers { get; }
        public int Media { get; }
        public int Pictures { get; }
        public int Pages { get; }
        public int Code { get; }
        public int Logs { get; }
        public int Unknown { get; }
        public int Settings { get; }

        /// <summary>Unknown files that could be a project of some program.</summary>
        public int Strange { get; }

        /// <summary>True if there was more to read than there was time for.</summary>
        public bool Unchecked { get; set; }

        /// <summary>True if a web page uses something that wasn't found, or has a script that could use anything.</summary>
        public bool PagesUseMore { get; set; }

        /// <summary>True if it is a long row of numbered pictures without gaps. Cameras and phones put letters such as "IMG" first.</summary>
        public bool NumberedPictures => Pictures >= 24 && Files.Select(f => Frame().Match(f)).Where(m => m.Success).GroupBy(m => m.Groups[1].Value, m => long.Parse(m.Groups[2].Value), StringComparer.OrdinalIgnoreCase)
            .Any(g => g.Count() * 10 >= Files.Count * 9 && g.Max() - g.Min() + 1 == g.Distinct().Count());

        /// <summary>How many pictures have a text with the same name.</summary>
        public int Captions => Files.Count(f => FileTypes.Pictures.Contains(Path.GetExtension(f)) && Files.Contains(Path.ChangeExtension(f, ".txt")));

        /// <summary>Subfolders with media that belongs to a project here, or in the folder next to them.</summary>
        public HashSet<string> ProjectMedia()
        {
            static bool IsProject(string file) => FileTypes.WorkTypes.Contains(Path.GetExtension(file)) || FileTypes.KeyTypes.Contains(Path.GetExtension(file));
            bool Mostly(string folder, HashSet<string> types)
            {
                var files = Below(folder).ToList();
                return files.Count > 0 && files.Count(f => types.Contains(f.Extension)) * 2 >= files.Count;
            }
            bool IsMedia(string folder) => Mostly(folder, FileTypes.Media);
            // "02_Footage" is named the way people name the parts of one project.
            static bool IsPart(string folder) => Ordered().Replace(folder, "") is var name && (name.Length < folder.Length || FileTypes.PartFolders.Contains(name) || FileTypes.MediaFolders.Contains(name));

            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (Folders.Count == 0) return found;
            if (Files.Any(IsProject)) found.UnionWith(Folders.Where(IsMedia));
            if (Folders.Take(40).Any(f => Directly(f).Any(n => FileTypes.PhotoCatalogs.Contains(Path.GetExtension(n)))))
                found.UnionWith(Folders.Where(f => Mostly(f, FileTypes.Pictures) || Mostly(f, FileTypes.Videos)));
            // "barn.files" and "bracket_files" are parts of "barn.psx" and "bracket.wbpj"
            foreach (var stem in Files.Where(IsProject).Select(Path.GetFileNameWithoutExtension))
                found.UnionWith(Folders.Where(d => d.Equals(stem + ".files", StringComparison.OrdinalIgnoreCase) || d.Equals(stem + "_files", StringComparison.OrdinalIgnoreCase)));
            if (found.Count == 0 && !Files.Any(IsProject) && Folders.Any(IsPart) && Folders.Count(IsPart) * 3 >= Folders.Count && Folders.Take(40).Any(f => Directly(f) is var files && files.Any(IsProject) && files.Count(n => FileTypes.Papers.Contains(Path.GetExtension(n))) < 3))
            {
                var written = Folders.Take(40).SelectMany(Directly).Where(IsProject).All(f => FileTypes.WrittenTypes.Contains(Path.GetExtension(f)));
                found.UnionWith(Folders.Where(f => IsPart(f) && (written ? Mostly(f, FileTypes.Pictures) : IsMedia(f))));
            }
            return found;
        }

        private List<string> Directly(string folder)
        {
            try
            {
                return new DirectoryInfo(Path.Combine(_path, folder)).EnumerateFiles("*", new EnumerationOptions { IgnoreInaccessible = true }).Take(500).Select(f => f.Name).ToList();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return [];
            }
        }

        /// <summary>Files that programs often need, such as settings and data.</summary>
        public int Support { get; }
        public int Programs { get; }

        public bool HasFile(string name) => Files.Contains(name);
        public bool HasFile(HashSet<string> names) => Files.Any(names.Contains);
        public bool HasFolder(string name) => Folders.Contains(name);
        public bool HasFolder(HashSet<string> names) => Folders.Any(names.Contains);
        public bool Any(HashSet<string> types) => Things.Any(f => types.Contains(Path.GetExtension(f)));
        public int Count(HashSet<string> names) => names.Count > 0 && names.First().StartsWith('.')
            ? Things.Count(f => names.Contains(Path.GetExtension(f))) : Folders.Count(names.Contains);

        // A dot in the name of an ordinary folder doesn't make it a type.
        private IEnumerable<string> Things => Files.Where(f => !_surveys.Contains(f)).Concat(Folders.Where(f => FileTypes.Packages.Contains(Path.GetExtension(f))));

        /// <summary>True if a folder with a name that code projects use has code in it.</summary>
        public bool HasCodeBelow() => HasCode(FileTypes.CodeFolders);
        public bool HasPossibleCodeBelow() => HasCode(Folders.Where(FileTypes.PossibleCodeFolders.Contains).Where(f => !HasPapers(f)).ToHashSet(StringComparer.OrdinalIgnoreCase));

        /// <summary>How many folders have one of these names, leaving out ones with documents that people write.</summary>
        public int PartsIn(HashSet<string> names) => Folders.Count(f => names.Contains(f) && !HasPapers(f));

        public bool HasPapers(string folder)
        {
            var files = Below(folder).ToList();
            return files.Count(f => FileTypes.Papers.Contains(f.Extension)) * 2 >= Math.Max(files.Count, 1);
        }

        public bool HasMoreThanDocumentsBelow() => Folders.SelectMany(Below).Any(f => !FileTypes.Documents.Contains(f.Extension));

        private bool HasCode(HashSet<string> folders) => Folders.Where(folders.Contains).SelectMany(Below)
            .Any(f => FileTypes.Code.Contains(f.Extension) || f.Extension.Equals(".class", StringComparison.OrdinalIgnoreCase));

        /// <summary>True if subfolders have parts of an app or game, but no program of their own that they could belong to.</summary>
        public bool HasAppPartsBelow() => Folders.Any(name =>
        {
            var below = Below(name).ToList();
            return below.Any(f => FileTypes.GameTypes.Contains(f.Extension) || FileTypes.AppTypes.Contains(f.Extension)) && !below.Any(f => IsProgram(f.Name));
        });

        // Files of a program for surveys start with this, while games use the same type for saved games.
        private static bool IsSurvey(string path)
        {
            try
            {
                if ((File.GetAttributes(path) & (FileAttributes)0x441400) != 0) return false; // stored online, or a link
                using var file = File.OpenRead(path);
                var start = new byte[4];
                return file.ReadAtLeast(start, 4, throwOnEndOfStream: false) == 4 && start.AsSpan(0, 3).SequenceEqual("$FL"u8);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        // Only looks at so many files, so that a huge folder can't take long.
        private IEnumerable<FileInfo> Below(string name) => new DirectoryInfo(Path.Combine(_path, name))
            .EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true }).Take(500);
    }

    internal static bool IsInstaller(string name) => InstallerName().IsMatch(name);

    internal static bool IsProgram(string name) => name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !IsInstaller(name);

    [GeneratedRegex(@"set-?up|install", RegexOptions.IgnoreCase)]
    private static partial Regex InstallerName();

    [GeneratedRegex(@"^((?:.*(?:frame|render|seq|sequence|anim|shot)s?[ _.-]*)?)(\d{3,9})\.\w+$", RegexOptions.IgnoreCase)]
    private static partial Regex Frame();

    // "Otter Quest (USA).zip"
    [GeneratedRegex(@"\((?:USA|Europe|Japan|World|En,)[^)]*\).*\.(?:zip|7z)$", RegexOptions.IgnoreCase)]
    private static partial Regex ConsoleGame();

    // "letter (2021_01_01 10_00_00 UTC).docx"
    [GeneratedRegex(@" \(\d{4}_\d\d_\d\d \d\d_\d\d_\d\d UTC\)(\.\w+)?$")]
    private static partial Regex FileHistory();

    [GeneratedRegex(@"^\d{1,2}[ _.-]+")]
    private static partial Regex Ordered();
}
