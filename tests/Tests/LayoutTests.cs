using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using FileOrganizer.Engine;
using FileOrganizer.Platform;
using FileOrganizer.Storage;
using FileOrganizer.Tests.MadeUp;

namespace FileOrganizer.Tests;

/// <summary>
/// Checks how careful the app is with the made-up folders in MadeUp/Layouts.txt. Each starts with "# kind | name | what it is".
/// After that comes one file per line, with " = " before its contents, and {1-3} for a row of files. The kinds are:
/// S for one that breaks if files are taken out, O for an ordinary one, and R for one that can't be organized itself.
/// "~" before a file means that it can leave without harm, and "RELS" that it is an Office file with links to these files.
/// A lower-case letter means that the care is known to be wrong, but that no file leaves which shouldn't. The letter x is
/// for a folder that breaks, where files are known to leave, and the harm is small.
/// </summary>
public sealed partial class LayoutTests
{
    private static readonly IReadOnlyList<string[]> All = BlockStart().Split(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "MadeUp", "Layouts.txt")).Replace("\r", ""))
        .Skip(1).Select(block => block.Split('\n', StringSplitOptions.RemoveEmptyEntries)).ToList();

    public static TheoryData<string> Names() => new(All.Select(block => block[0]));

    [Theory]
    [MemberData(nameof(Names))]
    public void Care_fits_the_folder(string title)
    {
        var block = All.Single(b => b[0] == title);
        var head = title.Split('|', StringSplitOptions.TrimEntries);
        var root = Directory.CreateTempSubdirectory("made-up-layout-").FullName;
        try
        {
            var top = Path.Combine(root, head[1]);
            var lines = block.Skip(1).SelectMany(Row).ToList();
            var harmless = Harmless(top, lines);
            Write(top, lines);
            if (head[0] == "R")
            {
                Assert.Throws<UserError>(() => AppData.CheckSafeToOrganize(top));
                return;
            }
            var wrong = new List<string>();
            foreach (var folder in Directory.EnumerateDirectories(top, "*", SearchOption.AllDirectories).Prepend(top))
            {
                var files = Directory.GetFiles(folder).Select(f => Path.GetFileName(f)).ToList();
                if (files.Count == 0) continue;
                var (all, here) = (FolderCheck.Within(root, folder), FolderCheck.Read(folder));
                var guarded = all.Care != Care.Ordinary || files.All(f => here.IsLinked(f) || harmless.Contains(Path.Combine(folder, f)));
                if (head[0] is "S" or "s" or "x" ? !guarded : all.Care != Care.Ordinary)
                    wrong.Add($"{Path.GetRelativePath(root, folder)}: {all.Care} ({all.Reason})");
            }
            Assert.True(char.IsLower(head[0][0]) ? wrong.Count > 0 : wrong.Count == 0,
                wrong.Count == 0 ? "This is right now, so its letter can be a capital." : string.Join("\n", wrong));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    public static TheoryData<string> Organized() => new(All.Select(block => block[0]).Where(title => title[0] != 'R'));

    /// <summary>Ticks every folder that the app has no doubt about, and shows it the files at their most tempting.</summary>
    [Theory]
    [MemberData(nameof(Organized))]
    public void Sorting_inside_breaks_nothing(string title)
    {
        var root = Directory.CreateTempSubdirectory("made-up-layout-").FullName;
        try
        {
            var messy = Path.Combine(root, "Messy");
            var top = Path.Combine(messy, title.Split('|', StringSplitOptions.TrimEntries)[1]);
            var lines = All.Single(b => b[0] == title).Skip(1).SelectMany(Row).ToList();
            Write(top, lines);
            Write(messy, Row("note {1-3}.txt = Hello there, see you soon.")); // so that it isn't refused as a folder to organize
            Dictionary<string, string> Everything() => Directory.EnumerateFileSystemEntries(messy, "*", SearchOption.AllDirectories)
                .ToDictionary(p => p, p => File.Exists(p) ? Convert.ToHexString(File.ReadAllBytes(p)) : "folder");
            var before = Everything();
            var ticked = Directory.EnumerateDirectories(top, "*", SearchOption.AllDirectories).Prepend(top).Where(f => FolderCheck.Within(messy, f).Care != Care.Unsure).ToList();

            using var history = new History(Path.Combine(root, "data"));
            var plan = Plan.Create(messy, Mode.Aggressive, [], inside: ticked);
            var report = plan.Apply(history, new(history));
            var after = Everything();
            Assert.Equal(before.Values.Where(v => v != "folder").Order(), after.Values.Where(v => v != "folder").Order());
            if (title[0] is 'S' or 's') Assert.Empty(before.Except(after).Where(f => !Harmless(top, lines).Contains(f.Key)).Select(f => Path.GetRelativePath(messy, f.Key)));
            if (report.RunId > 0) Assert.Equal(report.Changed, new Organizer(history).Undo(report.RunId).Changed);
            Assert.Equal(before, Everything());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // "~$letter.docx" is a file that Word makes itself.
    private static bool IsHarmless(string line) => line.StartsWith('~') && !line.StartsWith("~$");

    private static HashSet<string> Harmless(string top, IEnumerable<string> lines) =>
        lines.Where(IsHarmless).Select(l => Path.Combine(top, l[1..].Split(" = ", 2)[0].Trim().Replace('/', '\\'))).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static void Write(string top, IEnumerable<string> lines)
    {
        Directory.CreateDirectory(top);
        foreach (var line in lines)
        {
            var parts = (IsHarmless(line) ? line[1..] : line).Split(" = ", 2);
            var path = Path.Combine(top, parts[0].Trim().Replace('/', '\\'));
            Directory.CreateDirectory(path.EndsWith('\\') ? path : Path.GetDirectoryName(path)!);
            if (path.EndsWith('\\')) continue;
            if (parts.Length == 1)
            {
                new FolderWriter(Path.GetDirectoryName(path)!, new Random(1)).Binary(Path.GetFileName(path));
                continue;
            }
            if (parts[1].StartsWith("RELS "))
            {
                using var office = ZipFile.Open(path, ZipArchiveMode.Create);
                using var links = new StreamWriter(office.CreateEntry("word/_rels/document.xml.rels").Open());
                links.Write(string.Concat(parts[1][5..].Split('|').Select((l, i) => $"<Relationship Id=\"r{i}\" Target=\"{l}\" TargetMode=\"External\"/>")));
                continue;
            }
            var text = parts[1].Replace("\\n", "\n");
            if (text.StartsWith("PAD ")) text = string.Concat(Enumerable.Repeat("<div class=m>hello there</div>\n", 2500)) + text[4..]; // a long page
            if (text.StartsWith("LATIN ")) File.WriteAllBytes(path, Encoding.Latin1.GetBytes(text[6..]));
            else File.WriteAllText(path, text);
        }
    }

    private static IEnumerable<string> Row(string line)
    {
        if (Numbers().Match(line) is not { Success: true } row) return [line];
        var (first, last) = (row.Groups[1].Value, int.Parse(row.Groups[2].Value));
        return Enumerable.Range(int.Parse(first), last - int.Parse(first) + 1).Select(i => line.Replace(row.Value, i.ToString().PadLeft(first.Length, '0')));
    }

    [GeneratedRegex("^# ", RegexOptions.Multiline)]
    private static partial Regex BlockStart();

    [GeneratedRegex(@"\{(\d+)-(\d+)\}")]
    private static partial Regex Numbers();
}
