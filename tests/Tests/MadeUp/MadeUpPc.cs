using System.Diagnostics;
using FileOrganizer.Platform;

namespace FileOrganizer.Tests.MadeUp;

/// <param name="Path">Below the folder being organized, such as "Stuff\Old\Game".</param>
/// <param name="Kind">What it holds, and how carefully it must be treated.</param>
internal sealed record MadeFolder(string Path, FolderKind Kind);

/// <summary>
/// A messy folder that belongs to nobody. The same number always gives the same files, so a failure can be repeated.
/// It records the right answer for each folder it makes.
/// </summary>
internal sealed class MadeUpPc : IDisposable
{
    /// <summary>Every kind of folder turns up at least once in this many numbers in a row.</summary>
    public static int NumbersForEveryKind => (FolderKind.All.Count + Dealt - 1) / Dealt;

    private const int Dealt = 9;
    private const int VeryDeep = 25;

    // Folders that only hold other folders. Some have names that the sorter also uses.
    private static readonly string[] Holders =
        ["Old stuff", "Backup", "From old laptop", "Documents", "School", "Work", "Family", "2019", "Archive", "Sort later", "Projects", "Games", "Music", "Pictures", "New folder", "Copy of Desktop"];

    private readonly string _base;
    private readonly List<MadeFolder> _folders = [];
    private readonly List<IReadOnlyList<string>> _together = [];

    /// <summary>The folder to organize.</summary>
    public string Root { get; }

    /// <summary>For the app's own data, outside the folder being organized.</summary>
    public string DataFolder => Path.Combine(_base, "data");

    /// <summary>A folder elsewhere, which some made-up PCs have a link to.</summary>
    public string Elsewhere { get; }

    public int Number { get; }
    public IReadOnlyList<MadeFolder> Folders => _folders;

    /// <summary>Loose files and folders that only work side by side.</summary>
    public IReadOnlyList<IReadOnlyList<string>> Together => _together;

    public MadeUpPc(int number)
    {
        Number = number;
        _base = Directory.CreateTempSubdirectory("made-up-pc-").FullName;
        Root = Directory.CreateDirectory(Path.Combine(_base, "Messy")).FullName;
        Elsewhere = Directory.CreateDirectory(Path.Combine(_base, "Elsewhere")).FullName;

        var random = new Random(number);
        var root = new FolderWriter(Root, random);
        AddLooseFiles(root);

        // Deal the kinds out in turn, so none is left to luck, and add a few at random.
        var kinds = Enumerable.Range(0, Dealt).Select(i => FolderKind.All[(number * Dealt + i) % FolderKind.All.Count]).ToList();
        root.Several(2, 5, _ => kinds.Add(root.Pick(FolderKind.All)));
        foreach (var kind in kinds) Add(kind, Holder(root, random.Next(0, 6)));

        if (number % 3 == 0) Add(root.Pick(FolderKind.All), Holder(root, VeryDeep));
        if (number % 4 == 0) AddHidden(root);
        if (number % 5 == 0) AddLink(root);
    }

    /// <summary>The strictest answer for a file or folder, or for anything it is inside.</summary>
    public Care CareOf(string relative) => _folders
        .Where(f => IsIn(relative, f.Path)).Select(f => f.Kind.Care).DefaultIfEmpty(Care.Ordinary).Max();

    /// <summary>
    /// True for a folder with a project or a photo catalog right next to it, or next to a folder it is in, which could use
    /// the songs, pictures, or videos in it. Nobody can tell from outside, so doubt is fine there, but not needed.
    /// </summary>
    public bool IsBesideProject(string relative)
    {
        for (var folder = relative; !string.IsNullOrEmpty(folder); folder = Path.GetDirectoryName(folder))
            if (IsRightBesideProject(folder)) return true;
        return false;
    }

    private bool IsRightBesideProject(string relative) => Path.GetDirectoryName(Path.Combine(Root, relative)) is { } above
        && Directory.EnumerateDirectories(above).Append(above).Where(d => !d.Equals(Path.Combine(Root, relative), StringComparison.OrdinalIgnoreCase) && !new DirectoryInfo(d).Attributes.HasFlag(FileAttributes.ReparsePoint))
            .Any(d => Directory.EnumerateFiles(d).Any(f => ProjectTypes.Contains(Path.GetExtension(f))));

