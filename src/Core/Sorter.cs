namespace FileOrganizer.Core;

/// <summary>
/// Settled means the chosen folder is already the right place for the file. Linked means that other files or folders
/// next to it need it, so it stays. Ignored means that it fits a folder the user chose to leave alone.
/// </summary>
public enum Outcome { Sorted, Settled, Unsure, Private, Unreadable, Linked, Ignored }

public sealed record Suggestion(FileFacts File, IReadOnlyList<string> Path, IReadOnlyList<int> Scores)
{
    public IReadOnlyList<string> Reasons { get; init; } = [];
    public string? NextBest { get; init; }
    /// <summary>What makes the file private, or null. Private files are sorted one by one, never as part of a set.</summary>
    public string? Sensitive { get; init; }

    /// <summary>True for passwords, recovery codes, and keys, which are never moved.</summary>
    public bool KeepInPlace { get; init; }

    /// <summary>A folder the user made for something specific that this file fits, or null. It wins when it is sure enough.</summary>
    public FolderMatch? OwnFolder { get; init; }

    /// <summary>A general group to use if nothing more specific than Screenshots is sure enough, or null.</summary>
    public FolderMatch? Fallback { get; init; }

    /// <summary>
    /// Picks the deepest folder where it and all its parents reach the threshold, with that folder's score.
    /// Files left alone get the score of their best top-level match.
    /// </summary>
    public (Outcome Outcome, IReadOnlyList<string> Path, int Score) Decide(int threshold)
    {
        var topScore = Scores.Count > 0 ? Scores[0] : 0;
        if (KeepInPlace) return (Outcome.Private, [], topScore);
        if (OwnFolder is { } own && own.Score >= threshold) return (Outcome.Sorted, own.Path, own.Score);
        var depth = Scores.TakeWhile(s => s >= threshold).Count();
        if (Path is ["Screenshots", ..] && depth <= 1 && Fallback is { } general && general.Score >= threshold) return (Outcome.Sorted, general.Path, general.Score);
        if (depth > 0) return (Outcome.Sorted, Path.Take(depth).ToList(), Scores[depth - 1]);
        return (File.Problem is null ? Outcome.Unsure : Outcome.Unreadable, [], topScore);
    }
}

/// <summary>Suggests a folder for each file. It has no access to the filesystem.</summary>
public sealed class Sorter(CourseCatalog courses)
{
    private const int CertainType = 95;
    private const string Screenshots = "Screenshots";

    /// <summary>Enough for Balanced. Conservative leaves ID documents alone, since a name alone is not proof.</summary>
    private const int IdScore = 85;

    // These say what kind of file it is, or what a picture looks like, but not what it is about.
    private static readonly HashSet<string> TypeFolders =
        ["Setups", "Programming", "Zips", Screenshots, "Photos", "Videos", "Music", "3D Models", "Fonts", .. PictureGuess.FolderNames];

    /// <summary>True if a suggestion only goes by the type or the looks of a file.</summary>
    public static bool IsByType(IReadOnlyList<string> path) => path.Count > 0 && TypeFolders.Contains(path[0]);

    /// <summary>True for a main folder that is only used when it isn't clear which of its subfolders fits, such as University.</summary>
    public static bool IsBroad(IReadOnlyList<string> path) =>
        path is ["University" or "Education" or "Programming"] || (path is [var main] && Categories.General.Any(c => c.Name == main && c.Children.Length > 0));

    /// <summary>One clue is never enough for Balanced, however often it is repeated.</summary>
    private const int SingleClueLimit = 75;

    private sealed class Node(string name, Evidence own)
    {
        public string Name => name;
        public Evidence Own => own;
        public List<Node> Children { get; } = [];

        /// <summary>How much more its evidence counts when choosing between folders that share a parent.</summary>
        public double Focus { get; init; } = 1;
        public double Total => own.Strength + Children.Sum(c => c.Total);
        public IEnumerable<string> AllReasons =>
            own.Reasons.Concat(Children.OrderByDescending(c => c.Total).SelectMany(c => c.AllReasons));
    }

