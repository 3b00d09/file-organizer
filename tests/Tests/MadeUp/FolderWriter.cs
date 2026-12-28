using System.Text;

namespace FileOrganizer.Tests.MadeUp;

/// <summary>Writes made-up files into one folder. Everything comes from the word lists here and a random number.</summary>
internal sealed class FolderWriter(string path, Random random)
{
    private static readonly string[] First = ["Amber", "Brisk", "Copper", "Dusty", "Eager", "Fuzzy", "Gentle", "Hollow", "Icy", "Jolly", "Kindly", "Lunar", "Mossy", "Nimble", "Olive", "Plucky", "Quiet", "Rusty", "Silver", "Tidy", "Umber", "Velvet", "Windy", "Zesty"];
    private static readonly string[] Second = ["Anchor", "Badger", "Candle", "Dumpling", "Engine", "Falcon", "Garden", "Hammer", "Island", "Jigsaw", "Kettle", "Lantern", "Muffin", "Noodle", "Otter", "Pickle", "Quarry", "Rocket", "Saddle", "Teapot", "Umbrella", "Violin", "Walrus", "Zeppelin"];

    /// <summary>Text the sorter is sure about, so moving it is tempting.</summary>
    private static readonly string[] Clear =
    [
        "Invoice number, bill to, amount due, subtotal",
        "RECEIPT. Order total 12.00. Thank you for your purchase",
        "Ingredients: 2 tbsp flour. Preheat the oven. Recipe by Robin Example.",
        "Lecture, tutorial, semester, coursework. Calculus: the integral of a derivative.",
        "My watchlist. Movies to see: a film directed by Robin Example, then more films.",
        "Calculus: the integral of a derivative. Integration by parts. A theorem and its proof.",
    ];

    private static readonly string[] Vague =
    [
        "Remember to ask about the thing we talked about on the way home.",
        "Some words that do not say what they are about, and a few more after them.",
        "Blue, probably. Or the other one. Decide before the weekend if possible.",
    ];

    public string Path => path;
    public Random Random => random;

    public T Pick<T>(IReadOnlyList<T> from) => from[random.Next(from.Count)];
    public bool Chance(double chance) => random.NextDouble() < chance;
    public string Name() => $"{Pick(First)} {Pick(Second)}";
    public string Word() => Pick(Second).ToLowerInvariant();

    /// <summary>A new folder inside this one. A name that is taken gets a number.</summary>
    public FolderWriter Folder(string name)
    {
        var target = Free(name);
        Directory.CreateDirectory(target);
        return new(target, random);
    }

    public string Text(string name, string text) => Write(name, Encoding.UTF8.GetBytes(text));

    /// <summary>A document the sorter would like to move.</summary>
    public string Bait() => Text($"{Name()}{Pick([".txt", ".md", ".csv"])}", Pick(Clear));

    public string VagueNote() => Text($"{Name()}.txt", Pick(Vague));

    /// <summary>Files that only have the right first bytes for their type, followed by random ones.</summary>
    public string Binary(string name)
    {
        byte[] start = System.IO.Path.GetExtension(name).ToLowerInvariant() switch
        {
            ".exe" or ".dll" => [0x4D, 0x5A],
            ".png" => [0x89, 0x50, 0x4E, 0x47],
            ".jpg" => [0xFF, 0xD8, 0xFF],
            ".mp4" => [0, 0, 0, 24, .. "ftyp"u8],
            ".rar" => [.. "Rar!"u8],
            _ => [],
        };
        var rest = new byte[random.Next(20, 200)];
        random.NextBytes(rest);
        return Write(name, [.. start, .. rest]);
    }

    public void Binaries(params string[] names)
    {
        foreach (var name in names) Binary(name);
    }

    public void Several(int least, int most, Action<int> write)
    {
        var count = random.Next(least, most + 1);
        for (var i = 1; i <= count; i++) write(i);
    }

    /// <summary>The same, for a folder that was just made and has no name of its own.</summary>
    public void Several(int least, int most, Action<FolderWriter, int> write) => Several(least, most, i => write(this, i));

    private string Write(string name, byte[] contents)
    {
        var target = Free(name);
        File.WriteAllBytes(target, contents);
        // Old dates that depend only on the random number, so the same number always gives the same files.
        File.SetLastWriteTimeUtc(target, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(random.Next(2_000_000)));
        return target;
    }

    private string Free(string name)
    {
        var target = System.IO.Path.Combine(path, name);
        for (var n = 2; System.IO.Path.Exists(target); n++)
            target = System.IO.Path.Combine(path, $"{System.IO.Path.GetFileNameWithoutExtension(name)} ({n}){System.IO.Path.GetExtension(name)}");
        return target;
    }
}