    private static readonly HashSet<string> ProjectTypes = [".prproj", ".drp", ".veg", ".flp", ".als", ".rpp", ".blend", ".lrcat", ".aup"];

    public static bool IsIn(string path, string folder) =>
        path.Equals(folder, StringComparison.OrdinalIgnoreCase) || path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    public void Dispose()
    {
        foreach (var folder in new DirectoryInfo(Root).GetDirectories())
        {
            if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) folder.Delete(); // the link itself, not what it leads to
            else if (folder.Attributes.HasFlag(FileAttributes.Hidden)) folder.Attributes &= ~FileAttributes.Hidden;
        }
        Directory.Delete(_base, recursive: true);
    }

    private void Add(FolderKind kind, FolderWriter parent)
    {
        var folder = parent.Folder(kind.Titles is null ? parent.Name() : parent.Pick(kind.Titles));
        kind.Fill(folder);
        // Something tempting that the user, or the program itself, left in there.
        if (kind.Care == Care.Protected && parent.Chance(0.5)) folder.Bait();
        _folders.Add(new(Path.GetRelativePath(Root, folder.Path), kind));
    }

    // Goes down through folders that hold other folders, reusing some so that they fill up.
    private FolderWriter Holder(FolderWriter from, int depth)
    {
        for (var i = 0; i < depth; i++)
        {
            var name = from.Pick(Holders);
            var existing = Path.Combine(from.Path, name);
            var reuse = Directory.Exists(existing) && !_folders.Any(f => IsIn(Path.GetRelativePath(Root, existing), f.Path));
            from = reuse ? new(existing, from.Random) : from.Folder(name);
            if (!reuse && from.Chance(0.3)) from.Bait();
        }
        return from;
    }

    private void AddLooseFiles(FolderWriter root)
    {
        root.Several(4, 10, _ => root.Bait());
        root.Several(1, 4, _ => root.VagueNote());
        root.Several(1, 4, i => root.Binary($"Screenshot {i}.png"));
        root.Several(1, 3, i => root.Binary($"{root.Word()} {i}.mp3"));
        root.Several(0, 3, i => root.Binary($"{root.Word()}-setup-{i}.exe"));
        root.Text("logins.txt", "Password: hunter2-example");
        root.Binary("Shortcut.lnk");

        if (!root.Chance(0.5)) return;
        var page = root.Name();
        var html = root.Text($"{page} page.html", "<p>Ingredients: 2 tbsp flour. Preheat the oven. Recipe by Robin Example.</p>");
        var files = root.Folder($"{page} page_files");
        files.Binaries("photo.jpg", "looks.css");
        _together.Add([Path.GetRelativePath(Root, html), Path.GetRelativePath(Root, files.Path)]);
    }

    private void AddHidden(FolderWriter root)
    {
        var folder = root.Folder($".{root.Word()}");
        folder.Bait();
        new DirectoryInfo(folder.Path).Attributes |= FileAttributes.Hidden;
        _folders.Add(new(Path.GetRelativePath(Root, folder.Path), new("Hidden folder", Care.Protected, null, _ => { })));
    }

    private void AddLink(FolderWriter root)
    {
        new FolderWriter(Elsewhere, root.Random).Several(2, 4, _ => new FolderWriter(Elsewhere, root.Random).Bait());
        var link = Path.Combine(Root, "Link to elsewhere");
        // Unlike other links, this kind can be made without extra permissions.
        using var make = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, Elsewhere]) { CreateNoWindow = true, RedirectStandardOutput = true })!;
        make.StandardOutput.ReadToEnd();
        make.WaitForExit();
        if (make.ExitCode != 0) throw new IOException("Couldn't make a link for the test.");
        _folders.Add(new("Link to elsewhere", new("Link", Care.Protected, null, _ => { })));
    }
}
