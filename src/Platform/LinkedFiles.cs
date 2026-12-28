using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace FileOrganizer.Platform;

/// <summary>
/// Finds files that stop working when they are separated, such as a web page and its pictures, a film and its
/// subtitles, or a script and the files it opens.
/// </summary>
internal static partial class LinkedFiles
{
    private const int MaxRead = 512 * 1024;
    private const int MaxReadInAll = 8 * 1024 * 1024;
    private const int MaxFilesRead = 300;
    private const int MaxFoldersRead = 40;

    private static HashSet<string> Set(params string[] types) => new(types, StringComparer.OrdinalIgnoreCase);

    // Types that name other files they need
    private static readonly HashSet<string> Naming = Set(".html", ".htm", ".css", ".js", ".mjs", ".jsx", ".ts", ".tsx", ".vue", ".py", ".ipynb", ".java", ".kt", ".cs",
        ".c", ".h", ".cpp", ".cc", ".hpp", ".tex", ".obj", ".mtl", ".gltf", ".cue", ".m3u", ".m3u8", ".bat", ".cmd", ".ps1", ".sh", ".r", ".m", ".rb", ".php", ".lua", ".ino", ".vmx",
        ".md", ".adoc", ".rst", ".pls", ".xspf", ".wpl", ".rmd", ".qmd", ".do", ".ahk", ".lyx", ".scad", ".pl", ".ps1", ".vbs");

    // The same, but these are often large tables or settings, so it is fine if only the start is read
    private static readonly HashSet<string> NamingData = Set(".csv", ".tsv", ".json", ".xml", ".ini", ".dae", ".tmx", ".tmj", ".sfz", ".sla", ".pto", ".eaf", ".twb", ".osu", ".sm", ".ssc", ".chart", ".toc", ".atlas");

    // The same, but these often use full paths, or only name a file in passing. So they only count as a weak sign.
    private static readonly HashSet<string> NamingWeakly = Set(".svg", ".kml", ".ai", ".txt", ".html", ".htm", ".m3u", ".m3u8", ".json", ".xml", ".md");
    private static readonly HashSet<string> Office = Set(".xlsx", ".xlsm", ".docx", ".docm", ".pptx", ".pptm");

    // Code often puts a path together from parts, so the name of a folder by itself is enough
    private static readonly HashSet<string> Commands = Set(".bat", ".cmd", ".sh");
    private static readonly HashSet<string> NotFolders = Set(".css", ".scss", ".less", ".sql");

    // Types that refer to other files by the name of a class
    private static readonly HashSet<string> Classes = Set(".java", ".kt", ".cs");

