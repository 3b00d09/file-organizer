using System.IO.Compression;
using System.Security.Cryptography;
using FileOrganizer.Analysis;
using FileOrganizer.Core;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace FileOrganizer.Tests;

/// <summary>Uses throwaway files in a temporary folder.</summary>
public sealed class FileReaderTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("organizer-test-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Write(string name, byte[] bytes)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private string Zip(string name, params (string Name, string Text)[] entries)
    {
        var path = Path.Combine(_folder, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entry, text) in entries)
        {
            using var writer = new StreamWriter(zip.CreateEntry(entry).Open());
            writer.Write(text);
        }
        return path;
    }

    [Fact]
    public void Reads_pdf_text()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        builder.AddPage(PageSize.A4).AddText("Invoice number 42 and the amount due", 12, new(50, 700), font);
        var facts = FileReader.Read(Write("scan.pdf", builder.Build()));
        Assert.Null(facts.Problem);
        Assert.Contains("amount due", facts.Text);
    }

    [Fact]
    public void Reads_office_text_and_joins_split_words()
    {
        var word = Zip("a.docx", ("word/document.xml", "<d xmlns:w='w'><w:p><w:r><w:t>BAK</w:t></w:r><w:r><w:t>ING9876 flour and water</w:t></w:r></w:p></d>"));
        var slides = Zip("b.pptx", ("ppt/slides/slide1.xml", "<d xmlns:a='a'><a:p><a:r><a:t>Lecture</a:t></a:r><a:r><a:t> </a:t></a:r><a:r><a:t>about sourdough</a:t></a:r></a:p></d>"));
        var sheet = Zip("c.xlsx", ("xl/sharedStrings.xml", "<d><si><t>Flour in grams</t></si><si><t>Weight</t></si></d>"));
        Assert.Contains("BAKING9876 flour and water", FileReader.Read(word).Text);
        Assert.Contains("Lecture about sourdough", FileReader.Read(slides).Text);
        Assert.Contains("Flour in grams\nWeight", FileReader.Read(sheet).Text);
    }

    [Fact]
    public void Archives_are_judged_by_the_names_inside()
    {
        var code = FileReader.Read(Zip("scripts.zip", ("src/main.py", ""), ("src/other.py", "")));
        Assert.Equal((FileKind.Code, "Python"), (code.Kind, code.Language));
        Assert.Equal(FileKind.Installer, FileReader.Read(Zip("app.zip", ("Setup.exe", ""))).Kind);
        Assert.Equal(FileKind.Archive, FileReader.Read(Zip("misc.zip", ("a.bin", ""))).Kind);
    }

    [Fact]
    public void Installers_are_recognized_without_running_them()
    {
        Assert.Equal(FileKind.Installer, FileReader.Read(Write("tool.exe", "MZ .... Nullsoft Install System"u8.ToArray())).Kind);
        Assert.Equal(FileKind.Program, FileReader.Read(Write("tool2.exe", "MZ .... something else"u8.ToArray())).Kind);
    }

    [Fact]
    public void Bad_files_are_reported_instead_of_crashing()
    {
        Assert.NotNull(FileReader.Read(Write("empty.pdf", [])).Problem);
        Assert.NotNull(FileReader.Read(Write("fake.pdf", "not a pdf at all"u8.ToArray())).Problem);
        Assert.NotNull(FileReader.Read(Write("broken.pdf", "%PDF-1.7 garbage"u8.ToArray())).Problem);
        Assert.NotNull(FileReader.Read(Write("broken.docx", "PK garbage garbage"u8.ToArray())).Problem);
        Assert.NotNull(FileReader.Read(Write("thing.xyz", "MZ whatever bytes"u8.ToArray())).Problem);
        var locked = Write("locked.txt", "some ordinary text in a file"u8.ToArray());
        using var hold = new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal("it's in use by another program", FileReader.Read(locked).Problem);
    }

    [Fact]
    public void Shortcuts_and_unfinished_downloads_are_skipped()
    {
        Assert.True(FileReader.ShouldSkip(new FileInfo(Write("App.lnk", [1]))));
        Assert.True(FileReader.ShouldSkip(new FileInfo(Write("big.zip.crdownload", [1]))));
        Assert.False(FileReader.ShouldSkip(new FileInfo(Write("notes.txt", [1]))));
    }

    [Fact]
    public void Reading_changes_nothing()
    {
        Write("notes.txt", "Some notes about bicycles and gears"u8.ToArray());
        Zip("a.docx", ("word/document.xml", "<d><p><t>Some words in here for reading</t></p></d>"));
        string Snapshot() => string.Join('\n', new DirectoryInfo(_folder).GetFiles().OrderBy(f => f.Name)
            .Select(f => $"{f.Name} {f.Length} {f.LastWriteTimeUtc:O} {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f.FullName)))}"));
        var before = Snapshot();
        foreach (var file in Directory.GetFiles(_folder)) FileReader.Read(file);
        Assert.Equal(before, Snapshot());
    }
}