    /// <summary>In a file that is clearly study material, one clear word such as "maths" is enough to name the subject.</summary>
    private const double SubjectFocus = 2.2;

    /// <summary>A file with weak evidence of its own scores at most this when it follows its set.</summary>
    private const int FollowerLimit = 85;

    /// <summary>Suggests folders for a whole collection, keeping related files together where their contents allow it.</summary>
    public IReadOnlyList<Suggestion> SuggestAll(IReadOnlyList<FileFacts> files)
    {
        var results = files.Select(Suggest).ToList();
        var position = new Dictionary<FileFacts, int>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < files.Count; i++) position[files[i]] = i;

        // Private files are left out completely, so they neither move with a set nor influence it.
        foreach (var found in SetFinder.Find(files.Where((_, i) => results[i].Sensitive is null)))
        {
            // Leave out files clearly about something else, so one stray file can't blur the rest.
            var themes = new Dictionary<FileFacts, string?>(ReferenceEqualityComparer.Instance);
            foreach (var file in found) themes[file] = Theme(results[position[file]].Decide(65).Path);
            var main = themes.Values.OfType<string>().GroupBy(t => t)
                .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).FirstOrDefault()?.Key;
            var set = found.Where(f => themes[f] is null || themes[f] == main || themes[f] == "University").ToList();
            if (main is null || set.Count < 2) continue;

            // Judge the set as if it were one long document.
            var combined = new FileFacts(
                string.Join(" ", set.Select(f => System.IO.Path.GetFileNameWithoutExtension(f.Name))) + ".set",
                FileKind.Document,
                string.Join("\n", set.Select(f => f.Text)));
            var together = ByTopic(combined);
            if (together.Scores.Count == 0) continue;
            var (outcome, target, score) = together.Decide(80);
            if (outcome != Outcome.Sorted) continue;