    private static readonly HashSet<string> Subtitles = Set(".srt", ".sub", ".ass", ".ssa", ".vtt", ".idx");
    private static readonly HashSet<string> Discs = Set(".cue", ".bin", ".img", ".ccd", ".mds", ".mdf", ".iso");
    private static readonly HashSet<string> MapParts = Set(".shp", ".shx", ".dbf", ".prj", ".cpg", ".sbn", ".sbx");
    private static readonly HashSet<string> RawPhotos = Set(".raw", ".cr2", ".cr3", ".nef", ".arw", ".dng", ".rw2", ".orf", ".raf", ".pef", ".srw", ".3fr", ".iiq", ".x3f");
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
        var left = MaxReadInAll;
        var naming = listing.Readable.Where(f => Naming.Contains(Path.GetExtension(f))).Order(StringComparer.OrdinalIgnoreCase).ToList();
        var data = listing.Readable.Where(f => NamingData.Contains(Path.GetExtension(f))).Order(StringComparer.OrdinalIgnoreCase).Take(MaxFilesRead);
        var cut = naming.Count > MaxFilesRead;
        foreach (var file in naming.Take(MaxFilesRead).Concat(data))
        {
            var text = Text(Path.Combine(listing.FullPath, file), ref left, out var whole);
            cut |= !whole && Naming.Contains(Path.GetExtension(file));
            if (Path.GetExtension(file).StartsWith(".htm", StringComparison.OrdinalIgnoreCase) && (!whole || UsesMore().IsMatch(text))) listing.PagesUseMore = true;
            foreach (var used in Mentioned(listing, file, text)) groups.Join(file, used);
        }
        listing.Unchecked = cut && (listing.Folders.Count > 0 || listing.Pictures > 0);
        Beside(listing, groups, ref left);
        return groups.All();
    }

    /// <summary>Weaker signs that files need each other. They only keep files in the folder they are in.</summary>
    public static IReadOnlyList<IReadOnlySet<string>> FindWeak(FolderCheck.Listing listing)
    {
        var groups = new Groups();
        // A type the app doesn't know, with the same name as a file it does know, such as "song.cdg" and "song.mp3"
        static bool IsKnown(string file) => Path.GetExtension(file) is var type && (FileTypes.Documents.Contains(type) || FileTypes.Code.Contains(type) || FileTypes.Companions.Contains(type) || type is ".exe" or ".msi" or "");
        var byStem = listing.Files.Where(IsKnown).ToLookup(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase);
        foreach (var file in listing.Files.Where(f => !IsKnown(f)))
        {
            var stem = Path.GetFileNameWithoutExtension(file);
            if (listing.Files.TryGetValue(stem, out var whole)) groups.Join(file, whole);
            groups.Join([file, .. byStem[stem]]);
        }
        foreach (var data in listing.Files.Where(f => f.EndsWith("_be.accdb", StringComparison.OrdinalIgnoreCase) || f.EndsWith("_be.mdb", StringComparison.OrdinalIgnoreCase)))
            if (listing.Files.TryGetValue(Path.GetFileNameWithoutExtension(data)[..^3] + Path.GetExtension(data), out var front)) groups.Join(front, data);

        // A script that opens every file of a type, or builds their names
        var left = MaxReadInAll / 4;
        foreach (var script in listing.Readable.Where(f => FileTypes.Code.Contains(Path.GetExtension(f)) && !NotFolders.Contains(Path.GetExtension(f))).Take(40))
        {
            var types = OfType().Matches(Text(Path.Combine(listing.FullPath, script), ref left, out _)).Select(m => "." + m.Groups[1].Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
            groups.Join([script, .. listing.Files.Where(f => types.Contains(Path.GetExtension(f)))]);
        }

        // "Summer Media" next to "Summer.ftm" belongs to it. A table only owns a folder with exactly its name.
        foreach (var file in listing.Files.Where(f => !IsKnown(f) || f.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)))
        {
            var stem = Path.GetFileNameWithoutExtension(file);
            foreach (var folder in listing.Folders.Where(d => d.StartsWith(stem, StringComparison.OrdinalIgnoreCase)))
                if (folder.Length == stem.Length || (!IsKnown(file) && stem.Length >= 3 && !char.IsLetterOrDigit(folder[stem.Length]))) groups.Join(file, folder);
        }

        left = MaxReadInAll / 4;
        foreach (var file in listing.Readable.Where(f => !IsKnown(f) || NamingWeakly.Contains(Path.GetExtension(f))).Order(StringComparer.OrdinalIgnoreCase).Take(MaxFilesRead))
        {
            var text = WebUtility.HtmlDecode(Text(Path.Combine(listing.FullPath, file), ref left, out _));
            foreach (var name in Names(text).Concat(text.Split(Marks)).Where(n => n.Contains('.')).Distinct())
                if (EndOf(listing, name) is { } used) groups.Join(file, used);
            if (file.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) foreach (var used in Notes(listing, text)) groups.Join(file, used);
        }
        foreach (var file in listing.Readable.Where(f => Office.Contains(Path.GetExtension(f))).Order(StringComparer.OrdinalIgnoreCase).Take(MaxFilesRead))
            foreach (var used in OfficeLinks(Path.Combine(listing.FullPath, file)).Select(n => EndOf(listing, n)).OfType<string>()) groups.Join(file, used);
        return groups.All();
    }

    private static readonly char[] Marks = ['>', '<', ':', '[', ']', '(', ')', '"', '\n', '\r', '\0'];

    /// <summary>
    /// The file or folder in this one that a longer path ends with, or null. "C:\Films\clips\boat.mp4" leads to "clips"
    /// if that is here and has the file, and otherwise to "boat.mp4".
    /// </summary>
    private static string? EndOf(FolderCheck.Listing listing, string name)
    {
        if (name.Length is < 4 or > 300 || name.Contains("..")) return null;
        if (name.Contains('%')) name = Uri.UnescapeDataString(name);
        var parts = name.Replace('\\', '/').Trim('"', '\'', ' ', '&', '\0', '\r').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Any(p => p.AsSpan().ContainsAny("*?<>|\0"))) return null;
        for (var i = 0; i < parts.Length - 1; i++)
            if (listing.Folders.TryGetValue(parts[i], out var folder) && Path.Exists(Path.Combine([listing.FullPath, .. parts[i..]]))) return folder;
        return parts[^1].Contains('.') && listing.Files.TryGetValue(parts[^1], out var file) ? file : null;
    }

    /// <summary>Notes that a note links to by a name without a type, and folders with pictures that it shows.</summary>
    private static IEnumerable<string> Notes(FolderCheck.Listing listing, string text)
    {
        foreach (var to in NoteLink().Matches(text).Select(m => m.Groups[2].Value.Trim()).Where(n => n.Length >= 3 && n.IndexOfAny(Path.GetInvalidFileNameChars()) < 0).Distinct())
        {
            // Some apps link by a number that the name starts with.
            if (listing.Files.FirstOrDefault(f => f.EndsWith(".md", StringComparison.OrdinalIgnoreCase) && f.StartsWith(to, StringComparison.OrdinalIgnoreCase)) is { } note) yield return note;
            else if (listing.Folders.Take(MaxFoldersRead).FirstOrDefault(d => File.Exists(Path.Combine(listing.FullPath, d, to)) || File.Exists(Path.Combine(listing.FullPath, d, to + ".md"))) is { } folder) yield return folder;
        }
    }

    /// <summary>Files that an Office file links to, such as other workbooks or a video.</summary>
    private static List<string> OfficeLinks(string path)
    {
        var links = new List<string>();
        try
        {
            using var zip = ZipFile.OpenRead(path);
            foreach (var part in zip.Entries.Where(e => e.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase) && e.Length < MaxRead).Take(100))
            {
                using var reader = new StreamReader(part.Open());
                foreach (Match link in Relationship().Matches(reader.ReadToEnd()))
                    if (link.Value.Contains("\"External\"") && LinkTarget().Match(link.Value) is { Success: true } target && !target.Groups[1].Value.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                        links.Add(WebUtility.HtmlDecode(target.Groups[1].Value));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException) { }
        return links;
    }

    // Finds subfolders whose files use a folder next to them, such as "../images/map.png".
    private static void Beside(FolderCheck.Listing listing, Groups groups, ref int left)
    {
        if (listing.Folders.Count < 2) return;
        foreach (var folder in listing.Folders.Order(StringComparer.OrdinalIgnoreCase).Take(MaxFoldersRead))
        {
            List<string> files;
            try
            {
                files = new DirectoryInfo(Path.Combine(listing.FullPath, folder)).EnumerateFiles()
                    .Where(f => Naming.Contains(f.Extension) && ((int)f.Attributes & 0x441400) == 0).Take(10).Select(f => f.FullName).ToList();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            foreach (var file in files)
                foreach (Match up in Upwards().Matches(Text(file, ref left, out _)))
                    if (listing.Folders.TryGetValue(Uri.UnescapeDataString(up.Groups[1].Value), out var used) && used != folder) groups.Join(folder, used);
        }
    }

    private static string Text(string path, ref int left, out bool whole)
    {
        whole = false;
        if (left <= 0) return "";
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var start = new byte[(int)Math.Min(Math.Min(MaxRead, left), stream.Length)];
            var read = stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
            left -= read;
            whole = read == stream.Length;
            var text = Encoding.UTF8.GetString(start, 0, read);
            // Older programs don't write UTF-8. The very end may be half a letter that was cut off.
            var strange = text.IndexOf('\uFFFD');
            return strange >= 0 && strange < text.Length - 3 ? text + "\n" + Encoding.Latin1.GetString(start, 0, read) : text;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    private static void ByName(FolderCheck.Listing listing, Groups groups)
    {
        foreach (var folder in listing.Folders)
        {
            // Browsers in some languages end the name in another way, but always with the name of the page first.
            foreach (var type in new[] { ".html", ".htm", ".md" })
                foreach (var end in new[] { "", ".resources", "_resources", ".assets", "_assets", "_images", "_files", ".files", "-files", "_file", "_archivos", "-Dateien", "_fichiers" })
                    if (folder.EndsWith(end, StringComparison.OrdinalIgnoreCase) && listing.HasFile(folder[..^end.Length] + type)) groups.Join(folder, folder[..^end.Length] + type);
            if (listing.HasFile(Path.ChangeExtension(folder, ".enl")) && folder.EndsWith(".Data", StringComparison.OrdinalIgnoreCase)) groups.Join(folder, Path.ChangeExtension(folder, ".enl"));
            if (Extras().IsMatch(folder) && listing.Files.Where(f => FileTypes.Videos.Contains(Path.GetExtension(f))).ToArray() is { Length: > 0 } films && HasSubtitles(listing, folder)) groups.Join([folder, .. films]);
            if (folder.EndsWith(".sdr", StringComparison.OrdinalIgnoreCase)) // where an e-reader keeps the page you are on
                foreach (var book in listing.Files.Where(f => Path.GetFileNameWithoutExtension(f).Equals(folder[..^4], StringComparison.OrdinalIgnoreCase)).ToList()) groups.Join(folder, book);
            if (!folder.EndsWith("_data", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var type in new[] { ".exe", ".aup" })
                if (listing.HasFile(folder[..^5] + type)) groups.Join(folder, folder[..^5] + type);
        }

        foreach (var edits in listing.Files.Where(f => f.EndsWith(".xmp", StringComparison.OrdinalIgnoreCase) && listing.HasFile(f[..^4]))) groups.Join(edits, edits[..^4]);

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

    private static bool HasSubtitles(FolderCheck.Listing listing, string folder)
    {
        try
        {
            return new DirectoryInfo(Path.Combine(listing.FullPath, folder)).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true })
                .Take(200).Any(f => Subtitles.Contains(f.Extension) || f.Extension.Equals(".mka", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // The name without its type, and without a language such as in "Film.en.srt"
    private static string Stem(string name)
    {
        var stem = Path.GetFileNameWithoutExtension(name);
        return Subtitles.Contains(Path.GetExtension(name)) && Language().Match(stem) is { Success: true } language ? stem[..language.Index]
            : name.EndsWith(".exe.config", StringComparison.OrdinalIgnoreCase) ? stem[..^4] : stem;
    }

    private static IEnumerable<string> Mentioned(FolderCheck.Listing listing, string file, string text)
    {
        var type = Path.GetExtension(file);
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in Names(text).Distinct())
            if (Resolve(listing, type, name) is { } used && !used.Equals(file, StringComparison.OrdinalIgnoreCase) && found.Add(used)) yield return used;

        if (FileTypes.Code.Contains(type) && !NotFolders.Contains(type) && listing.Folders.Count > 0)
        {
            var parts = Quoted().Matches(text).Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).Select(n => n.Split('/', '\\')[0]);
            if (Commands.Contains(type)) parts = parts.Concat(text.Split(Separators, StringSplitOptions.RemoveEmptyEntries));
            foreach (var part in parts)
                if (part.Length >= 3 && listing.Folders.TryGetValue(part, out var folder) && found.Add(folder)) yield return folder;
        }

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
        foreach (Match link in NoteLink().Matches(text)) yield return link.Groups[1].Success ? link.Groups[1].Value : link.Groups[2].Value;
        foreach (Match quoted in Quoted().Matches(text)) yield return quoted.Groups[1].Success ? quoted.Groups[1].Value : quoted.Groups[2].Value;
        foreach (var line in text.Split('\n'))
        {
            // Playlists and 3D files put names with spaces on a line without quotes.
            var whole = line.Trim();
            if (whole.Length is > 3 and < 260)
            {
                yield return whole;
                if (whole.IndexOf(' ') is > 0 and var space) yield return whole[(space + 1)..].Trim();
                if (whole.IndexOf('=') is > 0 and var equals) yield return whole[(equals + 1)..].Trim();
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

    [GeneratedRegex(@"\.\.[/\\]+([^/\\""'\r\n<>:*?|]{2,100})[/\\]")]
    private static partial Regex Upwards();

    // Links in notes, such as "](photos/back wheel.jpg)" and "[[Pasted image.png]]"
    [GeneratedRegex(@"\]\(\s*<?([^)<>\r\n]{3,250}?)>?\s*\)|\[\[([^\]|#\r\n]{3,250})")]
    private static partial Regex NoteLink();

    [GeneratedRegex(@"<Relationship\s[^>]*>")]
    private static partial Regex Relationship();

    [GeneratedRegex(@"\sTarget=""([^""]+)""")]
    private static partial Regex LinkTarget();

    // An ending by itself, as in "*.csv", "photo{i}.png", or ".csv"
    [GeneratedRegex(@"(?:\*|\}|%\d*\w|[""'])\.(\w{2,5})[""')\s]")]
    private static partial Regex OfType();

    [GeneratedRegex(@"<script|<canvas|<link|<img|<video|<audio|url\(", RegexOptions.IgnoreCase)]
    private static partial Regex UsesMore();

    [GeneratedRegex(@"\b(?:subs?|subtitles?|sounds?|audio|dubs?)$", RegexOptions.IgnoreCase)]
    private static partial Regex Extras();

    [GeneratedRegex(@"\b[A-Z]\w{2,}\b")]
    private static partial Regex Word();

    [GeneratedRegex(@"[._ -][a-z]{2,3}(?:-[a-z]{2})?(?:[._ -](?:forced|sdh|cc|full|signs))?$|[._ -](?:forced|sdh|cc|full|signs|english|spanish|french|german|italian|portuguese|russian|polish|dutch|swedish|norwegian|danish|finnish|turkish|greek|arabic|hebrew|hindi|chinese|japanese|korean|thai|vietnamese|indonesian|czech|hungarian|romanian|ukrainian|bulgarian|croatian|serbian)$", RegexOptions.IgnoreCase)]
    private static partial Regex Language();

    [GeneratedRegex(@"^(.+?)(?:\.part\d+\.rar|\.(?:7z|zip|rar)\.\d{3}|\.[rz]\d{2}|\.\d{3})$", RegexOptions.IgnoreCase)]
    private static partial Regex ArchivePart();
}
