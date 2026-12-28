using System.Text;
using System.Text.RegularExpressions;

namespace FileOrganizer.Platform;

/// <summary>
/// Finds files that stop working when they are separated, such as a web page and its pictures, a film and its
/// subtitles, or a script and the files it opens.
/// </summary>
internal static partial class LinkedFiles
{
    private const int MaxRead = 64 * 1024;
    private const int MaxFilesRead = 60;

    private static HashSet<string> Set(params string[] types) => new(types, StringComparer.OrdinalIgnoreCase);

    // Types that name other files they need
    private static readonly HashSet<string> Naming = Set(".html", ".htm", ".css", ".js", ".mjs", ".jsx", ".ts", ".tsx", ".vue", ".py", ".ipynb", ".java", ".kt", ".cs",
        ".c", ".h", ".cpp", ".cc", ".hpp", ".tex", ".obj", ".mtl", ".gltf", ".cue", ".m3u", ".m3u8", ".bat", ".cmd", ".ps1", ".sh", ".r", ".m", ".rb", ".php", ".lua", ".ino", ".vmx");

    // Types that refer to other files by the name of a class
    private static readonly HashSet<string> Classes = Set(".java", ".kt", ".cs");

    private static readonly HashSet<string> Subtitles = Set(".srt", ".sub", ".ass", ".ssa", ".vtt", ".idx");
    private static readonly HashSet<string> Discs = Set(".cue", ".bin", ".img", ".ccd", ".mds", ".mdf", ".iso");
    private static readonly HashSet<string> MapParts = Set(".shp", ".shx", ".dbf", ".prj", ".cpg", ".sbn", ".sbx");
    private static readonly HashSet<string> RawPhotos = Set(".raw", ".cr2", ".cr3", ".nef", ".arw", ".dng", ".rw2", ".orf");
    private static readonly HashSet<string> ProgramParts = Set(".dat", ".ini", ".config", ".cfg", ".pak", ".bin", ".dll", ".json", ".xml", ".jar", ".db", ".manifest", ".pdb");

    // What can be left out when naming a file, by the type of the file that names it
    private static readonly Dictionary<string, string[]> LeftOut = new(StringComparer.OrdinalIgnoreCase)
    {
        [".tex"] = [".tex", ".bib", ".png", ".jpg", ".pdf", ".eps", ".sty", ".cls"],
        [".js"] = [".js", ".mjs", ".jsx", ".json"], [".jsx"] = [".jsx", ".js", ".json"], [".mjs"] = [".mjs", ".js"],
        [".ts"] = [".ts", ".tsx", ".js", ".json"], [".tsx"] = [".tsx", ".ts", ".js", ".json"], [".vue"] = [".js", ".ts", ".vue"],
        [".rb"] = [".rb"], [".lua"] = [".lua"],
    };

    public static IReadOnlyList<IReadOnlySet<string>> Find(FolderCheck.Listing listing)
    {
        var groups = new Groups();
        ByName(listing, groups);
        foreach (var file in listing.Readable.Where(f => Naming.Contains(Path.GetExtension(f))).Order(StringComparer.OrdinalIgnoreCase).Take(MaxFilesRead))
            foreach (var used in Mentioned(listing, file)) groups.Join(file, used);
        return groups.All();
    }

