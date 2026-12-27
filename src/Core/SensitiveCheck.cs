using System.Text.RegularExpressions;

namespace FileOrganizer.Core;

public enum Sensitivity
{
    None,
    /// <summary>Passwords, recovery codes, and keys. Moving these could lock someone out, so they stay in place.</summary>
    Secret,
    IdDocument,
    /// <summary>Pay or bank details.</summary>
    Money,
}

/// <summary>Spots private files. Returns only the kind, never the matching text.</summary>
public static partial class SensitiveCheck
{
    // Several of these together suggest an ID document or visa, whatever the file is called.
    private static readonly string[] IdDetails =
        ["passport number", "passport no", "nationality", "place of birth", "date of issue", "date of expiry"];

    private static readonly string[] IdDocuments =
    [
        "passport", "driving licence", "driving license", "drivers license", "identity card", "id card",
        "birth certificate", "residence permit", "visa",
    ];

    public static (Sensitivity Level, string? Kind) Find(FileFacts file)
    {
        var name = TextMatcher.NormalizeName(file.Name);
        var text = TextMatcher.Normalize(file.Text);
        bool Has(string phrase) => TextMatcher.Count(name, phrase) > 0 || TextMatcher.Count(text, phrase) > 0;
        bool Named(string phrase) => TextMatcher.Count(name, phrase) > 0;

        if (PrivateKey().IsMatch(file.Text)) return (Sensitivity.Secret, "private key");
        if (PasswordLine().IsMatch(file.Text) || Named("passwords")) return (Sensitivity.Secret, "passwords");
        if (Has("recovery codes") || Has("backup codes") || Has("seed phrase")) return (Sensitivity.Secret, "recovery codes");
        if (Has("payslip") || (Has("net pay") && Has("gross pay"))) return (Sensitivity.Money, "pay details");
        // Skips code and installers, since software can share these names.
        var couldBeId = file.Kind is FileKind.Document or FileKind.Image or FileKind.Photo or FileKind.Screenshot
            || Path.GetExtension(file.Name).ToLowerInvariant() is ".pdf" or ".docx";
        if (couldBeId && (IdDocuments.Any(Named) || IdDetails.Count(Has) >= 3)) return (Sensitivity.IdDocument, "ID document");
        if (Iban().IsMatch(file.Text) || (Has("sort code") && Has("account number"))) return (Sensitivity.Money, "bank details");
        return (Sensitivity.None, null);
    }

    [GeneratedRegex(@"-----BEGIN [A-Z ]*PRIVATE KEY")]
    private static partial Regex PrivateKey();

    [GeneratedRegex(@"^[ \t]*(password|passcode|pwd|pin)[ \t]*[:=][ \t]*\S+", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex PasswordLine();

    [GeneratedRegex(@"(?<![A-Z0-9])[A-Z]{2}\d{2} ?[A-Z]{4}(?: ?\d{2,4}){3,6}(?![A-Z0-9])")]
    private static partial Regex Iban();
}
