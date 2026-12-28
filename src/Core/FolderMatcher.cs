using System.Text.RegularExpressions;

namespace FileOrganizer.Core;

/// <summary>A folder the user already had that fits a file, with a score and a reason to show.</summary>
public sealed record FolderMatch(IReadOnlyList<string> Path, int Score, string Reason);

/// <summary>
/// Finds folders the user already has that can be used instead of new ones. It only sees folder names,
/// plus the topics of a few files inside a folder when it asks for them.
/// </summary>
public sealed partial class FolderMatcher
{
    /// <summary>Enough for Balanced, but not for Conservative, since one shared word can be a coincidence.</summary>
    private const int OneWordScore = 85;
    private const int ClearScore = 92;

    // Words that say nothing about what a folder is for.
    private static readonly HashSet<string> Fillers =
        [.. "my stuff file folder document doc thing misc miscellaneous and the all of for various other".Split(' ')];

    // Folders with these words hold things that were put away, so new files don't belong in them.
    private static readonly HashSet<string> PutAway =
        [.. "old older archive archived backup bak temp tmp trash deleted duplicate".Split(' ')];

    // Too common to show that a file belongs in a folder just because both names use them.
    private static readonly HashSet<string> Vague =
        [.. """
        work home school new general personal private random project important final draft note desktop download picture
        image data test media letter form report copy app program tool info asset export output year month week day
        exam lecture slide coursework assignment part version scan list plan sort later todo to do in on at with a
        """.Split((char[])[' ', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries)];

    // Names of places and of heaps, rather than of what is in them.
    private static readonly HashSet<string> NotAboutContents =
        [.. """
        new random download desktop laptop pc computer phone usb stick drive sort later todo to do in on at with from a copy import export output dump unsorted assorted asdf
        camera roll upload received transferred transfer attachment inbox junk heap pile mess messy clutter jumble crap bit bob odd end untitled google onedrive dropbox icloud whatsapp telegram image picture photo saved
        """.Split((char[])[' ', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries)];

    // Other names people give to the built-in folders.
    private static readonly Dictionary<string, string[]> OtherNames = new()
    {
        ["Finance"] = ["finances", "money", "banking"],
        ["Invoices"] = ["bills"],
        ["Payslips"] = ["payroll", "wages", "pay slips"],
        ["Bank Statements"] = ["bank"],
        ["Career"] = ["jobs", "job applications", "job search"],
        ["CVs"] = ["resumes", "cv and cover letters"],
        ["Movies"] = ["films"],
        ["Gaming"] = ["games", "video games"],
        ["Travel"] = ["trips", "holidays", "flights"],
        ["Health"] = ["medical"],
        ["Housing"] = ["house", "flat", "rent", "tenancy", "accommodation"],
        ["Recipes"] = ["cooking"],
        ["University"] = ["uni", "college"],
        ["Mathematics"] = ["maths"],
        ["Programming"] = ["code", "coding"],
        ["ID Documents"] = ["ids", "identity", "identification", "passports"],
        ["Setups"] = ["installers", "setup files"],
        ["Zips"] = ["zip files"],
        ["Videos"] = ["clips"],
        ["Music"] = ["songs"],
        ["Screenshots"] = ["screen shots"],
        ["Photos"] = ["pictures", "camera roll"],
        ["3D Models"] = ["3d prints", "stl files"],
        ["Wallpapers"] = ["backgrounds", "desktop backgrounds"],
        ["Education"] = [],
        ["Personal"] = [],
        ["Fonts"] = [],
    };

    private sealed record Known(IReadOnlyList<string> Path, string Words, string Phrase)
    {
        public string Name => Path[^1];
    }

    private readonly string _root;
    private readonly IReadOnlyList<Known> _folders;
    private readonly CourseCatalog _courses;
    private readonly Func<IReadOnlyList<string>, IReadOnlyList<string>> _topicsInside;
    private readonly IReadOnlyList<Known> _specific;
    private readonly Dictionary<string, IReadOnlyList<string>?> _homes = [];

    /// <param name="folders">Existing folders that may receive files, as names below the chosen folder.</param>
    /// <param name="courses">Known courses, which may be used as folder names.</param>
    /// <param name="topicsInside">Gives the top-level topics of a few files already in a folder.</param>
    /// <param name="rootName">The name of the chosen folder, which may itself be the right place.</param>
    public FolderMatcher(IEnumerable<IReadOnlyList<string>> folders, CourseCatalog courses,
        Func<IReadOnlyList<string>, IReadOnlyList<string>> topicsInside, string rootName = "")
    {
        _root = Words(rootName);
        _courses = courses;
        _topicsInside = topicsInside;
        _folders = folders
            .Select(p => new Known(p, Words(p[^1]), string.Join(' ', Split(p[^1]).Where(w => !IsFiller(Singular(w))))))
            .OrderBy(f => f.Path.Count).ThenBy(f => string.Join('/', f.Path), StringComparer.OrdinalIgnoreCase).ToList();

        // Built-in names mean a category, so sharing that word is not extra evidence. This also keeps a second
        // run from treating the folders made by the first one as new clues.
        var builtIn = BuiltInNames().SelectMany(Names).ToHashSet();
        _specific = _folders.Where(f => IsSpecific(f.Words) && !builtIn.Contains(f.Words)).ToList();
    }

    public static readonly FolderMatcher None = new([], CourseCatalog.Empty, _ => []);

    /// <summary>True for folders such as "Old photos" or "New folder (2)", which shouldn't receive files.</summary>
    public static bool IsPutAway(string name) =>
        NewFolder().IsMatch(name) || Split(name).Any(w => PutAway.Contains(Singular(w)));

    /// <summary>True for names such as "Stuff", "New folder (2)", or "2019", which don't tell what is in the folder.</summary>
    public static bool SaysNothing(string name)
    {
        var words = Split(name).Select(Singular).Where(w => !IsFiller(w) && !PutAway.Contains(w)).ToList();
        return NewFolder().IsMatch(name) || !words.Any(w => w.Length >= 2 && !NotAboutContents.Contains(w) && !w.All(char.IsDigit));
    }

    /// <summary>
    /// The last folder in a path with a name that someone chose on purpose, or null. A year counts too if the folder
    /// it is in has such a name, as in "Tax / 2022".
    /// </summary>
    /// <param name="path">Names of folders.</param>
    /// <param name="skip">How many of the first names don't count.</param>
    public static string? Telling(IReadOnlyList<string> path, int skip = 0)
    {
        for (var i = path.Count - 1; i >= skip; i--)
            if (!SaysNothing(path[i]) || (i > 0 && Year().IsMatch(path[i]) && !SaysNothing(path[i - 1]))) return path[i];
        return null;
    }

    /// <summary>True if at least half of the words in a folder's name are in the name or the text of a file.</summary>
    public static bool IsAbout(FileFacts file, string folder)
    {
        var words = Split(folder).Where(w => w.Length >= 3 && !IsFiller(Singular(w)) && !w.All(char.IsDigit)).ToList();
        if (words.Count == 0) return false;
        var text = " " + TextMatcher.NormalizeName(file.Name) + TextMatcher.Normalize(file.Text);
        return words.Count(w => TextMatcher.Count(text, w) > 0) * 2 >= words.Count;
    }

    // "2022", "2021-22", and "2021/2022" with any sign in between
    [GeneratedRegex(@"^(?:19|20)\d\d(?:\s*[-–_ ]\s*(?:\d\d|\d{4}))?$")]
    private static partial Regex Year();

    /// <summary>True if a folder has the name of a built-in one, or another name for it, such as "Bills" for Invoices.</summary>
    public bool IsNameFor(string folder, string builtIn) => IsNamed(new([folder], "", ""), builtIn) || Names(builtIn).Contains(Words(folder));

    /// <summary>
    /// Replaces as much of a suggested path as possible with folders that already exist. The result is empty
    /// if the chosen folder itself is the right place, such as a screenshot in a folder called Screenshots.
    /// </summary>
    public IReadOnlyList<string> Resolve(IReadOnlyList<string> path)
    {
        for (var depth = path.Count; depth > 0; depth--)
            if (Home(path.Take(depth).ToList()) is { } home) return [.. home, .. path.Skip(depth)];
        return path;
    }

    /// <summary>Finds a folder made for something specific, such as a club, whose name is in the file's name.</summary>
    public FolderMatch? FindSpecific(Suggestion suggestion)
    {
        var file = suggestion.File;
        if (suggestion.KeepInPlace || file.Kind is FileKind.Unknown or FileKind.Program or FileKind.Installer) return null;

        var name = $" {string.Join(' ', Split(Path.GetFileNameWithoutExtension(file.Name)).Select(Singular))} ";
        var matches = _specific.Where(f => name.Contains($" {f.Words} ", StringComparison.Ordinal))
            .GroupBy(f => f.Words.Length).MaxBy(g => g.Key)?.ToList();
        if (matches is not [var folder]) return null; // none, or two folders that fit equally well

        var clear = folder.Words.Contains(' ') || TextMatcher.Count(TextMatcher.Normalize(file.Text), folder.Phrase) > 0;
        var (outcome, path, _) = suggestion.Decide(80);
        if (!clear && outcome == Outcome.Sorted && Disagrees(folder.Path, path[0])) return null;
        return new(folder.Path, clear ? ClearScore : OneWordScore, $"it matches your folder \"{folder.Name}\"");
    }

    private IReadOnlyList<string>? Home(IReadOnlyList<string> path)
    {
        var key = string.Join('/', path);
        if (!_homes.TryGetValue(key, out var home)) _homes[key] = home = FindHome(path);
        return home;
    }

    private IReadOnlyList<string>? FindHome(IReadOnlyList<string> path)
    {
        var names = Names(path[^1]);
        IReadOnlyList<string>? Best(IEnumerable<Known> folders) => folders
            .Where(f => IsNamed(f, path[^1]) || names.Contains(f.Words))
            .OrderByDescending(f => IsNamed(f, path[^1])) // stable, so ties keep the shallowest first
            .FirstOrDefault(f => IsNamed(f, path[^1]) || !Disagrees(f.Path, path[0]))?.Path;

        // A course can be in its subject or directly in University. Wherever its folder is, it stays the only one.
        if (path is ["University", _, ..] && _courses.Courses.Any(c => c.FolderName == path[^1]) && Home(["University"]) is { } university)
        {
            var subjects = new[] { Categories.Mathematics.Name, Categories.Programming.Name }.OrderByDescending(path.Contains)
                .Select(s => Home(["University", s])).OfType<IReadOnlyList<string>>().Where(s => StartsWith(s, university));
            foreach (var place in subjects.Append(university))
                if (Best(_folders.Where(f => f.Path.Count == place.Count + 1 && StartsWith(f.Path, place))) is { } course) return course;
        }
        if (path.Count > 1 && Home(path.Take(path.Count - 1).ToList()) is { } parent)
        {
            var inside = Best(_folders.Where(f => f.Path.Count == parent.Count + 1 && StartsWith(f.Path, parent)));
            // These subjects can be in or out of University, so a separate folder isn't the same place.
            if (inside is not null || path[^1] == Categories.Mathematics.Name || path[^1] == Categories.Programming.Name) return inside;
        }
        // "Food" is only about photos inside Photos, and "Games" only about screenshots inside Screenshots.
        if (path.Count > 1 && path[0] is "Screenshots" or "Photos") return null;
        if (_root.Length > 0 && names.Contains(_root)) return [];
        // Anywhere else, the folders above it must be neutral. "Bike Club/Invoices" is not for every invoice.
        return Best(_folders.Where(f => f.Path.SkipLast(1).All(p => Words(p).Length == 0)));
    }

    /// <summary>True if the files already in a folder are clearly about other things.</summary>
    private bool Disagrees(IReadOnlyList<string> folder, string topic)
    {
        // Study material, with or without a course, counts as one topic here.
        static string Group(string t) => t is "University" or "Education" or "Programming" ? "Study" : t;
        var inside = _topicsInside(folder);
        return inside.Count >= 3 && inside.All(t => Group(t) != Group(topic));
    }

    private HashSet<string> Names(string part) => new[] { part }
        .Concat(OtherNames.GetValueOrDefault(part, []))
        .Concat(_courses.Courses.Where(c => c.FolderName == part).Select(c => c.Code))
        .Select(Words).Where(w => w.Length > 0).ToHashSet();

    private IEnumerable<string> BuiltInNames() => OtherNames.Keys
        .Concat(Categories.General.SelectMany(c => c.Children.Prepend(c)).Select(c => c.Name))
        .Concat(Categories.CodeLanguages.Values).Concat(Categories.Screens.Select(c => c.Name)).Concat(PictureGuess.FolderNames).Concat(PlainGroups.FolderNames)
        .Concat(_courses.Courses.Select(c => c.FolderName));

    private static bool IsNamed(Known folder, string name) => string.Equals(folder.Name, name, StringComparison.OrdinalIgnoreCase);

    private static bool StartsWith(IReadOnlyList<string> path, IReadOnlyList<string> start) =>
        path.Take(start.Count).SequenceEqual(start, StringComparer.OrdinalIgnoreCase);

    private static bool IsSpecific(string words) => words.Count(char.IsLetter) >= 3
        && words.Split(' ').Any(w => w.Length >= 2 && !Vague.Contains(w) && !w.All(char.IsDigit));

    /// <summary>The meaningful words of a name, in a form that can be compared. "My Bills" and "bill" are the same.</summary>
    private static string Words(string name) => string.Join(' ', Split(name).Select(Singular).Where(w => !IsFiller(w)));

    private static string[] Split(string name) => TextMatcher.SplitWords(name).Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static bool IsFiller(string word) => Fillers.Contains(word) || VersionNumber().IsMatch(word);

    private static string Singular(string word) => word.Length > 2 && word[^1] == 's' && word[^2] != 's' ? word[..^1] : word;

    [GeneratedRegex(@"^v\d+$")]
    private static partial Regex VersionNumber();

    [GeneratedRegex(@"^\s*new folder\b", RegexOptions.IgnoreCase)]
    private static partial Regex NewFolder();
}
