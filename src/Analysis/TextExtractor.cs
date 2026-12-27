using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace FileOrganizer.Analysis;

/// <summary>Pulls a limited sample of text out of documents.</summary>
public static partial class TextExtractor
{
    private const int MaxChars = 40_000;
    private const int MaxPages = 12;

    /// <summary>Reads short PDFs in full. For long ones, reads the first 4 pages and 8 spread through the rest.</summary>
    public static string FromPdf(Stream stream)
    {
        using var pdf = PdfDocument.Open(stream);
        var pages = pdf.NumberOfPages <= MaxPages
            ? Enumerable.Range(1, pdf.NumberOfPages)
            : Enumerable.Range(1, 4).Concat(Enumerable.Range(1, 8).Select(i => 4 + i * (pdf.NumberOfPages - 4) / 8));
        var text = new StringBuilder();
        foreach (var number in pages.Distinct())
        {
            if (text.Length >= MaxChars) break;
            text.AppendLine(ContentOrderTextExtractor.GetText(pdf.GetPage(number)));
        }
        return text.ToString();
    }

    public static string FromWord(Stream stream) => FromOffice(stream, n => n == "word/document.xml" || n.StartsWith("word/header"));

    public static string FromPowerPoint(Stream stream) => FromOffice(stream, n => n.StartsWith("ppt/slides/slide"));

    public static string FromExcel(Stream stream) => FromOffice(stream, n => n == "xl/sharedStrings.xml");

    public static string FromPlainText(Stream stream)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var buffer = new char[2_000_000];
        return Sample(new string(buffer, 0, reader.ReadBlock(buffer, 0, buffer.Length)));
    }

    public static string FromHtml(Stream stream)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var buffer = new char[2_000_000];
        var html = new string(buffer, 0, reader.ReadBlock(buffer, 0, buffer.Length));
        return Sample(WebUtility.HtmlDecode(Tag().Replace(HiddenHtml().Replace(html, " "), " ")));
    }

    // Office files are zips of XML. Reading stops at MaxChars, so an oversized entry is never fully unpacked.
    private static string FromOffice(Stream stream, Func<string, bool> wanted)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        var text = new StringBuilder();
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 50_000_000 };
        foreach (var entry in zip.Entries.Where(e => wanted(e.FullName)).OrderBy(e => e.FullName.Length).ThenBy(e => e.FullName, StringComparer.Ordinal))
        {
            using var xml = XmlReader.Create(entry.Open(), settings);
            var inText = false;
            while (text.Length < MaxChars && xml.Read())
            {
                if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "t") inText = !xml.IsEmptyElement;
                else if (xml.NodeType is XmlNodeType.Text or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace && inText) text.Append(xml.Value);
                else if (xml.NodeType == XmlNodeType.EndElement)
                {
                    if (xml.LocalName == "t") inText = false;
                    else if (xml.LocalName is "p" or "si") text.Append('\n');
                }
            }
        }
        return text.ToString();
    }

    // For long text, take the start, middle, and end, since an opening alone can mislead.
    private static string Sample(string text) => text.Length <= MaxChars
        ? text
        : string.Join('\n', text[..(MaxChars / 2)], text.Substring(text.Length / 2, MaxChars / 4), text[^(MaxChars / 4)..]);

    [GeneratedRegex(@"<(script|style)\b.*?</\1>|<!--.*?-->", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex HiddenHtml();

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tag();
}