            var own = set.Select(f => results[position[f]]).ToList();
            var agreeing = own.Count(s => s.Decide(80) is { Outcome: Outcome.Sorted } d && d.Path[0] == target[0]);
            foreach (var suggestion in own)
            {
                var ownPath = suggestion.Decide(65).Path;
                var (ownOutcome, _, ownScore) = suggestion.Decide(80);
                var unsure = ownOutcome != Outcome.Sorted;
                if (unsure)
                {
                    // An unsure file needs two others that agree, and its own weak evidence must not point elsewhere.
                    if (agreeing < 2) continue;
                    if (ownPath.Count > 0 && !target.SequenceEqual(ownPath) && !IsMoreSpecific(target, ownPath)) continue;
                }
                // A sure file moves only to a more specific folder, and never to one that Conservative would then reject.
                else if (!IsMoreSpecific(target, ownPath) || score < Math.Min(90, ownScore)) continue;

                var limit = unsure ? FollowerLimit : 100;
                var others = set.Where(f => !ReferenceEquals(f, suggestion.File)).ToList();
                var reason = $"goes with \"{others[0].Name}\"" + (others.Count > 1 ? $" and {others.Count - 1} more" : "");
                results[position[suggestion.File]] = suggestion with
                {
                    Path = target,
                    Scores = together.Scores.Take(target.Count).Select(s => Math.Min(s, limit)).ToList(),
                    Reasons = [reason, .. suggestion.Reasons.Take(3)],
                };
            }
        }
        SimilarPictures.Apply(results);
        return results.Select(s => s.Sensitive is null ? s with { Fallback = PlainGroups.Find(s.File) } : s).ToList();
    }

    /// <summary>The subject for study material, otherwise the top folder. Null if there is no good match.</summary>
    private static string? Theme(IReadOnlyList<string> path) =>
        path.Count == 0 ? null
        : path[^1] == Categories.Mathematics.Name || path[^1] == Categories.Programming.Name ? path[^1]
        : path[0];

    /// <summary>
    /// True if the target is a deeper folder on the same path, or the same subject inside University,
    /// such as Programming and University / Programming.
    /// </summary>
    private static bool IsMoreSpecific(IReadOnlyList<string> target, IReadOnlyList<string> own)
    {
        if (own.Count == 0 || target.SequenceEqual(own)) return false;
        if (target.Count > own.Count && target.Take(own.Count).SequenceEqual(own)) return true;
        return own[0] != "University" && target[0] == "University" && target.Contains(own[^1]);
    }

    public Suggestion Suggest(FileFacts file)
    {
        var suggestion = file.Kind switch
        {
            FileKind.Installer => ByType(file, "Setups", "it's an installer"),
            FileKind.Program => ByType(file, "Setups", "it's a program, but not clearly an installer", 70),
            FileKind.Code => ByType(file, "Programming", $"it's {file.Language} code", child: file.Language),
            FileKind.Archive => TopicOrType(file, "Zips", "it's an archive"),
            FileKind.Screenshot => FromLook(file, FromScreen(file, TopicOrType(file, Screenshots, "it's a screenshot"))),
            FileKind.Image => FromLook(file, FromScreen(file, ByTopic(file))),
            FileKind.Photo => FromLook(file, TopicOrType(file, "Photos", "it's a camera photo")),
            FileKind.Video => TopicOrType(file, "Videos", "it's a video"),
            FileKind.Audio => ByType(file, "Music", "it's an audio file"),
            FileKind.Model3D => ByType(file, "3D Models", "it's a 3D model"),
            FileKind.Font => ByType(file, "Fonts", "it's a font"),
            _ => ByTopic(file),
        };
        var (level, kind) = SensitiveCheck.Find(file);
        // "Visa" can also be a bank card, so a clear money topic wins over the ID folder.
        if (level == Sensitivity.IdDocument && !(suggestion.Path is ["Finance", ..] && suggestion.Scores[0] >= 80))
            suggestion = ByType(file, "Personal", "it looks like an ID document", IdScore, "ID Documents");
        return suggestion with { Sensitive = kind, KeepInPlace = level == Sensitivity.Secret };
    }

    private static Suggestion ByType(FileFacts file, string folder, string reason, int score = CertainType, string? child = null) =>
        child is null
            ? new(file, [folder], [score]) { Reasons = [reason] }
            : new(file, [folder, child], [score, score]) { Reasons = [reason] };

    // A clear subject beats the type folder. Otherwise the type is certain enough on its own.
    private Suggestion TopicOrType(FileFacts file, string folder, string reason)
    {
        var topic = ByTopic(file);
        return topic.Scores.Count > 0 && topic.Scores[0] >= 80
            ? topic with { NextBest = folder }
            : ByType(file, folder, reason) with { NextBest = topic.Path.FirstOrDefault() };
    }

    // Finds the app or site a picture was taken from. A subject wins only if it is clearer.
    private static Suggestion FromScreen(FileFacts file, Suggestion other)
    {
        var layouts = ScreenLayouts.Find(file.Text).ToDictionary(l => l.Screen, l => l.Reason);
        Evidence Look(Category screen)
        {
            var words = Evidence.Of(file with { Name = "" }, screen.Terms);
            return layouts.TryGetValue(screen.Name, out var reason)
                ? new(words.Strength + ScreenLayouts.Weight, [reason, .. words.Reasons])
                : words;
        }
        var ranked = Categories.Screens.Select(c => (c.Name, Seen: Look(c)))
            .Where(c => c.Seen.Strength > 0).OrderByDescending(c => c.Seen.Strength).ThenBy(c => c.Name, StringComparer.Ordinal).ToList();
        if (ranked.Count == 0) return other;

        var (name, seen) = ranked[0];
        var score = Score(seen.Strength, ranked.Count > 1 ? ranked[1].Seen.Strength : 0);
        if (seen.Reasons.Count < 2 && !layouts.ContainsKey(name)) score = Math.Min(score, SingleClueLimit); // the name could just be on a browser tab
        var isType = other.Path is [Screenshots, ..];
        if (score < 65 || (!isType && other.Scores.Count > 0 && other.Scores[0] >= score)) return other;
        return new(file, [Screenshots, name], [file.Kind == FileKind.Screenshot ? CertainType : score, score])
        {
            Reasons = seen.Reasons.Take(4).ToList(),
            NextBest = isType ? ranked.ElementAtOrDefault(1).Name : other.Path.FirstOrDefault(),
        };
    }

    // Uses what a picture shows, unless its text already says something at least as clear.
    private static Suggestion FromLook(FileFacts file, Suggestion other)
    {
        if (file.Guess is not { } guess || guess.Folder(file.Kind) is not { } folder) return other;
        var onlyType = other.Path is [Screenshots] or ["Photos"];
        if (!onlyType && other.Scores.Count > 0 && other.Scores[^1] >= Math.Min(guess.Score, 80)) return other;
        var first = file.Kind == FileKind.Image ? guess.Score : CertainType;
        return new(file, folder, folder.Count == 1 ? [first] : [first, guess.Score]) { Reasons = [guess.Reason], NextBest = other.Path.LastOrDefault() };
    }

    private Suggestion ByTopic(FileFacts file)
    {
        var level = TopLevel(file).Where(n => n.Total > 0).ToList();
        List<string> path = [], reasons = [];
        List<int> scores = [];
        string? nextBest = null;

        while (level.Count > 0)
        {
            var ranked = level.OrderByDescending(n => n.Total * n.Focus).ThenBy(n => n.Name, StringComparer.Ordinal).ToList();
            var best = ranked[0];
            var score = Score(best.Total * best.Focus, ranked.Count > 1 ? ranked[1].Total * ranked[1].Focus : 0);
            if (path.Count == 0 && best.AllReasons.Distinct().Count() < 2) score = Math.Min(score, SingleClueLimit);
            path.Add(best.Name);
            scores.Add(scores.Count > 0 ? Math.Min(scores[^1], score) : score);
            nextBest ??= ranked.Count > 1 ? ranked[1].Name : null;
            if (path.Count == 1) reasons.AddRange(best.AllReasons);
            level = best.Children.Where(n => n.Total > 0).ToList();
        }
        return new(file, path, scores) { Reasons = reasons.Distinct().Take(4).ToList(), NextBest = nextBest };
    }

    /// <summary>More evidence raises the score, and a close rival lowers it by up to 40%.</summary>
    internal static int Score(double strength, double rival)
    {
        if (strength <= 0) return 0;
        var support = 1 - Math.Exp(-strength / 4);
        var lead = (strength - rival) / strength;
        return (int)Math.Round(100 * support * (0.6 + 0.4 * Math.Min(1, lead * 2)));
    }

    private IEnumerable<Node> TopLevel(FileFacts file)
    {
        foreach (var category in Categories.General) yield return Build(file, category);

        var university = new Node("University", Evidence.Of(file, Categories.University));
        var maths = Build(file, Categories.Mathematics);
        var programming = Build(file, Categories.Programming);
        // "1A" alone could be a flat number, so it needs other signs of course material to count fully.
        var looksLikeStudy = university.Own.Strength >= 2 || maths.Total >= 3 || programming.Total >= 3;
        var found = courses.Courses.Select(c => (c.Subject, Node: new Node(c.FolderName, CourseEvidence(file, c, looksLikeStudy)))).Where(c => c.Node.Total > 0).ToList();
        // A course in a subject goes inside that one, such as Mathematics / Maths 1A.
        university.Children.AddRange(found.Where(c => c.Subject is null).Select(c => c.Node));
        foreach (var subject in found.Where(c => c.Subject is not null).GroupBy(c => c.Subject!))
        {
            var node = new Node(subject.Key, Evidence.None);
            node.Children.AddRange(subject.Select(c => c.Node));
            university.Children.Add(node);
        }

        // A subject isn't a rival of a course in that subject, so a clear course replaces both subjects.
        // One passing mention of a course isn't clear, but it does suggest study material.
        // If several courses are mentioned equally, none of them is clear, but their subject still can be.
        var ranked = found.Select(c => c.Node.Total).OrderDescending().Take(2).ToList();
        var clearCourse = ranked.Count > 0 && ranked[0] >= 6.5 && Score(ranked[0], ranked.ElementAtOrDefault(1)) >= 80;
        var mentionsCourse = found.Any(c => c.Node.Total >= 4);
        if (clearCourse)
        {
            // The subject still counts as a sign of study material, just not as a folder.
            var subject = maths.Total >= programming.Total ? maths : programming;
            var study = new Node("University", new(
                university.Own.Strength + subject.Total, [.. university.Own.Reasons, .. subject.AllReasons]));
            study.Children.AddRange(university.Children);
            yield return study;
        }
        else if (mentionsCourse || university.Own.Strength >= 4)
        {
            maths = AsSubject(maths, MathsClues(file));
            programming = AsSubject(programming, Evidence.None);
            if (maths.Total + programming.Total > 0) university.Children.Clear();
            university.Children.AddRange([maths, programming]);
            yield return university;
        }
        else
        {
            var education = new Node("Education", Evidence.None);
            education.Children.Add(maths);
            yield return university;
            yield return education;
            yield return programming;
        }
    }

    private static Node AsSubject(Node subject, Evidence extra) =>
        new(subject.Name, new(subject.Total + extra.Strength, [.. subject.AllReasons, .. extra.Reasons])) { Focus = SubjectFocus };

    // Signs that only mean maths in a file that is already known to be study material.
    private static Evidence MathsClues(FileFacts file)
    {
        double strength = 0;
        List<string> reasons = [];
        var code = CourseCatalog.Codes(CourseCatalog.CleanName(file.Name) + " " + file.Text).FirstOrDefault(c => c.StartsWith("MATH", StringComparison.Ordinal));
        if (code is not null)
        {
            strength += 4;
            reasons.Add($"it mentions the maths course {code}");
        }
        if (file.Guess is { Label: "Maths", Certainty: >= 0.5 } guess)
        {
            strength += 3;
            reasons.Add(guess.Reason);
        }
        return new(strength, reasons);
    }

    private static Node Build(FileFacts file, Category category)
    {
        var node = new Node(category.Name, Evidence.Of(file, category.Terms));
        node.Children.AddRange(category.Children.Select(c => Build(file, c)));
        return node;
    }

    private static Evidence CourseEvidence(FileFacts file, Course course, bool looksLikeStudy)
    {
        var name = TextMatcher.Normalize(CourseCatalog.CleanName(file.Name));
        var text = TextMatcher.Normalize(file.Text);
        double strength = 0;
        List<string> reasons = [];

        void Check(string? phrase, double inName, double inText)
        {
            if (phrase is null) return;
            var normal = phrase.ToLowerInvariant();
            if (inName > 0 && TextMatcher.Count(name, normal) > 0)
            {
                strength += inName;
                reasons.Add($"name has \"{phrase}\"");
            }
            var count = inText > 0 ? TextMatcher.Count(text, normal) : 0;
            if (count == 0) return;
            strength += inText * Evidence.Repeats(count);
            reasons.Add($"text has \"{phrase}\"");
        }

        Check(course.Code, 9, 4);
        Check(course.Label, 9, 4);
        Check(course.Label?.Replace(" ", ""), 9, 4);
        Check(course.Alias, looksLikeStudy ? 7 : 4, 0);
        return new(strength, reasons);
    }
}
