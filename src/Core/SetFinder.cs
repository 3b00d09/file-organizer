using System.Text.RegularExpressions;

namespace FileOrganizer.Core;

/// <summary>
/// Finds documents whose names suggest they belong together. This only proposes sets.
/// The sorter still checks that each file's own contents agree before moving it with the others.
/// </summary>
public static partial class SetFinder
{
    // Words too common in file names to suggest a connection.
    private static readonly HashSet<string> Generic =
        ["document", "documents", "new", "final", "copy", "scan", "scanned", "untitled", "file", "download", "text", "the", "and"];

    public static IReadOnlyList<IReadOnlyList<FileFacts>> Find(IEnumerable<FileFacts> files)
    {
        var documents = files.Where(f => f.Kind == FileKind.Document).ToList();
        var parent = Enumerable.Range(0, documents.Count).ToArray();
        int Root(int i) => parent[i] == i ? i : parent[i] = Root(parent[i]);

        var byKey = documents
            .SelectMany((file, index) => Keys(file.Name).Select(key => (key.Key, key.MinimumFiles, Index: index)))
            .GroupBy(k => (k.Key, k.MinimumFiles));
        foreach (var group in byKey.Where(g => g.Count() >= g.Key.MinimumFiles))
            foreach (var item in group) parent[Root(item.Index)] = Root(group.First().Index);

        return Enumerable.Range(0, documents.Count).GroupBy(Root).Where(g => g.Count() > 1)
            .Select(g => (IReadOnlyList<FileFacts>)g.Select(i => documents[i]).ToList()).ToList();
    }

    private static IEnumerable<(string Key, int MinimumFiles)> Keys(string fileName)
    {
        // Numbered parts of one series: 1_1_first.pptx, 1_2_second.pptx.
        if (NumberedPart().IsMatch(fileName))
            yield return ("numbered " + Path.GetExtension(fileName).ToLowerInvariant(), 3);

        var words = TextMatcher.NormalizeName(fileName).Split(' ', StringSplitOptions.RemoveEmptyEntries);

        // The same long reference number and next word: "1234567 - Part 1".
        // A shared person's name is deliberately not enough, since one person's files cover many subjects.
        if (words.Length >= 2 && words[0].Count(char.IsDigit) >= 5)
            yield return ($"reference {words[0]} {words[1]}", 2);

        // The same words apart from numbers and single letters: "Chapter 2 Field Notes", "Field Notes Chapter 3".
        // Words such as "1a" are kept, so material for different courses stays apart.
        var distinctive = words.Select(w => LettersThenNumber().Replace(w, "$1"))
            .Where(w => w.Length > 1 && !w.All(char.IsDigit) && !Generic.Contains(w)).Distinct().Order(StringComparer.Ordinal).ToList();
        if (distinctive.Count(w => w.Count(char.IsLetter) >= 3) >= 2)
            yield return ("words " + string.Join(' ', distinctive), 2);
    }

    [GeneratedRegex(@"^\d{1,2}[_.]\d{1,2}[_ -]+[A-Za-z]")]
    private static partial Regex NumberedPart();

    // "chapter2" becomes "chapter", but course-like names such as "physics1a" and "phys1234" are untouched.
    [GeneratedRegex(@"^([a-z]{3,})\d{1,2}(?!\d|[a-z])")]
    private static partial Regex LettersThenNumber();
}
