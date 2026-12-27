using System.Text.RegularExpressions;

namespace FileOrganizer.Core;

/// <summary>How a picture looks to the model, used to compare it with other pictures.</summary>
/// <param name="Features">The model's description of the picture as numbers. Similar pictures have similar numbers.</param>
/// <param name="Shares">How well each label fits, adding up to 1.</param>
public sealed record PictureLook(float[] Features, IReadOnlyDictionary<string, double> Shares)
{
    public double Share(string label) => Shares.GetValueOrDefault(label);

    /// <summary>1 for the same picture, and lower the less alike two pictures are.</summary>
    public double Similarity(PictureLook other)
    {
        double sum = 0;
        for (var i = 0; i < Features.Length; i++) sum += Features[i] * other.Features[i];
        return sum;
    }
}

/// <summary>
/// Checks the model's guess against the picture's text. Code and maths look much like any other text to the model,
/// but both use symbols that ordinary text rarely has.
/// </summary>
public static partial class PictureClues
{
    /// <summary>With less text than this, missing symbols say nothing.</summary>
    private const int EnoughLetters = 20;

    public static PictureGuess? Check(PictureGuess? guess, PictureLook? look, string text)
    {
        if (guess is { Label: "Code", Certainty: > 0.5 } && HasEnoughText(text) && !Fits("Code", text)) return guess with { Certainty = 0.5 };
        if (look is null || guess is { Certainty: >= 0.6 }) return guess;
        // The text confirms a guess that is too weak on its own.
        var best = look.Shares.Where(s => PictureGuess.FolderNames.Contains(s.Key)).OrderByDescending(s => s.Value).FirstOrDefault();
        return best.Key is "Maths" or "Code" && best.Value >= 0.25 && Fits(best.Key, text) ? new(best.Key, 0.65) : guess;
    }

    /// <summary>True if nothing in the text speaks against putting the picture with others of this label.</summary>
    public static bool Allows(string label, PictureLook look, string text) => label switch
    {
        "Maths" or "Mathematics" => Fits("Maths", text) || (!HasEnoughText(text) && look.Share("Maths") >= 0.3),
        "Code" or "Programming" => Fits("Code", text),
        _ => true,
    };

    /// <summary>For study material only: the text has signs of maths, and the model sees at least a hint of it.</summary>
    public static bool IsMaths(PictureLook look, string text) => look.Share("Maths") >= 0.05 && Fits("Maths", text);

    private static bool Fits(string label, string text) => label == "Code" ? CodeSign().Count(text) >= 2 : MathsSign().IsMatch(text);

    private static bool HasEnoughText(string text) => text.Count(char.IsLetterOrDigit) >= EnoughLetters;

    [GeneratedRegex(@"[{};]|=>|\(\)|</|\b(const|return|import|public|void|def|npm|git|null|function|async|await|class|string|int)\b")]
    private static partial Regex CodeSign();

    [GeneratedRegex(@"[=+∈≤≥∑∫√∞×]|\b(let|prove|matrix|vector|solve|theorem|find|show that|compute|det|basis|linear|function)\b", RegexOptions.IgnoreCase)]
    private static partial Regex MathsSign();
}
