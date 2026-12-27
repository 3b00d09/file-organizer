namespace FileOrganizer.Core;

/// <summary>
/// Puts a picture the sorter is unsure about with pictures that look like it. Only pictures sorted by their own text or look
/// are copied, never ones placed by this step, so one mistake can't spread through the whole folder.
/// </summary>
internal static class SimilarPictures
{
    private const int Compared = 5;
    private const int Needed = 3;

    /// <summary>Very similar, or fairly similar with a hint from the model: enough for Balanced, but not for Conservative.</summary>
    private const double VerySimilar = 0.85, FairlySimilar = 0.80, SlightlySimilar = 0.75;
    private const double Hint = 0.05;

    /// <summary>Folders that depend on how a picture looks. Something like Finance needs evidence in the picture itself.</summary>
    private static readonly HashSet<string> Roots = ["Screenshots", "Photos", "University", "Wallpapers", "Memes", "Art", "Logos"];

    public static void Apply(IList<Suggestion> results)
    {
        var examples = results.Where(s => s.Sensitive is null && s.File.Look is not null)
            .Select(s => (Look: s.File.Look!, s.Decide(80).Path)).Where(e => IsSpecific(e.Path) && Roots.Contains(e.Path[0])).ToList();
        if (examples.Count < Needed) return;

        for (var i = 0; i < results.Count; i++)
        {
            var own = results[i];
            if (own.File is not { Kind: FileKind.Screenshot or FileKind.Image, Look: { } look } || own.Sensitive is not null) continue;
            if (IsSpecific(own.Decide(80).Path)) continue;

            var nearest = examples.Select(e => (e.Path, Likeness: look.Similarity(e.Look)))
                .Where(e => e.Likeness >= SlightlySimilar).OrderByDescending(e => e.Likeness).Take(Compared).ToList();
            var match = Agree(own.File, nearest, VerySimilar, 0, 84) ?? Agree(own.File, nearest, FairlySimilar, Hint, 81)
                ?? Agree(own.File, nearest, SlightlySimilar, Hint, 68);
            if (match is not { } found) continue;

            // Its own weaker evidence must not point somewhere else.
            var weak = own.Decide(65).Path;
            if (IsSpecific(weak) && !StartsWith(found.Path, weak)) continue;
            var first = own.File.Kind == FileKind.Screenshot && found.Path[0] == "Screenshots" ? own.Scores[0] : found.Score;
            results[i] = own with
            {
                Path = found.Path,
                Scores = [first, .. Enumerable.Repeat(found.Score, found.Path.Count - 1)],
                Reasons = [$"{found.Votes} of the {found.Of} most similar pictures go here"],
                NextBest = null,
            };
        }
    }

    // Finds the deepest folder that enough of the similar pictures share.
    private static (IReadOnlyList<string> Path, int Score, int Votes, int Of)? Agree(
        FileFacts file, List<(IReadOnlyList<string> Path, double Likeness)> nearest, double likeness, double hint, int score)
    {
        var close = nearest.Where(n => n.Likeness >= likeness).ToList();
        for (var depth = close.Count == 0 ? 0 : close.Max(c => c.Path.Count); depth > 0; depth--)
        {
            var best = close.Where(c => c.Path.Count >= depth).Select(c => c.Path.Take(depth).ToList())
                .GroupBy(p => string.Join('/', p)).OrderByDescending(g => g.Count()).FirstOrDefault();
            if (best is null || best.Count() < Needed) continue;
            var path = best.First();
            if (!IsSpecific(path) || !PictureClues.Allows(path[^1], file.Look!, file.Text)) continue;
            if (file.Look!.Share(path[^1]) < hint) continue;
            // Study pages look alike whatever the subject, so the picture itself says whether it is maths.
            if (path is ["University"] && PictureClues.IsMaths(file.Look!, file.Text)) path = [.. path, Categories.Mathematics.Name];
            return (path, score, best.Count(), close.Count);
        }
        return null;
    }

    private static bool IsSpecific(IReadOnlyList<string> path) => path.Count > 0 && path is not (["Screenshots"] or ["Photos"]);

    private static bool StartsWith(IReadOnlyList<string> path, IReadOnlyList<string> start) => path.Take(start.Count).SequenceEqual(start);
}
