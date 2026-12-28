using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using FileOrganizer.Core;

namespace FileOrganizer.Analysis;

/// <summary>Identifies files and reads their text. Files are only ever opened for reading, and never run.</summary>
public static partial class FileReader
{
    private const long MaxDocumentBytes = 300L * 1024 * 1024;
    private static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(30);

    /// <summary>Files the app must leave alone completely, such as shortcuts and unfinished downloads.</summary>
    public static bool ShouldSkip(FileInfo file) =>
        (file.Attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0
        || ((int)file.Attributes & 0x440000) != 0 // online-only: reading it would start a download
        || file.Extension.ToLowerInvariant() is ".lnk" or ".url" or ".crdownload" or ".part" or ".partial" or ".tmp" or ".download";

    /// <param name="path">The file to read.</param>
    /// <param name="pictures">Reads text in pictures and scans, or null to skip that.</param>
    public static FileFacts Read(string path, IPictureReader? pictures = null)
    {
        var name = Path.GetFileName(path);
        try
        {
            // A damaged file can make a parser hang, so stop waiting after a while and report it.
            var work = Task.Run(() => ReadCore(path, name, pictures));
            return work.Wait(TimeLimit) ? work.Result : Failed(name, "took too long to read");
        }
        catch (AggregateException e)
        {
            return Failed(name, e.InnerException switch
            {
                UnauthorizedAccessException => "no permission to read it",
                IOException io when (io.HResult & 0xFFFF) is 32 or 33 => "it's in use by another program",
                _ => "damaged, locked with a password, or in an unexpected format",
            });
        }
    }

    private static FileFacts Failed(string name, string problem) => new(name, FileKind.Unknown) { Problem = problem };

    private static FileFacts ReadCore(string path, string name, IPictureReader? pictures)
    {
        var extension = Path.GetExtension(name).ToLowerInvariant();
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length == 0) return Failed(name, "it's empty");

        var header = new byte[12];
        var headerLength = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        stream.Position = 0;
        if (!HeaderMatches(extension, header.AsSpan(0, headerLength)))
            return Failed(name, $"its contents don't look like a {extension} file");

        FileFacts Document(Func<Stream, string> extract)
        {
            if (stream.Length > MaxDocumentBytes) return Failed(name, "too large to read");
            var text = extract(stream);
            string? problem = null;
            var scanned = false;
            if (IsTooShort(text) && extension == ".pdf" && pictures is not null)
            {
                stream.Position = 0;
                var words = pictures.ReadScannedPdf(stream);
                if (words is null) problem = "it looks like a scan that couldn't be read";
                text = words ?? text;
                scanned = true;
            }
            return new(name, FileKind.Document, text)
            {
                FromPicture = scanned,
                Problem = problem ?? (!IsTooShort(text) ? null : string.IsNullOrWhiteSpace(text) ? "no readable text, possibly a scan" : "too little text to tell"),
            };
        }

        if (Categories.CodeLanguages.TryGetValue(extension, out var language))
            return new(name, FileKind.Code, TextExtractor.FromPlainText(stream)) { Language = language };

        switch (extension)
        {
            case ".pdf": return Document(TextExtractor.FromPdf);
            case ".docx": return Document(TextExtractor.FromWord);
            case ".pptx": return Document(TextExtractor.FromPowerPoint);
            case ".xlsx": return Document(TextExtractor.FromExcel);
            case ".html" or ".htm": return Document(TextExtractor.FromHtml);
            case ".txt" or ".md" or ".csv" or ".log" or ".rtf": return Document(TextExtractor.FromPlainText);
            case ".msi" or ".msix" or ".appx": return new(name, FileKind.Installer);
            case ".exe": return new(name, IsInstaller(stream, path, name) ? FileKind.Installer : FileKind.Program);
            case ".zip": return Archive(stream, name);
            case ".rar" or ".7z" or ".tar" or ".gz": return new(name, FileKind.Archive);
            case ".mp4" or ".mov" or ".mkv" or ".avi" or ".webm": return new(name, FileKind.Video);
            case ".mp3" or ".flac" or ".wav" or ".m4a" or ".ogg": return new(name, FileKind.Audio);
            case ".jpg" or ".jpeg" or ".png" or ".heic" or ".webp" or ".gif": 
                if (stream.Length > MaxDocumentBytes) return Failed(name, "too large to read");
                if (pictures is null) return new(name, ImageKind(name));
                var seen = pictures.ReadPicture(stream);
                return new(name, ImageKind(name), seen?.Text ?? "") { FromPicture = true, Guess = PictureClues.Check(seen?.Guess, seen?.Look, seen?.Text ?? ""), Look = seen?.Look, Layout = seen?.Layout, Problem = seen is null ? "the picture couldn't be read" : null };
            case ".glb" or ".gltf" or ".stl" or ".obj" or ".fbx" or ".3mf": return new(name, FileKind.Model3D);
            case ".ttf" or ".otf" or ".woff" or ".woff2": return new(name, FileKind.Font);
            default: return new(name, FileKind.Unknown) { Problem = "unknown file type" };
        }
    }

