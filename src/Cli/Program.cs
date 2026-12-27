using System.Text;
using FileOrganizer.Analysis;
using FileOrganizer.Core;
using FileOrganizer.Platform;
using FileOrganizer.Storage;

Console.OutputEncoding = Encoding.UTF8;

const string usage = """
    preview  <folder> [--mode conservative|balanced|aggressive] [--csv <new file>]   Show the plan. Nothing moves.
    organize <folder> [--mode conservative|balanced|aggressive]                      Move the loose files into folders.
    undo     [run number]                                                            Put them back. Uses the latest run by default.
    history                                                                          List past runs.
    """;

try
{
    return args.FirstOrDefault() switch
    {
        "preview" => Preview(args[1..]),
        "organize" => Organize(args[1..]),
        "undo" => Undo(args[1..]),
        "history" => ShowHistory(),
        _ => Fail(usage),
    };
}
catch (UserError e)
{
    return Fail(e.Message);
}

static int Preview(string[] args)
{
    // Uses remembered courses so the preview matches what organize would do.
    IReadOnlyList<(string, string?)> courses = [];
    if (File.Exists(Path.Combine(Settings.DataFolder, "history.db")))
    {
        using var history = OpenHistory(out _);
        courses = history.Courses();
    }
    var plan = Plan.Create(args, allowCsv: true, courses);
    plan.Print();
    Console.WriteLine("Nothing was moved.");
    if (plan.Csv is not null) plan.SaveCsv(plan.Csv);
    return 0;
}

static int Organize(string[] args)
{
    using var history = OpenHistory(out var organizer);
    var plan = Plan.Create(args, allowCsv: false, history.Courses());
    CheckSafeToOrganize(plan.Folder);

    // Ctrl+C finishes the current file, then stops. What was already moved can still be undone.
    using var stop = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };

    plan.Print();
    var report = organizer.Apply(plan.Folder, plan.Mode, plan.Moves, stop.Token);
    if (report.Changed > 0) history.RememberCourses(plan.Courses);
    Console.WriteLine($"Moved {report.Changed} files.{(stop.IsCancellationRequested ? " Stopped early." : "")}");
    PrintProblems("Not moved", report.Problems);
    if (report.Changed > 0) Console.WriteLine($"This is run {report.RunId}. To put everything back, paste this into PowerShell:\n\n  & \"{Path.Combine(AppContext.BaseDirectory, "FileOrganizer.Cli.exe")}\" undo {report.RunId}\n");
    return 0;
}

static int Undo(string[] args)
{
    using var history = OpenHistory(out var organizer);
    var runs = history.Runs();
    long number = 0;
    if (args.Length > 1 || (args.Length == 1 && !long.TryParse(args[0], out number))) return Fail(usage);
    var run = args.Length == 1
        ? runs.FirstOrDefault(r => r.Id == number)
        : runs.LastOrDefault(r => r.Moved > r.Undone);
    if (run is null) return Fail(args.Length == 1 ? $"There is no run {number}." : "There is nothing to undo.");

    var report = organizer.Undo(run.Id);
    Console.WriteLine($"Put back {report.Changed} files in {run.Root} (run {run.Id}).");
    PrintProblems("Left where they are", report.Problems);
    return 0;
}

static int ShowHistory()
{
    using var history = OpenHistory(out _);
    foreach (var r in history.Runs())
        Console.WriteLine($"{r.Id,4}  {r.Started.ToLocalTime():yyyy-MM-dd HH:mm}  moved {r.Moved}, put back {r.Undone}  {r.Mode}  {r.Root}");
    return 0;
}

static History OpenHistory(out Organizer organizer)
{
    History history;
    try
    {
        history = new History(Settings.DataFolder);
    }
    catch (IOException)
    {
        throw new UserError("The organizer is already running, or its history can't be opened. Nothing was changed.");
    }
    organizer = new Organizer(history);
    var recovered = organizer.Recover();
    if (recovered > 0) Console.WriteLine($"The last run was interrupted. Checked {recovered} unfinished steps against the real files.");
    return history;
}

static void CheckSafeToOrganize(string folder)
{
    bool Inside(string parent) => parent.Length > 0
        && (folder + "\\").StartsWith(Path.TrimEndingDirectorySeparator(parent) + "\\", StringComparison.OrdinalIgnoreCase);
    string Known(Environment.SpecialFolder f) => Environment.GetFolderPath(f);

    if (Path.GetPathRoot(folder) == folder || Inside(Known(Environment.SpecialFolder.Windows))
        || Inside(Known(Environment.SpecialFolder.ProgramFiles)) || Inside(Known(Environment.SpecialFolder.ProgramFilesX86))
        || string.Equals(folder, Known(Environment.SpecialFolder.UserProfile), StringComparison.OrdinalIgnoreCase))
        throw new UserError("That folder belongs to Windows or your apps, so it can't be organized.");
    if (Path.Exists(Path.Combine(folder, ".git"))) throw new UserError("That folder is a code project, so it can't be organized.");
    if (File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint)) throw new UserError("That folder is a link to somewhere else.");
    if ((Settings.DataFolder + "\\").StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase))
        throw new UserError("The organizer keeps its own history in there, so it can't be organized.");
    if (Inside(Environment.GetEnvironmentVariable("OneDrive") ?? ""))
        Console.WriteLine("Note: OneDrive syncs this folder, so moves will also show up on your other devices.");
}

static void PrintProblems(string title, IReadOnlyList<Problem> problems)
{
    if (problems.Count == 0) return;
    Console.WriteLine($"{title} ({problems.Count})");
    foreach (var p in problems) Console.WriteLine($"  {Path.GetFileName(p.Path)}  <- {p.Reason}");
}

static int Fail(string message)
{
    Console.Error.WriteLine(message);
    return 1;
}

internal sealed class UserError(string message) : Exception(message);

internal static class Settings
{
    /// <summary>Kept outside any folder being organized.</summary>
    public static string DataFolder { get; } = Path.GetFullPath(
        Environment.GetEnvironmentVariable("FILE_ORGANIZER_DATA")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".file-organizer"));
}
