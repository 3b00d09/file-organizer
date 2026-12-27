using System.Text.RegularExpressions;

namespace FileOrganizer.Core;

/// <summary>Spots files that may hold secrets. Returns only the kind, never the matching text.</summary>
public static partial class SensitiveCheck
{
    private static readonly string[] IdDocuments =
    [
        "passport", "driving licence", "driving license", "drivers license", "identity card", "id card",
        "birth certificate", "residence permit", "visa",
        "reisepass", "personalausweis", "passeport", "pasaporte", // other languages
    ];

    public static string? Find(FileFacts file)
    {
        var name = TextMatcher.NormalizeName(file.Name);
        var text = TextMatcher.Normalize(file.Text);
        bool Has(string phrase) => TextMatcher.Count(name, phrase) > 0 || TextMatcher.Count(text, phrase) > 0;
        bool Named(string phrase) => TextMatcher.Count(name, phrase) > 0;

        if (PrivateKey().IsMatch(file.Text)) return "private key";
        if (PasswordLine().IsMatch(file.Text) || Named("passwords")) return "passwords";
        if (Has("recovery codes") || Has("backup codes") || Has("seed phrase")) return "recovery codes";
        if (Has("payslip") || (Has("net pay") && Has("gross pay"))) return "pay details";
        if (IdDocuments.Any(Named) || Has("national identity number")) return "ID document";
        if (Iban().IsMatch(file.Text) || (Has("sort code") && Has("account number"))) return "bank details";
        return null;
    }

    [GeneratedRegex(@"-----BEGIN [A-Z ]*PRIVATE KEY")]
    private static partial Regex PrivateKey();

    [GeneratedRegex(@"^[ \t]*(password|passcode|pwd|pin)[ \t]*[:=][ \t]*\S+", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex PasswordLine();

    [GeneratedRegex(@"(?<![A-Z0-9])[A-Z]{2}\d{2} ?[A-Z]{4}(?: ?\d{2,4}){3,6}(?![A-Z0-9])")]
    private static partial Regex Iban();
}