    private static bool IsTooShort(string text) => text.Count(char.IsLetterOrDigit) < 20;

    private static FileKind ImageKind(string name) =>
        ScreenshotName().IsMatch(name) ? FileKind.Screenshot
        : CameraName().IsMatch(name) ? FileKind.Photo
        : FileKind.Image;

    private static bool IsInstaller(Stream stream, string path, string name)
    {
        if (InstallerName().IsMatch(name)) return true;
        var info = FileVersionInfo.GetVersionInfo(path); // reads the file's details without running it
        if (InstallerName().IsMatch($"{info.FileDescription} {info.OriginalFilename} {info.InternalName}")) return true;

        // Common installer makers leave their name near the start of the file.
        var start = new byte[1024 * 1024];
        var bytes = start.AsSpan(0, stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false));
        return bytes.IndexOf("Nullsoft"u8) >= 0 || bytes.IndexOf("Inno Setup"u8) >= 0 || bytes.IndexOf("WixBundle"u8) >= 0;
    }

    // Only the list of names is read. Nothing is extracted.
    private static FileFacts Archive(Stream stream, string name)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var names = zip.Entries.Take(2000).Select(e => e.FullName).Where(n => !n.EndsWith('/')).ToList();
        var languages = names
            .Select(n => Categories.CodeLanguages.GetValueOrDefault(Path.GetExtension(n)))
            .OfType<string>().GroupBy(l => l).OrderByDescending(g => g.Count()).ToList();
        if (languages.Count > 0 && languages.Sum(g => g.Count()) * 4 >= names.Count)
            return new(name, FileKind.Code) { Language = languages[0].Key };
        if (names.Count is > 0 and <= 20 && names.Any(n => n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && InstallerName().IsMatch(Path.GetFileName(n))))
            return new(name, FileKind.Installer);
        return new(name, FileKind.Archive, new StringBuilder().AppendJoin('\n', names).ToString());
    }

    private static bool HeaderMatches(string extension, ReadOnlySpan<byte> h) => extension switch
    {
        ".pdf" => h.IndexOf("%PDF"u8) >= 0,
        ".docx" or ".pptx" or ".xlsx" or ".zip" => h.StartsWith("PK"u8),
        ".exe" => h.StartsWith("MZ"u8),
        ".msi" => h.StartsWith((ReadOnlySpan<byte>)[0xD0, 0xCF, 0x11, 0xE0]),
        ".png" => h.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]),
        ".jpg" or ".jpeg" => h.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]),
        ".mp4" => h.Length >= 8 && h[4..8].SequenceEqual("ftyp"u8),
        ".glb" => h.StartsWith("glTF"u8),
        _ => true,
    };

    [GeneratedRegex(@"set-?up|install", RegexOptions.IgnoreCase)]
    private static partial Regex InstallerName();

    [GeneratedRegex(@"screen ?shot|screen ?capture|snip", RegexOptions.IgnoreCase)]
    private static partial Regex ScreenshotName();

    [GeneratedRegex(@"^(IMG|DSC|DSCN|DSCF|PXL|P)[_-]?\d{4,}", RegexOptions.IgnoreCase)]
    private static partial Regex CameraName();
}
