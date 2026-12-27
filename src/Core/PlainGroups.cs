using System.Text.RegularExpressions;

namespace FileOrganizer.Core;

/// <summary>
/// Groups for screenshots that show nothing more specific. They use plain facts, such as how much of the picture is text,
/// instead of the model, which is often wrong about these.
/// </summary>
public static partial class PlainGroups
{
    /// <summary>Enough for Balanced. Conservative leaves these screenshots alone.</summary>
    private const int Score = 85;

    private const int TinySide = 32;
    private const double PlainContrast = 4;

    /// <summary>Games and photos rarely have more text than this.</summary>
    private const double MostlyText = 0.1;
    private const int ShortLines = 3;

    public static IReadOnlyList<string> FolderNames { get; } = ["Web Pages", "Text", "Short Text", "Blank or Tiny"];

    public static FolderMatch? Find(FileFacts file)
    {
        if (file.Kind != FileKind.Screenshot || file.Layout is not { } layout) return null;
        var letters = file.Text.Count(char.IsLetterOrDigit);
        if (WebSign().Matches(file.Text).Select(m => m.Value.ToLowerInvariant()).Distinct().Count() >= 2)
            return In("Web Pages", "its text has web addresses or website menus");
        if (Math.Min(layout.Width, layout.Height) < TinySide) return In("Blank or Tiny", $"it's only {layout.Width} by {layout.Height} pixels");
        if (letters < 3 && layout.Contrast < PlainContrast) return In("Blank or Tiny", "it's almost one plain colour");
        if (letters < 5 || layout.TextCover < MostlyText) return null;
        return layout.Lines <= ShortLines
            ? In("Short Text", layout.Lines == 1 ? "it's one line of text" : $"it's {layout.Lines} lines of text")
            : In("Text", $"it's mostly text, with {layout.Lines} lines");
    }

    private static FolderMatch In(string folder, string reason) => new(["Screenshots", folder], Score, reason);

    [GeneratedRegex(@"https?:|www\.|\b[a-z0-9-]+\.(com|org|net|co|io|ac|gov)\b|\b(cookies?|cookie policy|sign in|log ?in|sign up|about us|contact us|privacy policy|read more|learn more|all rights reserved|skip to content|newsletter|faq)\b", RegexOptions.IgnoreCase)]
    private static partial Regex WebSign();
}