    private static void ByName(FolderCheck.Listing listing, Groups groups)
    {
        foreach (var folder in listing.Folders)
        {
            // Browsers in some languages end the name in another way, but always with the name of the page first.
            foreach (var type in new[] { ".html", ".htm" })
                foreach (var end in new[] { "_files", ".files", "-files", "_file", "_archivos", "-Dateien", "_fichiers" })
                    if (folder.EndsWith(end, StringComparison.OrdinalIgnoreCase) && listing.HasFile(folder[..^end.Length] + type)) groups.Join(folder, folder[..^end.Length] + type);
            if (!folder.EndsWith("_data", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var type in new[] { ".exe", ".aup" })
                if (listing.HasFile(folder[..^5] + type)) groups.Join(folder, folder[..^5] + type);
        }

        foreach (var same in listing.Files.GroupBy(Stem, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            List<string> Of(HashSet<string> types) => same.Where(f => types.Contains(Path.GetExtension(f))).ToList();
            void Pair(HashSet<string> some, HashSet<string> others)
            {
                List<string> a = Of(some), b = Of(others);
                if (a.Count > 0 && b.Count > 0) groups.Join([.. a, .. b]);
            }
            Pair(Subtitles, FileTypes.Videos);
            Pair(Set(".lrc"), FileTypes.Sounds);
            Pair(Set(".xmp"), RawPhotos);
            Pair(Set(".mtl"), Set(".obj"));
            Pair(Set(".exe"), ProgramParts);
            Pair(Set(".shp"), MapParts);
            if (Of(Discs) is { Count: > 1 } disc) groups.Join([.. disc]);
        }

        foreach (var parts in listing.Files.Select(f => (File: f, Match: ArchivePart().Match(f))).Where(p => p.Match.Success)
                     .GroupBy(p => p.Match.Groups[1].Value, p => p.File, StringComparer.OrdinalIgnoreCase))
            groups.Join([.. parts, .. new[] { ".rar", ".zip", ".7z" }.Select(t => parts.Key + t).Where(listing.HasFile)]);

        // Loose program files, and the files of a project that isn't in its own folder
        var libraries = listing.Files.Where(f => Path.GetExtension(f).Equals(".dll", StringComparison.OrdinalIgnoreCase)).ToList();
        var programs = listing.Files.Where(f => Path.GetExtension(f).Equals(".exe", StringComparison.OrdinalIgnoreCase) && !FolderCheck.IsInstaller(f)).ToList();
        if (libraries.Count > 0 && programs.Count > 0) groups.Join([.. libraries, .. programs]);
        var project = listing.Files.Where(f => FileTypes.ProjectFiles.Contains(f) || FileTypes.ProjectTypes.Contains(Path.GetExtension(f))).ToList();
        if (project.Count > 0) groups.Join([.. project, .. listing.Files.Where(f => FileTypes.Code.Contains(Path.GetExtension(f)))]);
    }

    // The name without its type, and without a language such as in "Film.en.srt"
    private static string Stem(string name)
    {
        var stem = Path.GetFileNameWithoutExtension(name);
        return Subtitles.Contains(Path.GetExtension(name)) && Language().Match(stem) is { Success: true } language ? stem[..language.Index]
            : name.EndsWith(".exe.config", StringComparison.OrdinalIgnoreCase) ? stem[..^4] : stem;
    }

    private static IEnumerable<string> Mentioned(FolderCheck.Listing listing, string file)
    {
        string text;
        try
        {
            using var stream = new FileStream(Path.Combine(listing.FullPath, file), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var start = new byte[MaxRead];
            text = Encoding.UTF8.GetString(start, 0, stream.ReadAtLeast(start, MaxRead, throwOnEndOfStream: false));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        var type = Path.GetExtension(file);
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in Names(text).Distinct())
            if (Resolve(listing, type, name) is { } used && !used.Equals(file, StringComparison.OrdinalIgnoreCase) && found.Add(used)) yield return used;

        if (type.Equals(".py", StringComparison.OrdinalIgnoreCase) || type.Equals(".ipynb", StringComparison.OrdinalIgnoreCase))
            foreach (Match import in PythonImport().Matches(text))
                foreach (var part in (import.Groups[1].Value + "," + import.Groups[2].Value).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    var module = part.TrimStart('.').Split('.', ' ')[0];
                    if (listing.HasFile(module + ".py") && found.Add(module + ".py")) yield return module + ".py";
                    else if (module.Length > 0 && listing.HasFolder(module) && File.Exists(Path.Combine(listing.FullPath, module, "__init__.py")) && found.Add(module)) yield return module;
                }

        if (!Classes.Contains(type)) yield break;
        var words = Word().Matches(text).Select(m => m.Value).ToHashSet(StringComparer.Ordinal);
        foreach (var other in listing.Files.Where(f => Path.GetExtension(f).Equals(type, StringComparison.OrdinalIgnoreCase)))
            if (!other.Equals(file, StringComparison.OrdinalIgnoreCase) && Path.GetFileNameWithoutExtension(other) is { Length: >= 3 } name && char.IsUpper(name[0]) && words.Contains(name)) yield return other;
    }

    /// <summary>Everything in a text that could be the name of a file.</summary>
    private static IEnumerable<string> Names(string text)
    {
        foreach (Match quoted in Quoted().Matches(text)) yield return quoted.Groups[1].Success ? quoted.Groups[1].Value : quoted.Groups[2].Value;
        foreach (var line in text.Split('\n'))
        {
            // Playlists and 3D files put names with spaces on a line without quotes.
            var whole = line.Trim();
            if (whole.Length is > 3 and < 260)
            {
                yield return whole;
                if (whole.IndexOf(' ') is > 0 and var space) yield return whole[(space + 1)..].Trim();
            }
        }
        foreach (var word in text.Split(Separators, StringSplitOptions.RemoveEmptyEntries)) yield return word;
    }

    private static readonly char[] Separators = [' ', '\t', '\r', '\n', '"', '\'', '`', '(', ')', '{', '}', '[', ']', '<', '>', ',', ';', '=', '|'];

    /// <summary>The file or folder next to it that a name leads to, or null.</summary>
    private static string? Resolve(FolderCheck.Listing listing, string type, string name)
    {
        if (name.Length is < 3 or > 250 || name.Contains("://") || name.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return null;
        if (name.Contains('%')) name = Uri.UnescapeDataString(name);
        name = name.Split('?', '#')[0].Replace('\\', '/').Trim();
        while (name.StartsWith("./", StringComparison.Ordinal)) name = name[2..];
        name = name.TrimStart('/');
        if (name.Length < 3 || name.Contains("..") || name.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || name.AsSpan().ContainsAny(":*<>\"|")) return null;

        var endings = LeftOut.GetValueOrDefault(type, []);
        var slash = name.IndexOf('/');
        if (slash < 0)
            return name.Contains('.') && listing.Files.TryGetValue(name, out var exact) ? exact
                : endings.Select(e => name + e).FirstOrDefault(listing.HasFile);
        if (slash == name.Length - 1 || !listing.Folders.TryGetValue(name[..slash], out var folder)) return null;
        var target = Path.Combine(listing.FullPath, name.Replace('/', Path.DirectorySeparatorChar));
        return Path.Exists(target) || endings.Any(e => File.Exists(target + e)) ? folder : null;
    }

    /// <summary>Puts names that are linked, directly or through others, into one set.</summary>
    private sealed class Groups
    {
        private readonly Dictionary<string, HashSet<string>> _sets = new(StringComparer.OrdinalIgnoreCase);

        public void Join(params string[] names)
        {
            if (names.Length < 2) return;
            var all = new HashSet<string>(names.SelectMany(n => _sets.TryGetValue(n, out var set) ? (IEnumerable<string>)set : [n]), StringComparer.OrdinalIgnoreCase);
            foreach (var name in all) _sets[name] = all;
        }

        public IReadOnlyList<IReadOnlySet<string>> All() => _sets.Values.Distinct<HashSet<string>>(ReferenceEqualityComparer.Instance).ToList();
    }

    [GeneratedRegex(@"""([^""\r\n]{3,250})""|'([^'\r\n]{3,250})'")]
    private static partial Regex Quoted();

    [GeneratedRegex(@"^\s*(?:""\s*)?(?:from\s+([\w.]+)\s+import\b|import\s+([\w.]+(?:\s+as\s+\w+)?(?:\s*,\s*[\w.]+(?:\s+as\s+\w+)?)*))", RegexOptions.Multiline)]
    private static partial Regex PythonImport();

    [GeneratedRegex(@"\b[A-Z]\w{2,}\b")]
    private static partial Regex Word();

    [GeneratedRegex(@"[._ -][a-z]{2,3}(?:-[a-z]{2})?$", RegexOptions.IgnoreCase)]
    private static partial Regex Language();

    [GeneratedRegex(@"^(.+?)(?:\.part\d+\.rar|\.(?:7z|zip|rar)\.\d{3}|\.[rz]\d{2}|\.\d{3})$", RegexOptions.IgnoreCase)]
    private static partial Regex ArchivePart();
}
