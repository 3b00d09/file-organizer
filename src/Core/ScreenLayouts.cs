using System.Text.RegularExpressions;

namespace FileOrganizer.Core;

/// <summary>
/// Spots posts and chats in cropped screenshots, where the app's own buttons are cut off, by how names, dates and
/// counts are written.
/// </summary>
internal static partial class ScreenLayouts
{
    /// <summary>One layout is as good as two matching phrases, so it is enough for Balanced by itself.</summary>
    public const double Weight = 7;

    public static IEnumerable<(string Screen, string Reason)> Find(string text)
    {
        if (TweetHeader().IsMatch(text) || TweetFooter().IsMatch(text)) yield return ("Twitter", "it's laid out like a tweet");
        if (VideoDetails().IsMatch(text)) yield return ("YouTube", "it's laid out like a YouTube video");
        if (RedditName().Count(text) >= 2) yield return ("Reddit", "it's laid out like Reddit");
        if (ChatTime().IsMatch(text)) yield return ("Chats", "it's laid out like a chat");
    }

    private const string Month = "(Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)[a-z]*";

    // "@name · 5h" or "@name · Mar 3"
    [GeneratedRegex(@"(?<![\w.])@\w{3,15}\s*[^\w\s]?\s*(\d{1,2}\s?[smhd]\b|" + Month + @" \d)")]
    private static partial Regex TweetHeader();

    // "9:41 AM · Mar 3, 2025"
    [GeneratedRegex(@"\d{1,2}:\d{2}\s?(AM|PM)\W+" + Month + @" \d{1,2}, \d{4}", RegexOptions.IgnoreCase)]
    private static partial Regex TweetFooter();

    // "12K views · 3 days ago"
    [GeneratedRegex(@"[\d.,]+\s?[KM]? views\W+\d+ (minute|hour|day|week|month|year)s? ago", RegexOptions.IgnoreCase)]
    private static partial Regex VideoDetails();

    // "r/baking" or "u/name"
    [GeneratedRegex(@"(?<![\w/])[ru]/\w{3,}")]
    private static partial Regex RedditName();

    // "Today at 12:34"
    [GeneratedRegex(@"\b(today|yesterday) at \d{1,2}[:.]\d{2}", RegexOptions.IgnoreCase)]
    private static partial Regex ChatTime();
}
